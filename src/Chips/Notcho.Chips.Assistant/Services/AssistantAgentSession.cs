using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading.Channels;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text.Json.Nodes;
using AGUI.Abstractions;
using Shiny.AiConversation;
using Shiny.AiConversation.AgUi;
using Shiny.Controls.AgentUI;

using Notcho.Screen;

namespace Notcho.Services;

/// <summary>
/// A stored conversation as the AgentView talks to it: each AG-UI run is one turn of the session
/// (<see cref="AiSessionAgUiExtensions.RunAgUiAsync"/>), and opening it shows what was said before, read back from the
/// store as AG-UI messages, mapped as a run maps them live: text, tool calls with their results, and the A2UI surfaces
/// <c>render_ui</c> drew. The assistant's silent notes (its memory tool) and compaction summaries aren't shown. A message
/// sent with files is read back with them: an image or a PDF from the attachment store, a text file by its name (the
/// model was given its text, which the person never saw).
/// </summary>
/// <remarks>
/// A message that's an instant phrase of the Screen's (<paramref name="instant"/>: "scroll down", "next tab") is done at
/// once and answered here, without a model: the run is the phrase's reply alone, and nothing of it is stored.
/// </remarks>
sealed partial class AssistantAgentSession(IAiSession session, IAiAttachmentStore attachments, AssistantApprovals? approvals = null,
    Func<string, CancellationToken, Task<string?>>? instant = null) : IAgentHistorySession
{
    /// <summary>The most messages read back on opening: the start of a very long conversation stays in the store.</summary>
    const int MaxMessages = 400;
    const int PageSize = 100;

    /// <summary>The memory tool's calls: silent notes, never shown live, so not on reopening either.</summary>
    static readonly HashSet<string> Hidden = ["memory"];

    public IAiSession Session => session;

    public string ThreadId => session.SessionId;

    /// <summary>
    /// One turn, timed for usage (<c>assistant.turn</c>): how long a reply takes, and whether it failed, by the error's type
    /// only. The session's events go to the view in their order, and any card asking the person about a tool set to Ask
    /// first (<see cref="AssistantApprovals"/>) goes in among them as it's asked, while the call waits for the answer.
    /// </summary>
    public async IAsyncEnumerable<BaseEvent> RunAsync(RunAgentInput input, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (instant != null && input.Messages?.LastOrDefault() is AGUIUserMessage { Content.IsText: true } said
            && await instant(said.Content.ToString() ?? "", cancellationToken).ConfigureAwait(false) is { } done)
        {
            foreach (var e in Answered(input, done))
                yield return e;
            yield break;
        }
        using var turn = Usage.Time("assistant.turn");
        var events = Channel.CreateUnbounded<BaseEvent>(new UnboundedChannelOptions { SingleReader = true });
        using var asking = approvals?.Show(session.SessionId, e => events.Writer.TryWrite(e));
        var pumped = Pump(session.RunAgUiAsync(input, cancellationToken), events.Writer, turn, cancellationToken);
        await foreach (var next in events.Reader.ReadAllAsync(CancellationToken.None).ConfigureAwait(false))
            yield return next;
        // The session's failure, if it failed, reaches the view as it always did.
        (await pumped.ConfigureAwait(false))?.Throw();
    }

    /// <summary>A run that's only an answer of Notcho's own: started, the words, finished.</summary>
    static IEnumerable<BaseEvent> Answered(RunAgentInput input, string text)
    {
        var id = "instant-" + Guid.NewGuid().ToString("N");
        yield return new RunStartedEvent { ThreadId = input.ThreadId, RunId = input.RunId };
        yield return new TextMessageStartEvent { MessageId = id, Role = "assistant" };
        yield return new TextMessageContentEvent { MessageId = id, Delta = text };
        yield return new TextMessageEndEvent { MessageId = id };
        yield return new RunFinishedEvent { ThreadId = input.ThreadId, RunId = input.RunId };
    }

    /// <summary>Moves the session's events into the run's channel, and closes it once they end; a failure is handed back to be thrown.</summary>
    static async Task<ExceptionDispatchInfo?> Pump(IAsyncEnumerable<BaseEvent> run, ChannelWriter<BaseEvent> writer, Activity? turn, CancellationToken ct)
    {
        try
        {
            await using var events = run.GetAsyncEnumerator(ct);
            while (await Next(events, turn).ConfigureAwait(false))
                writer.TryWrite(events.Current);
            return null;
        }
        catch (Exception ex)
        {
            return ExceptionDispatchInfo.Capture(ex);
        }
        finally
        {
            writer.TryComplete();
        }
    }

    /// <summary>The turn's next event; a failure marks the turn's timing as an error before it goes on to the view.</summary>
    static async ValueTask<bool> Next(IAsyncEnumerator<BaseEvent> events, Activity? turn)
    {
        try
        {
            return await events.MoveNextAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Stopped by the person isn't a failure.
            turn?.SetStatus(ActivityStatusCode.Error, ex.GetType().Name);
            throw;
        }
    }

    public async Task<IList<AGUIMessage>?> LoadAsync(CancellationToken cancellationToken = default)
    {
        var stored = await this.ReadAsync(cancellationToken).ConfigureAwait(false);
        var messages = new List<AGUIMessage>();
        // A picture of the screen sent to the model on its own isn't something the person said: it isn't shown.
        foreach (var message in stored.Where(m => !ScreenFrames.IsFollowUp(m)))
        {
            if (message.Role == MessageRole.User && HasFiles(message))
                messages.Add(await this.UserWithFilesAsync(message, cancellationToken).ConfigureAwait(false));
            else
                messages.AddRange(ToAgUi(message));
        }
        return messages.Count > 0 ? messages : null;
    }

    /// <summary>The newest messages, up to <see cref="MaxMessages"/>, oldest first.</summary>
    async Task<List<AiMessageDocument>> ReadAsync(CancellationToken ct)
    {
        var newestFirst = new List<AiMessageDocument>();
        long? before = null;
        var more = true;
        while (more && newestFirst.Count < MaxMessages)
        {
            var page = await session.GetMessages(before, PageSize, ct).ConfigureAwait(false);
            newestFirst.AddRange(page.Messages);
            more = page.HasMore && page.Messages.Count > 0;
            before = page.Messages.Count > 0 ? page.Messages.Min(m => m.Sequence) : before;
        }
        return newestFirst.OrderBy(m => m.Sequence).ToList();
    }

    /// <summary>One stored message as the AG-UI messages a live run would have left.</summary>
    internal static IEnumerable<AGUIMessage> ToAgUi(AiMessageDocument message) => message.Role switch
    {
        MessageRole.User => User(message),
        MessageRole.Assistant => Assistant(message),
        MessageRole.Tool => ToolResults(message),
        _ => []
    };

    static IEnumerable<AGUIMessage> User(AiMessageDocument message)
    {
        var text = DisplayedText(message);
        if (text.Length > 0)
            yield return new AGUIUserMessage { Id = message.MessageId, Content = new AGUIContent(text) };
    }

    /// <summary>A text file the model was given: the model-only part AgUiAttachments wrote, its name and type in its tag.</summary>
    [GeneratedRegex("""^<file name="(?<name>[^"]*)" type="(?<type>[^"]*)">""")]
    private static partial Regex FileTag();

    static bool HasFiles(AiMessageDocument message)
        => message.Parts.Any(p => p is ImagePart || p is TextPart { Audience: Audience.ModelOnly } t && FileTag().IsMatch(t.Text));

    /// <summary>
    /// A user message with its files as parts after its text: each image or PDF read back from the store (just its name
    /// when it's gone), each text file by its name alone.
    /// </summary>
    async Task<AGUIMessage> UserWithFilesAsync(AiMessageDocument message, CancellationToken ct)
    {
        var parts = new List<AGUIInputContent>();
        // Only what was displayed: the stored text would hold a text file's contents, which the person never saw.
        var text = String.Join("\n\n", message.Parts.OfType<TextPart>().Where(t => t.Audience.HasFlag(Audience.Displayed)).Select(t => t.Text)).Trim();
        if (text.Length > 0)
            parts.Add(new AGUITextInputContent { Text = text });
        foreach (var part in message.Parts)
        {
            if (part is ImagePart image)
                parts.Add(await this.StoredAsync(image, ct).ConfigureAwait(false));
            else if (part is TextPart { Audience: Audience.ModelOnly } model && FileTag().Match(model.Text) is { Success: true } tag)
                parts.Add(AgUiAttachments.Document(ReadOnlyMemory<byte>.Empty, tag.Groups["type"].Value, tag.Groups["name"].Value));
        }
        return new AGUIUserMessage { Id = message.MessageId, Content = new AGUIContent(parts) };
    }

    async Task<AGUIInputContent> StoredAsync(ImagePart image, CancellationToken ct)
    {
        byte[]? data = null;
        try
        {
            data = await attachments.Load(image.Attachment.AttachmentId, ct).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Gone or unreadable: shown by its name.
        }
        var bytes = data ?? [];
        var mediaType = image.Attachment.MediaType;
        return Services.AttachmentFiles.IsImage(mediaType)
            ? AgUiAttachments.Image(bytes, mediaType, image.Description)
            : AgUiAttachments.Document(bytes, mediaType, image.Description);
    }

    static IEnumerable<AGUIMessage> Assistant(AiMessageDocument message)
    {
        var calls = message.Parts.OfType<ToolCallPart>().Where(c => !Hidden.Contains(c.Name)).ToList();
        var text = DisplayedText(message);
        if (text.Length > 0 || calls.Count > 0)
        {
            yield return new AGUIAssistantMessage
            {
                Id = message.MessageId,
                Content = text.Length > 0 ? text : null,
                ToolCalls = calls.Count > 0
                    ? calls.Select(c => new AGUIToolCall
                    {
                        Id = c.CallId,
                        Type = "function",
                        Function = new AGUIToolCallFunction { Name = c.Name, Arguments = c.ArgumentsJson.Length > 0 ? c.ArgumentsJson : "{}" }
                    }).ToList()
                    : null
            };
        }
        foreach (var surface in calls.Where(c => c.Name == AgUiRenderTool.ToolName).Select(Surface).OfType<AGUIActivityMessage>())
            yield return surface;
    }

    /// <summary>A <c>render_ui</c> call's surface, under the id the live run gave it so a later update finds it.</summary>
    static AGUIActivityMessage? Surface(ToolCallPart call) => AgUiRenderTool.ReadOperations(call.ArgumentsJson) is { } operations
        ? new AGUIActivityMessage
        {
            Id = "surface-" + call.CallId,
            ActivityType = AgUiRenderTool.ActivityType,
            Content = JsonElement.Parse(new JsonObject { [AgUiRenderTool.OperationsKey] = operations }.ToJsonString())
        }
        : null;

    static IEnumerable<AGUIMessage> ToolResults(AiMessageDocument message) => message.Parts
        .OfType<ToolResultPart>()
        .Where(r => !Hidden.Contains(r.Name))
        .Select(r => (AGUIMessage)new AGUIToolMessage
        {
            Id = $"{message.MessageId}-{r.CallId}",
            ToolCallId = r.CallId,
            Content = new AGUIContent(r.Result),
            Error = r.IsError ? r.Result : null
        });

    /// <summary>What the person saw of a message: its displayed text parts and answers, else its stored text.</summary>
    static string DisplayedText(AiMessageDocument message)
    {
        var parts = message.Parts
            .Select(p => p switch
            {
                TextPart t when t.Audience.HasFlag(Audience.Displayed) => t.Text,
                AnswerPart a => a.Text,
                _ => null
            })
            .OfType<string>()
            .ToList();
        return (parts.Count > 0 ? String.Join("\n\n", parts) : message.Text ?? "").Trim();
    }
}

using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Extensions.AI;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// The computer's own language model (<see cref="IOnDeviceModel"/>) as Microsoft.Extensions.AI's
/// <see cref="IChatClient"/>, so the Assistant's sessions talk to it as to any other service. It answers from text
/// alone, without tools: the system model calls tools inside its own session, outside the session's tool loop that
/// Settings' switches and confirmations go through, and its small context would be half filled by their schemas.
/// </summary>
/// <remarks>
/// Every call is a fresh session given the whole conversation, as the client is told it each time. The model streams
/// the whole reply so far each time it grows; this hands on only what's new. Where the system doesn't say how many
/// tokens were used (before macOS 26.4) they're estimated from the text, so the session still knows when the
/// conversation needs compacting.
/// </remarks>
public sealed class OnDeviceChatClient(IOnDeviceModel model, string modelId, Func<OnDeviceModelError, string> describe) : IChatClient
{
    /// <summary>
    /// Said to the model ahead of the Assistant's own instructions: the persona speaks of tools and drawing, which it
    /// hasn't got here.
    /// </summary>
    public const string NoTools = "You have no tools in this conversation and can't draw with render_ui: answer in words (Markdown is fine). If something needs a tool, say plainly that it can't be done with the model on this computer.";

    /// <summary>Roughly how many characters make a token, for the estimate where the system gives no count.</summary>
    const int CharactersPerToken = 4;

    public ChatClientMetadata Metadata { get; } = new("apple-on-device", null, modelId);

    public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        => await this.GetStreamingResponseAsync(messages, options, cancellationToken).ToChatResponseAsync(cancellationToken).ConfigureAwait(false);

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var request = ToRequest(messages, options);
        var responseId = Guid.NewGuid().ToString("N");
        var messageId = Guid.NewGuid().ToString("N");
        var said = "";
        var enumerator = model.RespondAsync(request, cancellationToken).GetAsyncEnumerator(cancellationToken);
        try
        {
            while (true)
            {
                OnDeviceUpdate update;
                try
                {
                    if (!await enumerator.MoveNextAsync().ConfigureAwait(false))
                        break;
                    update = enumerator.Current;
                }
                catch (OnDeviceModelException ex)
                {
                    throw new InvalidOperationException(describe(ex.Error), ex);
                }

                if (update.IsDone)
                {
                    yield return this.Finished(request, said, update, responseId, messageId);
                    break;
                }
                var added = Added(said, update.Text);
                said = update.Text;
                if (added.Length > 0)
                    yield return this.Update([new TextContent(added)], responseId, messageId);
            }
        }
        finally
        {
            await enumerator.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// What a snapshot adds to the one before. Snapshots grow at the end; one that changed something earlier can't be
    /// taken back in a stream, so only what's longer than before is handed on.
    /// </summary>
    public static string Added(string before, string now)
        => now.Length > before.Length ? now[before.Length..] : "";

    /// <summary>
    /// The conversation as the model takes it: every system message (and the options' instructions) as its
    /// instructions, after <see cref="NoTools"/>; the person's last message as the prompt, and the turns before it as
    /// history, a role's messages one after another joined into one turn. Only text is kept: tool calls and results,
    /// pictures and files are left out (the model has no tools, and can't see them).
    /// </summary>
    public static OnDeviceRequest ToRequest(IEnumerable<ChatMessage> messages, ChatOptions? options)
    {
        var all = messages.ToList();
        var instructions = new List<string> { NoTools };
        if (!String.IsNullOrWhiteSpace(options?.Instructions))
            instructions.Add(options.Instructions.Trim());
        instructions.AddRange(all.Where(m => m.Role == ChatRole.System).Select(m => m.Text.Trim()).Where(t => t.Length > 0));

        var turns = new List<OnDeviceTurn>();
        foreach (var message in all.Where(m => m.Role == ChatRole.User || m.Role == ChatRole.Assistant))
        {
            var text = message.Text.Trim();
            var fromUser = message.Role == ChatRole.User;
            if (text.Length > 0 && turns.Count > 0 && turns[^1].FromUser == fromUser)
                turns[^1] = turns[^1] with { Text = turns[^1].Text + "\n\n" + text };
            else if (text.Length > 0)
                turns.Add(new OnDeviceTurn(fromUser, text));
        }

        // The prompt is the person's last message; a conversation ending on a reply (or with none) is asked to go on.
        var prompt = "";
        if (turns.Count > 0 && turns[^1].FromUser)
        {
            prompt = turns[^1].Text;
            turns.RemoveAt(turns.Count - 1);
        }
        return new OnDeviceRequest(
            String.Join("\n\n", instructions),
            turns,
            prompt,
            options?.Temperature,
            options?.MaxOutputTokens);
    }

    ChatResponseUpdate Update(IList<AIContent> contents, string responseId, string messageId) => new(ChatRole.Assistant, contents)
    {
        ResponseId = responseId,
        MessageId = messageId,
        ModelId = this.Metadata.DefaultModelId,
        CreatedAt = DateTimeOffset.UtcNow
    };

    /// <summary>The last update: why it stopped and the tokens used, counted by the system or estimated.</summary>
    ChatResponseUpdate Finished(OnDeviceRequest request, string said, OnDeviceUpdate done, string responseId, string messageId)
    {
        var input = done.InputTokens ?? Estimate(request);
        var output = done.OutputTokens ?? (said.Length + CharactersPerToken - 1) / CharactersPerToken;
        var usage = new UsageContent(new UsageDetails { InputTokenCount = input, OutputTokenCount = output, TotalTokenCount = input + output });
        var update = this.Update([usage], responseId, messageId);
        update.FinishReason = request.MaxOutputTokens is { } max && output >= max ? ChatFinishReason.Length : ChatFinishReason.Stop;
        return update;
    }

    /// <summary>The tokens a request reads, estimated from its characters.</summary>
    public static int Estimate(OnDeviceRequest request)
    {
        var characters = (request.Instructions?.Length ?? 0) + request.Prompt.Length + request.History.Sum(t => t.Text.Length);
        return (characters + CharactersPerToken - 1) / CharactersPerToken;
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
        => serviceKey == null && serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose()
    {
    }
}

/// <summary>
/// When Settings ▸ Assistant offers the computer's own model, and what its row says while it can't answer. Offered where
/// the system has the model and this computer can run it, even while it's turned off or getting ready (the row then
/// says so); never where it can't (an older system, a computer that isn't eligible, Windows and Linux).
/// </summary>
public static class OnDeviceRules
{
    /// <summary>Whether a new on-device service is offered, from the head's model's state (null: the head has none).</summary>
    public static bool Offers(OnDeviceModelState? state)
        => state is OnDeviceModelState.Available or OnDeviceModelState.IntelligenceOff or OnDeviceModelState.NotReady;

    /// <summary>
    /// Why a service set up for it can't answer here (null when it can): one may come from another computer by Settings
    /// sync, so a computer without the model says so rather than offering nothing.
    /// </summary>
    public static OnDeviceModelState? Problem(OnDeviceModelState? state)
        => state == OnDeviceModelState.Available ? null : state ?? OnDeviceModelState.Unsupported;
}

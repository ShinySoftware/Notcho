using Microsoft.Extensions.AI;
using Shiny.AiConversation;

namespace Notcho.Screen;

/// <summary>
/// The pictures of the screen that <c>screen_look</c> gives a model, in the messages of a turn as they're sent. Each look
/// adds one, and a turn may look many times, so only the newest is sent as a picture: the screen has moved on since the
/// others, and every picture costs a model's time and tokens on every round of the turn. Between turns there are none
/// to send at all: the conversation's store never keeps a picture in a tool's result (Shiny.AiConversation keeps a line
/// saying there was one), and one sent as a message of its own (for a service that can't take a picture in a tool's
/// result) is never stored.
/// </summary>
static class ScreenFrames
{
    /// <summary>What a picture of the screen is named (<see cref="DataContent.Name"/>), so it's known among the turn's contents.</summary>
    public const string Name = "notcho-screen";

    /// <summary>What an earlier picture of the screen is replaced with in what's sent.</summary>
    public const string Earlier = "[an earlier look at the screen: only the newest is shown]";

    /// <summary>What a picture sent as a message of its own says to the model, for a service that can't take one in a tool's result.</summary>
    public const string FollowUpText = "The screen at the last screen_look.";

    /// <summary>What a picture sent as a message of its own is called, among the message's parts.</summary>
    public const string FollowUpName = "screen";

    /// <summary>
    /// The picture of the screen as a message of its own in the same turn: for the model only, its picture never stored
    /// (<see cref="ImageRetention.DontStore"/>).
    /// </summary>
    public static AiInput FollowUp(byte[] jpeg)
        => new AiInput([new TextPart(FollowUpText, Audience.ModelOnly)], MessageSource.Interceptor)
            .WithImage(jpeg, Notcho.Platform.ScreenFrame.MediaType, FollowUpName, ImageRetention.DontStore);

    /// <summary>
    /// A stored message that was a picture of the screen sent on its own: the line to the model and the place its picture
    /// was, which was never kept. Not something the person said, so the conversation doesn't show it when read back.
    /// </summary>
    public static bool IsFollowUp(AiMessageDocument message)
        => message is { Role: MessageRole.User, Source: MessageSource.Interceptor }
            && message.Parts.Any(p => p is TextPart { Text: FollowUpText, Audience: Audience.ModelOnly })
            && message.Parts.All(p => p is TextPart { Audience: Audience.ModelOnly } or ImagePart { Retention: ImageRetention.DontStore });

    /// <summary>A picture of the screen, made for <c>screen_look</c>'s result.</summary>
    public static DataContent Frame(byte[] jpeg) => new(jpeg, Notcho.Platform.ScreenFrame.MediaType) { Name = Name };

    public static bool IsFrame(AIContent content) => content is DataContent { Name: Name };

    /// <summary>
    /// The messages as given, but with every picture of the screen in a tool's result except the newest replaced by
    /// <see cref="Earlier"/>. Messages with nothing to change are passed on as they are, and none is changed in place:
    /// they're the turn's history, which the next round sends again.
    /// </summary>
    public static IList<ChatMessage> KeepNewest(IEnumerable<ChatMessage> messages)
    {
        var list = messages as IList<ChatMessage> ?? messages.ToList();
        var newest = Newest(list);
        if (newest == null)
            return list;
        return list.Select((message, index) => index > newest.Value.Message ? message : Without(message, index == newest.Value.Message ? newest.Value.Content : -1)).ToList();
    }

    /// <summary>The message and the content within it holding the last picture of the screen in a tool's result; null when none does.</summary>
    static (int Message, int Content)? Newest(IList<ChatMessage> messages)
    {
        for (var m = messages.Count - 1; m >= 0; m--)
        {
            var contents = messages[m].Contents;
            for (var c = contents.Count - 1; c >= 0; c--)
            {
                if (contents[c] is FunctionResultContent result && Frames(result).Any())
                    return (m, c);
            }
        }
        return null;
    }

    /// <summary>
    /// The message with its tool results' pictures of the screen replaced, all but the last in the content at
    /// <paramref name="keepIn"/> (-1 for none kept); the message itself when it has none.
    /// </summary>
    static ChatMessage Without(ChatMessage message, int keepIn)
    {
        var changed = false;
        var contents = new List<AIContent>(message.Contents.Count);
        for (var c = 0; c < message.Contents.Count; c++)
        {
            var content = message.Contents[c];
            var replaced = content is FunctionResultContent result && Frames(result).Any()
                ? Replaced(result, keepLast: c == keepIn)
                : content;
            changed |= !ReferenceEquals(replaced, content);
            contents.Add(replaced);
        }
        if (!changed)
            return message;
        var copy = message.Clone();
        copy.Contents = contents;
        return copy;
    }

    /// <summary>The result with its pictures of the screen replaced by a line, the last one kept when <paramref name="keepLast"/>.</summary>
    static AIContent Replaced(FunctionResultContent result, bool keepLast)
    {
        var parts = Parts(result).ToList();
        var last = parts.FindLastIndex(IsFrame);
        var kept = parts.Select((part, index) => IsFrame(part) && !(keepLast && index == last) ? new TextContent(Earlier) : part).ToList();
        if (kept.SequenceEqual(parts))
            return result;
        return new FunctionResultContent(result.CallId, kept) { Exception = result.Exception, RawRepresentation = result.RawRepresentation };
    }

    static IEnumerable<AIContent> Frames(FunctionResultContent result) => Parts(result).Where(IsFrame);

    static IEnumerable<AIContent> Parts(FunctionResultContent result) => result.Result switch
    {
        AIContent single => [single],
        IEnumerable<AIContent> many => many,
        _ => []
    };
}

/// <summary>
/// Every Assistant service's client, sending only the newest picture of the screen in a turn (<see cref="ScreenFrames.KeepNewest"/>).
/// It sits under the conversation's function calling, so it sees every round's messages as they go.
/// </summary>
sealed class NewestScreenOnly(IChatClient inner) : DelegatingChatClient(inner)
{
    public override Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        => base.GetResponseAsync(ScreenFrames.KeepNewest(messages), options, cancellationToken);

    public override IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        => base.GetStreamingResponseAsync(ScreenFrames.KeepNewest(messages), options, cancellationToken);
}

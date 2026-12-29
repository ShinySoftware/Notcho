namespace Notcho.Platform;

/// <summary>
/// The language model that comes with the system and runs on the computer itself: free, private and offline. The Mac
/// head has one (the system's on-device model, macOS 26 and later, where Apple Intelligence is available and on);
/// Windows and Linux have none, so the Assistant never offers it there.
/// </summary>
public interface IOnDeviceModel
{
    /// <summary>Whether it can answer now, or why not; asked afresh each time, as the person can turn it on or off.</summary>
    OnDeviceModelState State { get; }

    /// <summary>The tokens it takes in all (instructions, conversation and reply); 0 where there's no model.</summary>
    int ContextSize { get; }

    /// <summary>
    /// Answers the request: the reply so far each time it grows (the whole of it, never a piece), then one
    /// <see cref="OnDeviceUpdate.IsDone"/> with the tokens used where they're known. A failure is thrown as an
    /// <see cref="OnDeviceModelException"/>; cancelling stops the model.
    /// </summary>
    IAsyncEnumerable<OnDeviceUpdate> RespondAsync(OnDeviceRequest request, CancellationToken cancellationToken = default);
}

/// <summary>Where the on-device model stands on this computer.</summary>
public enum OnDeviceModelState
{
    /// <summary>The system has no on-device model (before macOS 26, or not a Mac).</summary>
    Unsupported,
    /// <summary>The system has one, but this computer can't run it.</summary>
    NotEligible,
    /// <summary>The computer can run it, but Apple Intelligence is turned off in System Settings.</summary>
    IntelligenceOff,
    /// <summary>It's on, but the model is still downloading or getting ready.</summary>
    NotReady,
    /// <summary>It can answer.</summary>
    Available
}

/// <summary>What the model is asked: its instructions, the conversation so far, and the message to answer.</summary>
/// <param name="Instructions">What it's told before the conversation (who it is, how to answer); null for nothing.</param>
/// <param name="History">The turns before the one to answer, oldest first.</param>
/// <param name="Prompt">The person's message to answer.</param>
/// <param name="Temperature">How freely it picks its words; null for the model's own.</param>
/// <param name="MaxOutputTokens">The longest its reply may be; null for the model's own.</param>
public sealed record OnDeviceRequest(
    string? Instructions,
    IReadOnlyList<OnDeviceTurn> History,
    string Prompt,
    float? Temperature = null,
    int? MaxOutputTokens = null);

/// <summary>One turn of a conversation: the person's message or the model's reply.</summary>
public sealed record OnDeviceTurn(bool FromUser, string Text);

/// <summary>The reply so far, or its end with the tokens it used.</summary>
/// <param name="Text">The whole reply so far (empty for the end).</param>
/// <param name="IsDone">The reply is finished: nothing comes after this.</param>
/// <param name="InputTokens">The tokens it read (instructions and conversation), at the end; null where not known.</param>
/// <param name="OutputTokens">The tokens it wrote, at the end; null where not known.</param>
public readonly record struct OnDeviceUpdate(string Text, bool IsDone = false, int? InputTokens = null, int? OutputTokens = null);

/// <summary>Why the on-device model couldn't answer.</summary>
public enum OnDeviceModelError
{
    Other,
    /// <summary>The instructions and conversation are more than it can take.</summary>
    ContextExceeded,
    /// <summary>The model's files aren't on the computer at the moment.</summary>
    AssetsUnavailable,
    /// <summary>The system's safety checks turned down the request or the reply.</summary>
    Guardrail,
    /// <summary>It doesn't speak the conversation's language.</summary>
    UnsupportedLanguage,
    /// <summary>The system is holding it back for now (asked too often, or Notcho isn't in front).</summary>
    RateLimited,
    /// <summary>It was already answering something else.</summary>
    Busy,
    /// <summary>The model declined to answer.</summary>
    Refusal,
    /// <summary>It isn't available on this computer now (see <see cref="IOnDeviceModel.State"/>).</summary>
    Unavailable
}

/// <summary>The on-device model couldn't answer; <see cref="Error"/> says why, for a message in the person's language.</summary>
public sealed class OnDeviceModelException(OnDeviceModelError error, string? detail) : Exception(detail ?? error.ToString())
{
    public OnDeviceModelError Error { get; } = error;
}

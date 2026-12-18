using System.Text.Json.Serialization;

namespace Notcho.Deck;

// The microphone socket: a paired phone's microphone heard by Dictation or the Assistant's voice on the computer (the
// phone app's Microphone page). JSON text frames, one object each, "t" first, like the input and gamepad sockets. The
// audio goes up as base64 in "audio" frames: 16 kHz, 16-bit little-endian mono, a fifth of a second at a time.

/// <summary>A frame on the microphone socket, either way. Which fields mean anything depends on <see cref="T"/>.</summary>
/// <param name="T">What it is: one of <see cref="MicrophoneMessages"/>.</param>
/// <param name="Token">The device token, in <see cref="MicrophoneMessages.Auth"/>.</param>
/// <param name="Input">Which voice input, by its id (<c>dictation</c>, <c>assistant</c>), in <see cref="MicrophoneMessages.Start"/> and <see cref="MicrophoneMessages.Talking"/>.</param>
/// <param name="Audio">The audio, base64, in <see cref="MicrophoneMessages.Audio"/>.</param>
/// <param name="Inputs">What the phone can talk to, in <see cref="MicrophoneMessages.Status"/>.</param>
/// <param name="Engine">What hears the phone (<c>parakeet</c>, <c>whisper</c>), in <see cref="MicrophoneMessages.Status"/>; null when there's no model.</param>
/// <param name="Why">Why talking stopped or never began, in <see cref="MicrophoneMessages.Stopped"/> (see <see cref="MicrophoneStops"/>).</param>
/// <param name="Message">A sentence for the phone to show: why it can't talk at all (in a status), or why it stopped.</param>
public sealed record MicrophoneFrame(
    string T,
    string? Token = null,
    string? Input = null,
    string? Audio = null,
    IReadOnlyList<MicrophoneInput>? Inputs = null,
    string? Engine = null,
    string? Why = null,
    string? Message = null);

/// <summary>A voice input the phone may talk to, as the status tells it.</summary>
/// <param name="Id">The input's id: what <see cref="MicrophoneFrame.Input"/> names. Never renamed.</param>
/// <param name="Name">What the computer calls it, in Notcho's language.</param>
/// <param name="Ready">It can be talked to now.</param>
/// <param name="Message">Why not, when it can't.</param>
public sealed record MicrophoneInput(string Id, string Name, bool Ready, string? Message = null);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault)]
[JsonSerializable(typeof(MicrophoneFrame))]
public sealed partial class MicrophoneJson : JsonSerializerContext;

/// <summary>The kinds of frame on the microphone socket.</summary>
public static class MicrophoneMessages
{
    /// <summary>Phone to computer, first: the device token.</summary>
    public const string Auth = DeckSockets.Auth;

    /// <summary>Phone to computer: the button went down (or was toggled on), for <see cref="MicrophoneFrame.Input"/>.</summary>
    public const string Start = "start";

    /// <summary>Phone to computer: audio while talking.</summary>
    public const string Audio = "audio";

    /// <summary>Phone to computer: the button came up (or was toggled off).</summary>
    public const string Stop = "stop";

    /// <summary>Computer to phone: what it can talk to and whether each is ready, at first and whenever that changes.</summary>
    public const string Status = "status";

    /// <summary>Computer to phone: the input is listening to the phone now.</summary>
    public const string Talking = "talking";

    /// <summary>Computer to phone: talking stopped from the computer's side, or never began, and why.</summary>
    public const string Stopped = "stopped";
}

/// <summary>Why the computer stopped hearing the phone, or wouldn't start.</summary>
public static class MicrophoneStops
{
    /// <summary>The input can't be talked to now (turned off, no speech model): the status says why.</summary>
    public const string NotReady = "notReady";

    /// <summary>Another phone is talking.</summary>
    public const string Busy = "busy";

    /// <summary>The input stopped listening on the computer (its own key, Esc, or another feature took the microphone).</summary>
    public const string Ended = "ended";

    /// <summary>No audio came for a while: the phone is taken to have gone.</summary>
    public const string Quiet = "quiet";

    /// <summary>The input couldn't start.</summary>
    public const string Failed = "failed";
}

public static class MicrophoneRoutes
{
    /// <summary>The microphone module's id: the Microphone page's, and its grant's. Never renamed.</summary>
    public const string Module = "microphone";

    /// <summary>The microphone socket: a WebSocket on the Deck's port, the module's route.</summary>
    public const string Socket = DeckRoutes.ModulePrefix + Module;

    /// <summary>The audio's sample rate: what Parakeet and Whisper hear.</summary>
    public const int SampleRate = 16000;

    /// <summary>The largest frame the phone sends: a fifth of a second of audio is about 8.5 KB as base64, so this leaves room.</summary>
    public const int MaxFrame = 32 * 1024;
}

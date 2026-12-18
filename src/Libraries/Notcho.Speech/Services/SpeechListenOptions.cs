using System.Globalization;
using Shiny;
using Shiny.Audio;
using Shiny.Speech;

namespace Notcho.Services;

/// <summary>
/// What one feature asks of the listening it shares with every other (<see cref="SpeechToText.ListenAsync"/>). The
/// recognizer is one, so what's asked is combined with what the others ask (<see cref="SpeechSessionOptions.Combine"/>):
/// nobody is given less than they asked for, and some are given more.
/// </summary>
public sealed record SpeechListenOptions
{
    /// <summary>The language to listen in; null for the computer's own. The last feature to join that names one has it.</summary>
    public CultureInfo? Culture { get; init; }

    /// <summary>Recognition on the device where it can be: no network round trip, and no cap on how long a session may be.</summary>
    public bool PreferOnDevice { get; init; }

    /// <summary>
    /// A pause this long ends a phrase, making it final. Null leaves it to the others; the shortest asked for is used, so
    /// a feature that wants long phrases joins them itself (Dictation does).
    /// </summary>
    public TimeSpan? SilenceTimeout { get; init; }

    /// <summary>The computer's own voice taken out of what's heard: wanted by anything that listens while it speaks (the Assistant).</summary>
    public bool EchoCancellation { get; init; }

    /// <summary>
    /// No voice processing on the microphone: a voice note's recorder has its own, and two of it on one microphone fight.
    /// Honoured only while everyone listening asks it.
    /// </summary>
    public bool Unprocessed { get; init; }

    /// <summary>
    /// Words are wanted from the recognizer. False for a feature that only takes the audio (<see cref="Audio"/>) and works
    /// it out itself, so the recognizer isn't run for nothing while it's alone (Dictation with Parakeet or Whisper).
    /// </summary>
    public bool Words { get; init; } = true;

    /// <summary>
    /// The microphone's audio, 16 kHz 16-bit mono, as it's read, from when this feature joined. Called on the reading
    /// thread with a buffer that's used again once it returns, so it copies what it keeps and returns at once. Only
    /// where the audio passes through Notcho (Parakeet and Whisper, and a phone), never the computer's own recognizer,
    /// which opens its microphone itself.
    /// </summary>
    public Action<ReadOnlyMemory<byte>>? Audio { get; init; }
}

/// <summary>
/// What a shared listening session runs with: every listener's asks combined. Its own record so the rule for combining,
/// and for when a running session has to start again to give what's asked, can be tested on its own.
/// </summary>
/// <param name="Words">Someone wants words, so the recognizer runs (where the audio passes through Notcho it could be left off).</param>
/// <param name="Culture">The language's name, or null for the computer's own.</param>
public sealed record SpeechSessionOptions(bool Words, string? Culture, bool PreferOnDevice, TimeSpan SilenceTimeout, bool EchoCancellation, bool Unprocessed)
{
    /// <summary>The pause that ends a phrase when nobody asks for one: the recognizers' own default.</summary>
    public static readonly TimeSpan DefaultSilence = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Everyone's asks, in the order they joined, made one: words if anyone wants them, the language of the last to name
    /// one, on the device if anyone asks, the shortest pause asked for, echo cancellation if anyone wants it, and no
    /// processing only when everyone asks for none (and nobody wants echo cancellation).
    /// </summary>
    public static SpeechSessionOptions Combine(IReadOnlyList<SpeechListenOptions> asks)
    {
        var echo = asks.Any(a => a.EchoCancellation);
        return new SpeechSessionOptions(
            asks.Any(a => a.Words),
            asks.LastOrDefault(a => a.Culture != null)?.Culture?.Name,
            asks.Any(a => a.PreferOnDevice),
            asks.Where(a => a.SilenceTimeout is { Ticks: > 0 }).Select(a => a.SilenceTimeout!.Value).DefaultIfEmpty(DefaultSilence).Min(),
            echo,
            asks.Count > 0 && !echo && asks.All(a => a.Unprocessed));
    }

    /// <summary>
    /// A session running with <paramref name="running"/> has to start again to give <paramref name="wanted"/>. Someone
    /// joining restarts it when they need something it doesn't give: words where there were none, another language, on
    /// the device, a shorter pause, echo cancellation, or processing where there was none. Someone leaving restarts it
    /// only to put the language back; whatever else it gives more than is needed now stays until it stops.
    /// </summary>
    public static bool NeedsRestart(SpeechSessionOptions running, SpeechSessionOptions wanted, bool joining)
    {
        if (running.Culture != wanted.Culture)
            return true;
        if (!joining)
            return false;
        return (wanted.Words && !running.Words)
            || (wanted.PreferOnDevice && !running.PreferOnDevice)
            || wanted.SilenceTimeout < running.SilenceTimeout
            || (wanted.EchoCancellation && !running.EchoCancellation)
            || (running.Unprocessed && !wanted.Unprocessed);
    }

    /// <summary>The voice processing on the microphone: echo cancellation, none, or the engine's own default (null).</summary>
    public AudioProcessingOptions? Processing
        => this.EchoCancellation ? AudioProcessingOptions.VoiceChat with { EchoCancellation = true }
            : this.Unprocessed ? AudioProcessingOptions.None
            : null;

    /// <summary>As the recognizers take it, listening to <paramref name="devices"/> (the first connected, else the default).</summary>
    public SpeechRecognitionOptions ToRecognition(IReadOnlyList<AudioDevice> devices) => new()
    {
        Culture = this.Culture is { } name ? CultureInfo.GetCultureInfo(name) : null,
        PreferOnDevice = this.PreferOnDevice,
        SilenceTimeout = this.SilenceTimeout,
        AudioProcessing = this.Processing,
        InputDevices = devices.Count > 0 ? devices : null
    };
}

/// <summary>
/// One thing heard, as every listener gets it: words (a phrase growing as it's said, then final), or a problem the
/// recognizer had. A problem that isn't <see cref="IsFatal"/> is passing (the recognizer gets over it by itself, or is
/// started again underneath); a fatal one is the last thing a listener gets before its listening ends.
/// </summary>
public sealed record SpeechHeard
{
    /// <summary>The words: the phrase so far while it's said, then the whole phrase once final. Empty for a problem.</summary>
    public string Text { get; init; } = "";

    /// <summary>The phrase is finished: the next words start a new one.</summary>
    public bool IsFinal { get; init; }

    /// <summary>What went wrong, for a problem; null for words.</summary>
    public SpeechRecognitionError? Error { get; init; }

    /// <summary>The listening couldn't go on (nothing could be started again): nothing more comes after it.</summary>
    public bool IsFatal { get; init; }

    /// <summary>Words, not a problem.</summary>
    public bool IsWords => this.Error == null;

    /// <summary>Words of a phrase still being said.</summary>
    public bool IsPartial => this.Error == null && !this.IsFinal;

    public static SpeechHeard Words(string? text, bool isFinal) => new() { Text = text ?? "", IsFinal = isFinal };

    public static SpeechHeard Problem(SpeechRecognitionError error, bool fatal) => new() { Error = error, IsFatal = fatal };
}

/// <summary>
/// Listening can't start: the microphone or speech recognition isn't allowed (<see cref="Access"/>), or there's nothing to
/// listen with (no model downloaded for the engine picked, no recognizer), said in <see cref="Exception.Message"/> as a
/// sentence to show.
/// </summary>
public sealed class SpeechUnavailableException : InvalidOperationException
{
    public SpeechUnavailableException(string message)
        : base(message)
    {
    }

    public SpeechUnavailableException(AccessState access)
        : base($"Speech recognition is {access}")
        => this.Access = access;

    /// <summary>What the system said when asked to listen, when that's why; null when it's something else.</summary>
    public AccessState? Access { get; }
}

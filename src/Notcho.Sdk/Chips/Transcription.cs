namespace Notcho.Chips;

/// <summary>A stretch of speech with where it is in the recording, in seconds, as the transcriber heard it.</summary>
public sealed record TranscriptLine(double Start, double End, string Text);

/// <summary>What a recording said: its lines in order, how long it is (seconds), and the language heard ("en"), when it says.</summary>
public sealed record RecordingTranscript(IReadOnlyList<TranscriptLine> Lines, double Duration, string? Language);

/// <summary>
/// Turns a recording on this computer into a transcript with times, for a chip that records something and wants it
/// written down (Meeting minutes) without referencing the chip that transcribes (Episode, with Whisper): registered by
/// it, and absent when it isn't running, so a chip takes <c>IEnumerable&lt;IRecordingTranscriber&gt;</c> and goes without
/// where there's none. One recording at a time is transcribed, whoever asks: the rest wait their turn.
/// </summary>
public interface IRecordingTranscriber
{
    /// <summary>It can transcribe now (its model is downloaded, the system can read recordings).</summary>
    bool CanTranscribe { get; }

    /// <summary>Why it can't yet, in a sentence to show; null when it can.</summary>
    string? WhyNot { get; }

    /// <summary>The Settings page where what it's missing is set up (its model downloaded); null when there's nothing to set up.</summary>
    string? SettingsPage { get; }

    /// <summary>What it can do changed (a model downloaded or picked): anyone waiting tries again.</summary>
    event EventHandler? Changed;

    /// <summary>
    /// Transcribes a recording (any audio or video the system reads), reporting how far it's got from 0 to 1. Throws
    /// with a sentence to show when it can't: no speech in it, a kind of file nothing here reads, no model.
    /// </summary>
    Task<RecordingTranscript> TranscribeAsync(string path, IProgress<double>? progress, CancellationToken cancellationToken);
}

/// <summary>
/// Where another chip puts things to do (Meeting minutes' action items), without referencing the chip that keeps the list
/// (Tasks): registered by it, and absent when it isn't running, so a chip takes <c>IEnumerable&lt;ITaskSink&gt;</c> and
/// uses the first, going without where there's none.
/// </summary>
public interface ITaskSink
{
    /// <summary>The list's name, as its tab shows it ("Tasks"), for a button that says where they go.</summary>
    string Name { get; }

    /// <summary>Puts each on the end of the list, in order. Blank ones are left out. Called on the main thread.</summary>
    void Add(IReadOnlyList<string> tasks);
}

/// <summary>
/// The meeting on now in the person's calendar, for a chip that names something after it (Meeting minutes) without
/// referencing the calendar's chip: registered by it, and absent when it isn't running or can't read the calendar.
/// </summary>
public interface IMeetingNow
{
    /// <summary>The title of the timed event on at <paramref name="now"/> (one with a link to join by first); null when there's none.</summary>
    string? Title(DateTime now);
}

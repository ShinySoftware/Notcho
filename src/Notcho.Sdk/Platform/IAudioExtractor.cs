namespace Notcho.Platform;

/// <summary>
/// Takes the sound out of a recording or a video as speech recognizers read it (16 kHz mono 16-bit WAV), with the
/// system's own decoders: AVFoundation on a Mac, Media Foundation on Windows, GStreamer on Linux. Nothing for anyone to
/// install. One per head; a head without one leaves the feature to what else it has.
/// </summary>
public interface IAudioExtractor
{
    /// <summary>This computer has the decoders at all.</summary>
    bool IsAvailable { get; }

    /// <summary>
    /// Writes <paramref name="input"/>'s sound to <paramref name="wav"/> (replaced if it's there), every audio track
    /// mixed down to one, reporting how far it's got from 0 to 1. Throws <see cref="NotSupportedException"/> when this
    /// computer can't read the file's kind, and anything else when the file itself is broken.
    /// </summary>
    Task ExtractAsync(string input, string wav, IProgress<double>? progress, CancellationToken cancellationToken);
}

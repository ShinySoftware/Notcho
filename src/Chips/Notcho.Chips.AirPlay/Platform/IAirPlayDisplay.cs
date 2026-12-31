using Notcho.AirPlay;

namespace Notcho.Platform;


public enum AirPlayRecordingMode
{
    /// <summary>The device's own stream, written as it comes: full quality, almost no work. A rotation starts a new file.</summary>
    Original,

    /// <summary>Re-encoded onto a fixed canvas, letterboxed in a colour: one file whatever the device does.</summary>
    Canvas
}

/// <param name="Background">The canvas's colour, "#RRGGBB".</param>
public sealed record AirPlayRecordingOptions(AirPlayRecordingMode Mode, int CanvasWidth, int CanvasHeight, string Background);

/// <summary>
/// A head that can show mirrored screens: decoding, a window per device, its sound, screenshots and recording.
/// Registered by the head; without one there's no receiver.
/// </summary>
public interface IAirPlayDisplay
{
    /// <summary>A window for a device that has just connected: it shows once the first picture arrives. It logs to <paramref name="logger"/>.</summary>
    IAirPlayWindow Open(string title, Microsoft.Extensions.Logging.ILogger logger);

    /// <summary>Its windows can record a device: where they can't, recording isn't offered.</summary>
    bool CanRecord => true;

    /// <summary>
    /// What this computer needs before a device can be shown (a decoder to install), in a sentence; null when nothing.
    /// While it says something the receiver isn't advertised, so no device mirrors into a window that can't show it.
    /// </summary>
    string? Missing => null;

    /// <summary>H.265 can be decoded here: without it a device is offered H.264 only, whatever the resolution.</summary>
    bool CanShowH265 => true;
}

/// <summary>
/// One device's window. It is the device's <see cref="IMirrorSink"/>: the stream goes straight to it, off the main
/// thread. Everything else is called on the main thread.
/// </summary>
public interface IAirPlayWindow : IMirrorSink, IAsyncDisposable
{
    string Title { get; set; }

    /// <summary>Floats over every other window (but under the notch), on every Space and over full-screen apps.</summary>
    bool KeepOnTop { get; set; }

    void Resize(AirPlayWindowSize size);

    /// <summary>The picture's size in the device's pixels; null before the first one.</summary>
    (int Width, int Height)? PictureSize { get; }

    /// <summary>Saves the latest picture as a PNG at the device's full resolution. False when there's no picture yet.</summary>
    Task<bool> SaveScreenshotAsync(string path);

    bool IsRecording { get; }

    TimeSpan RecordingElapsed { get; }

    /// <summary>Starts recording the picture and sound to a .mov at <paramref name="path"/>.</summary>
    void StartRecording(string path, AirPlayRecordingOptions options);

    /// <summary>Finishes the recording: the paths of the files written (more than one when the device rotated in Original mode).</summary>
    Task<IReadOnlyList<string>> StopRecordingAsync();

    /// <summary>The person closed the window: the device should be disconnected.</summary>
    event EventHandler? Closed;

    /// <summary>The picture's size, or the recording, changed. Raised on any thread.</summary>
    event EventHandler? Changed;
}

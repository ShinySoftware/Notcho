using Notcho.AirPlay;

namespace Notcho.Platform;

/// <summary>How big a device's window is, from the AirPlay tab.</summary>
public enum AirPlayWindowSize
{
    /// <summary>As big as fits on the screen it's on.</summary>
    Fit,

    /// <summary>Half the device's pixels.</summary>
    Half,

    /// <summary>One of the device's pixels to one of the screen's.</summary>
    Actual
}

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

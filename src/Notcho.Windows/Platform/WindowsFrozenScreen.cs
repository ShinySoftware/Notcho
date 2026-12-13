using Notcho.Platform;
using SkiaSharp;

namespace Notcho.Windows;

/// <summary>
/// The screen held still for an area screenshot: every monitor's pixels, copied off the screen at one moment without
/// Notcho's windows. The picking overlays draw them behind their dimming (<see cref="WindowsCaptureOverlay"/>), and the
/// area picked is cut from them at the monitor's own pixels rather than copied off the screen again.
/// </summary>
sealed class WindowsFrozenScreen : IFrozenScreen
{
    readonly IReadOnlyDictionary<IntPtr, SKBitmap> pictures;
    readonly Action released;
    bool disposed;

    /// <param name="pictures">Each monitor's pixels, by its handle, at the monitor's physical size.</param>
    /// <param name="released">Told once, when it's let go, so the capture stops cutting from it.</param>
    public WindowsFrozenScreen(IReadOnlyDictionary<IntPtr, SKBitmap> pictures, Action released)
    {
        this.pictures = pictures;
        this.released = released;
    }

    /// <summary>A monitor's pixels as they were; null for one connected since, which is picked on live.</summary>
    public SKBitmap? Picture(IntPtr monitor) => !this.disposed && this.pictures.TryGetValue(monitor, out var picture) ? picture : null;

    /// <summary>
    /// An area of a monitor, in points from its top-left, cut from its pixels as a PNG; null when the monitor wasn't
    /// frozen or the area missed it, which leaves the capture to take it live.
    /// </summary>
    public byte[]? Crop(IntPtr monitor, CaptureRect area)
    {
        if (this.Picture(monitor) is not { } picture)
            return null;
        var scale = WindowsCaptureOverlay.Scale(monitor);
        var pixels = FrozenScreenGeometry.Crop(area, picture.Width / scale, picture.Height / scale, picture.Width, picture.Height);
        if (pixels.IsEmpty)
            return null;
        using var cut = new SKBitmap();
        if (!picture.ExtractSubset(cut, new SKRectI(pixels.X, pixels.Y, pixels.Right, pixels.Bottom)))
            return null;
        using var data = cut.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    public void Dispose()
    {
        if (this.disposed)
            return;
        this.disposed = true;
        this.released();
        foreach (var picture in this.pictures.Values)
            picture.Dispose();
    }
}

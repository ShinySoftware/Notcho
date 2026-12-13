using CoreGraphics;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>One display's picture, at its own pixels, and the display's size in points it was taken of.</summary>
/// <param name="Id">The display's id, as <see cref="MacScreenCapture.DisplayId"/> and ScreenCaptureKit give it.</param>
sealed record DisplayPicture(uint Id, CGImage Image, CGSize Points);

/// <summary>
/// The screen held still for an area screenshot: every display's picture, taken by ScreenCaptureKit at one moment
/// without Notcho's windows. The picking overlays show it behind their dimming (<see cref="CaptureOverlay"/>), and the
/// area picked is cut from it at the display's own pixels rather than captured again.
/// </summary>
sealed class MacFrozenScreen : IFrozenScreen
{
    readonly IReadOnlyList<DisplayPicture> pictures;
    readonly Action released;
    bool disposed;

    /// <param name="released">Told once, when it's let go, so the capture stops cutting from it.</param>
    public MacFrozenScreen(IReadOnlyList<DisplayPicture> pictures, Action released)
    {
        this.pictures = pictures;
        this.released = released;
    }

    /// <summary>The picture of a display, by its id; null for one connected since, which is picked on live.</summary>
    public CGImage? Picture(uint displayId) => this.disposed ? null : this.pictures.FirstOrDefault(p => p.Id == displayId)?.Image;

    /// <summary>
    /// The area of the target cut from its display's picture, at that picture's pixels; null when it isn't an area, its
    /// display wasn't frozen, or the area missed it, which leaves the capture to take it live.
    /// </summary>
    public CGImage? Crop(CaptureTarget target)
    {
        if (this.disposed || target is not { Scope: CaptureScope.Area, Area: { } area })
            return null;
        var picture = this.pictures.FirstOrDefault(p => p.Id.ToString() == target.DisplayId);
        if (picture == null)
            return null;
        var pixels = FrozenScreenGeometry.Crop(area, picture.Points.Width, picture.Points.Height, (int)picture.Image.Width, (int)picture.Image.Height);
        return pixels.IsEmpty ? null : picture.Image.WithImageInRect(new CGRect(pixels.X, pixels.Y, pixels.Width, pixels.Height));
    }

    public void Dispose()
    {
        if (this.disposed)
            return;
        this.disposed = true;
        this.released();
        foreach (var picture in this.pictures)
            picture.Image.Dispose();
    }
}

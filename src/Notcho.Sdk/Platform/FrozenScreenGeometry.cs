namespace Notcho.Platform;

/// <summary>A rectangle in whole pixels of a picture, from its top-left corner.</summary>
public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    public int Right => this.X + this.Width;

    public int Bottom => this.Y + this.Height;

    /// <summary>Nothing in it: an area that missed the picture altogether.</summary>
    public bool IsEmpty => this.Width <= 0 || this.Height <= 0;
}

/// <summary>
/// The arithmetic of a frozen screen: an area picked in points on a display, as the pixels of that display's picture
/// it's cut from. Pure, so both heads crop the same way and it's unit tested.
/// </summary>
/// <remarks>
/// A display's picture is taken at its own pixels (2 a point on a Retina display, 1.5 on a Windows monitor at 150%),
/// so the scale is read off the picture itself, its pixels over the display's points, rather than trusted from the
/// system: whatever size the picture came back at, the crop lands on it.
/// </remarks>
public static class FrozenScreenGeometry
{
    /// <summary>
    /// Floating point's slack: 100.5 points at 2× is 201 pixels, not 201.0000001 rounded out to a pixel more, nor
    /// 200.9999999 rounded down to one less.
    /// </summary>
    const double Slack = 1e-6;

    /// <summary>How many of the picture's pixels make one of the display's points, across; 1 when either is unknown.</summary>
    public static double Scale(int pixels, double points) => pixels > 0 && points > 0 ? pixels / points : 1;

    /// <summary>
    /// The pixels of a display's frozen picture that an area covers: its edges snapped outwards onto the picture's
    /// pixel grid (as a live capture's are, so the two match), then kept on the picture. Empty when the area is off it.
    /// </summary>
    /// <param name="area">The area, in points from the display's top-left corner.</param>
    /// <param name="displayWidth">The display's width in points.</param>
    /// <param name="displayHeight">The display's height in points.</param>
    /// <param name="imageWidth">The picture's width in pixels.</param>
    /// <param name="imageHeight">The picture's height in pixels.</param>
    public static PixelRect Crop(CaptureRect area, double displayWidth, double displayHeight, int imageWidth, int imageHeight)
    {
        var sx = Scale(imageWidth, displayWidth);
        var sy = Scale(imageHeight, displayHeight);
        var left = Math.Clamp((int)Math.Floor(area.X * sx + Slack), 0, Math.Max(0, imageWidth));
        var top = Math.Clamp((int)Math.Floor(area.Y * sy + Slack), 0, Math.Max(0, imageHeight));
        var right = Math.Clamp((int)Math.Ceiling(area.Right * sx - Slack), 0, Math.Max(0, imageWidth));
        var bottom = Math.Clamp((int)Math.Ceiling(area.Bottom * sy - Slack), 0, Math.Max(0, imageHeight));
        return right <= left || bottom <= top
            ? new PixelRect(left, top, 0, 0)
            : new PixelRect(left, top, right - left, bottom - top);
    }

    /// <summary>
    /// Whether an area is worth freezing the screen for: a screenshot or the text of an area taken at once. A recording
    /// is of the screen as it goes on, and a delay is there to let the screen change before it's taken, so neither is.
    /// </summary>
    public static bool Freezes(CaptureScope scope, CaptureMode mode, int delaySeconds)
        => scope == CaptureScope.Area && mode != CaptureMode.Record && delaySeconds <= 0;
}

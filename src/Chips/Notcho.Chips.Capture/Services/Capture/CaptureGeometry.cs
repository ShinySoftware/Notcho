using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// The arithmetic of picking an area: the rectangle a drag makes, kept on its display, and its size in pixels. Pure,
/// so the heads' overlays share it and it's unit tested.
/// </summary>
public static class CaptureGeometry
{
    /// <summary>Smaller than this either way, a drag was a click: nothing to capture.</summary>
    public const double MinSide = 4;

    /// <summary>The rectangle between where a drag started and where it is, whichever way it went.</summary>
    public static CaptureRect FromDrag(double x1, double y1, double x2, double y2)
        => new(Math.Min(x1, x2), Math.Min(y1, y2), Math.Abs(x2 - x1), Math.Abs(y2 - y1));

    /// <summary>The part of <paramref name="rect"/> inside <paramref name="bounds"/>; empty when they don't meet.</summary>
    public static CaptureRect Clamp(CaptureRect rect, CaptureRect bounds)
    {
        var left = Math.Max(rect.X, bounds.X);
        var top = Math.Max(rect.Y, bounds.Y);
        var right = Math.Min(rect.Right, bounds.Right);
        var bottom = Math.Min(rect.Bottom, bounds.Bottom);
        return right <= left || bottom <= top ? new CaptureRect(left, top, 0, 0) : new CaptureRect(left, top, right - left, bottom - top);
    }

    /// <summary>Big enough to be an area rather than a click.</summary>
    public static bool IsArea(CaptureRect rect) => rect.Width >= MinSide && rect.Height >= MinSide;

    /// <summary>A rectangle measured from the bottom-left (AppKit's screen coordinates) as one from the top-left, given the height it's measured in.</summary>
    public static CaptureRect FlipVertically(CaptureRect rect, double height) => rect with { Y = height - rect.Bottom };

    /// <summary>A rectangle in global coordinates as one from the top-left corner of the display at <paramref name="display"/>.</summary>
    public static CaptureRect ToDisplay(CaptureRect rect, CaptureRect display) => rect with { X = rect.X - display.X, Y = rect.Y - display.Y };

    /// <summary>
    /// Whole points: an area's edges on the pixel grid of a display at <paramref name="scale"/>, so a capture of it is
    /// never a blurred half pixel off. Rounded outwards.
    /// </summary>
    public static CaptureRect Snap(CaptureRect rect, double scale)
    {
        var s = scale > 0 ? scale : 1;
        var left = Math.Floor(rect.X * s) / s;
        var top = Math.Floor(rect.Y * s) / s;
        var right = Math.Ceiling(rect.Right * s) / s;
        var bottom = Math.Ceiling(rect.Bottom * s) / s;
        return new CaptureRect(left, top, right - left, bottom - top);
    }

    /// <summary>
    /// The size in pixels of a rectangle on a display at <paramref name="scale"/>. A movie's is rounded down to even
    /// numbers, as H.264 needs; never less than 2.
    /// </summary>
    public static (int Width, int Height) Pixels(CaptureRect rect, double scale, bool even = false)
    {
        var s = scale > 0 ? scale : 1;
        var width = Math.Max(1, (int)Math.Round(rect.Width * s));
        var height = Math.Max(1, (int)Math.Round(rect.Height * s));
        return even ? (Math.Max(2, width & ~1), Math.Max(2, height & ~1)) : (width, height);
    }

    /// <summary>"640 × 400": a rectangle's size as the overlay shows it while it's dragged, in points.</summary>
    public static string SizeLabel(CaptureRect rect) => $"{Math.Round(rect.Width):0} × {Math.Round(rect.Height):0}";
}

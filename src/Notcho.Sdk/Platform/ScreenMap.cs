namespace Notcho.Platform;

/// <summary>
/// Between the pixels of a picture of one display (<see cref="ScreenFrame"/>) and the desktop's points, where every
/// display sits at its place beside the others at its own scale. A model looks at the picture and answers in its
/// pixels; the overlays that point and mark take the desktop's points. Pure arithmetic, tested, so both heads map alike.
/// </summary>
public static class ScreenMap
{
    /// <summary>The longest side of a picture sent to a model, in pixels: enough to read a window's text, small enough to send each step.</summary>
    public const int LongSide = 1280;

    /// <summary>
    /// The size of a picture of a display, in pixels: the display's own pixels, made smaller to <paramref name="longSide"/>
    /// on the long side when they're more, never larger. At least a pixel each way.
    /// </summary>
    public static (int Width, int Height) PictureSize(ScreenDisplay display, int longSide = LongSide)
    {
        var width = Math.Max(1, display.Frame.Width * display.Scale);
        var height = Math.Max(1, display.Frame.Height * display.Scale);
        var factor = Math.Min(1, longSide / Math.Max(width, height));
        return (Math.Max(1, (int)Math.Round(width * factor)), Math.Max(1, (int)Math.Round(height * factor)));
    }

    /// <summary>A pixel of the picture, as a point on the desktop.</summary>
    public static DrawPoint ToDesktop(ScreenFrame frame, double x, double y) => ToDesktop(frame.Display, frame.Width, frame.Height, x, y);

    /// <summary>A pixel of a picture <paramref name="width"/> by <paramref name="height"/> of the display, as a point on the desktop.</summary>
    public static DrawPoint ToDesktop(ScreenDisplay display, int width, int height, double x, double y)
    {
        var frame = display.Frame;
        return new DrawPoint(frame.X + x * frame.Width / Math.Max(1, width), frame.Y + y * frame.Height / Math.Max(1, height));
    }

    /// <summary>A box of the picture's pixels, as a box on the desktop.</summary>
    public static CaptureRect ToDesktop(ScreenFrame frame, CaptureRect box)
    {
        var from = ToDesktop(frame, box.X, box.Y);
        var to = ToDesktop(frame, box.Right, box.Bottom);
        return new CaptureRect(from.X, from.Y, to.X - from.X, to.Y - from.Y);
    }

    /// <summary>A point on the desktop, as a pixel of the picture (outside it when the point's on another display).</summary>
    public static (double X, double Y) ToPicture(ScreenFrame frame, DrawPoint point)
    {
        var display = frame.Display.Frame;
        return ((point.X - display.X) * frame.Width / Math.Max(1e-9, display.Width), (point.Y - display.Y) * frame.Height / Math.Max(1e-9, display.Height));
    }

    /// <summary>A box on the desktop, as the box of the picture's pixels it covers, cut to the picture; null when it's off it.</summary>
    public static CaptureRect? ToPicture(ScreenFrame frame, CaptureRect box)
    {
        var (left, top) = ToPicture(frame, new DrawPoint(box.X, box.Y));
        var (right, bottom) = ToPicture(frame, new DrawPoint(box.Right, box.Bottom));
        left = Math.Clamp(left, 0, frame.Width);
        right = Math.Clamp(right, 0, frame.Width);
        top = Math.Clamp(top, 0, frame.Height);
        bottom = Math.Clamp(bottom, 0, frame.Height);
        if (right - left < 1 || bottom - top < 1)
            return null;
        // Each edge to its nearest pixel, so a box and the boxes beside it meet as they do on the screen.
        var (x, y) = (Math.Round(left), Math.Round(top));
        return new CaptureRect(x, y, Math.Round(right) - x, Math.Round(bottom) - y);
    }

    /// <summary>Whether a pixel is in the picture.</summary>
    public static bool InPicture(ScreenFrame frame, double x, double y) => x >= 0 && y >= 0 && x <= frame.Width && y <= frame.Height;

    /// <summary>
    /// The display a point on the desktop is on; the nearest one when it's between them (a gap, past an edge); null when
    /// there are none.
    /// </summary>
    public static ScreenDisplay? DisplayAt(IReadOnlyList<ScreenDisplay> displays, DrawPoint point)
        => displays.FirstOrDefault(d => Holds(d.Frame, point))
            ?? displays.OrderBy(d => Distance(d.Frame, point)).FirstOrDefault();

    /// <summary>
    /// The display most of a window is on (its middle's, as the system puts a window that spans two); the nearest to its
    /// middle when it's on none.
    /// </summary>
    public static ScreenDisplay? DisplayOf(IReadOnlyList<ScreenDisplay> displays, CaptureRect window)
        => DisplayAt(displays, new DrawPoint(window.X + window.Width / 2, window.Y + window.Height / 2));

    static bool Holds(CaptureRect frame, DrawPoint p) => p.X >= frame.X && p.X < frame.Right && p.Y >= frame.Y && p.Y < frame.Bottom;

    static double Distance(CaptureRect frame, DrawPoint p)
    {
        var dx = Math.Max(0, Math.Max(frame.X - p.X, p.X - frame.Right));
        var dy = Math.Max(0, Math.Max(frame.Y - p.Y, p.Y - frame.Bottom));
        return dx * dx + dy * dy;
    }
}

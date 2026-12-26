namespace Notcho.Platform;

/// <summary>
/// The arithmetic both heads draw with, in points (a head scales to its pixels): where a drag's shape ends once Shift
/// keeps it straight or square, an arrow's head, the box a circle or rectangle fills, and which pen points are worth keeping.
/// </summary>
public static class DrawGeometry
{
    /// <summary>A pen point closer than this to the last one kept adds nothing to the line, only work for every redraw.</summary>
    public const double PenStep = 1.5;

    /// <summary>A drag shorter than this, for anything but the pen, was a click: nothing is drawn.</summary>
    public const double MinDrag = 3;

    /// <summary>The arrow's head is this many times the line's width long, never shorter than <see cref="MinHead"/>.</summary>
    const double HeadPerWidth = 3.5;
    const double MinHead = 12;
    /// <summary>Half the angle at the arrow's tip.</summary>
    const double HeadAngle = 26 * Math.PI / 180;

    /// <summary>
    /// Where a drag's shape ends: as dragged, or with Shift held, an arrow kept to the nearest 45°, a circle or rectangle
    /// kept as wide as it's tall (the larger of the two, towards wherever the pointer is), and the ruler kept level or upright.
    /// </summary>
    public static DrawPoint End(DrawTool tool, DrawPoint from, DrawPoint to, bool shift)
    {
        if (!shift)
            return to;
        var dx = to.X - from.X;
        var dy = to.Y - from.Y;
        switch (tool)
        {
            case DrawTool.Arrow:
                var length = Math.Sqrt(dx * dx + dy * dy);
                var angle = Math.Round(Math.Atan2(dy, dx) / (Math.PI / 4)) * (Math.PI / 4);
                return new DrawPoint(from.X + Math.Round(Math.Cos(angle) * length, 6), from.Y + Math.Round(Math.Sin(angle) * length, 6));
            case DrawTool.Circle:
            case DrawTool.Rectangle:
                var side = Math.Max(Math.Abs(dx), Math.Abs(dy));
                return new DrawPoint(from.X + side * Sign(dx), from.Y + side * Sign(dy));
            case DrawTool.Ruler:
                return ScreenRuler.Snap(from, to);
            default:
                return to;
        }
    }

    /// <summary>The box between two corners, whichever way the drag went: left, top, width, height.</summary>
    public static (double X, double Y, double Width, double Height) Box(DrawPoint a, DrawPoint b)
        => (Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y));

    /// <summary>A drag far enough to draw something; a pen stroke always is, so a click leaves a dot.</summary>
    public static bool IsShape(DrawTool tool, DrawPoint from, DrawPoint to)
        => tool.IsFreehand() || tool is DrawTool.Steps or DrawTool.Text || Distance(from, to) >= MinDrag;

    /// <summary>A tool that keeps every point the pointer passes (the pen, the highlighter), rather than where a drag starts and ends.</summary>
    public static bool IsFreehand(this DrawTool tool) => tool is DrawTool.Pen or DrawTool.Highlighter;

    /// <summary>The next pen point is far enough from the last one kept to be worth keeping.</summary>
    public static bool Keeps(DrawPoint last, DrawPoint next) => Distance(last, next) >= PenStep;

    /// <summary>
    /// An arrow's head: its two back corners, and where the line should stop (the middle of the head's back edge) so its
    /// square end never pokes through the tip. A short arrow gets a head no longer than half of it.
    /// </summary>
    public static (DrawPoint Left, DrawPoint Right, DrawPoint LineEnd) ArrowHead(DrawPoint from, DrawPoint to, double width)
    {
        var length = Distance(from, to);
        var head = Math.Min(Math.Max(MinHead, width * HeadPerWidth), length / 2);
        var angle = Math.Atan2(to.Y - from.Y, to.X - from.X);
        var back = Math.Cos(HeadAngle) * head;
        DrawPoint Corner(double side) => new(to.X - head * Math.Cos(angle + side), to.Y - head * Math.Sin(angle + side));
        return (Corner(HeadAngle), Corner(-HeadAngle), new DrawPoint(to.X - back * Math.Cos(angle), to.Y - back * Math.Sin(angle)));
    }

    public static double Distance(DrawPoint a, DrawPoint b)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>A drag straight down or across still has a side for Shift to grow the other way towards.</summary>
    static double Sign(double value) => value < 0 ? -1 : 1;
}

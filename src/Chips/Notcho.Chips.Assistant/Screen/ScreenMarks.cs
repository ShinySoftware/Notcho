using Notcho.Platform;

namespace Notcho.Screen;

/// <summary>What <c>screen_mark</c> draws on the screen.</summary>
enum ScreenMarkKind
{
    /// <summary>An ellipse round it.</summary>
    Circle,
    /// <summary>An arrow pointing at it from beside it.</summary>
    Arrow,
    /// <summary>A rectangle round it.</summary>
    Box,
    /// <summary>A wide see-through stroke across it, as a highlighter marks text.</summary>
    Highlight
}

/// <summary>
/// The shapes the Assistant marks the screen with, made from a box on the desktop: what Draw's overlay is handed
/// (<see cref="IScreenDrawing.Sketch"/>). Pure, so what's drawn round a control is tested rather than looked at.
/// </summary>
static class ScreenMarks
{
    /// <summary>How thick a circle's, a box's or an arrow's line is, in points.</summary>
    public const double Line = 4;

    /// <summary>How far an arrow reaches, in points, from where it starts to what it points at.</summary>
    public const double ArrowReach = 90;

    /// <summary>The smallest a circle or a box is drawn, in points, so a point or a tiny control is still marked plainly.</summary>
    public const double Smallest = 36;

    /// <summary>A mark's kind by its name in the tool's schema; null for one it doesn't have.</summary>
    public static ScreenMarkKind? Parse(string? name) => name?.Trim().ToLowerInvariant() switch
    {
        "circle" => ScreenMarkKind.Circle,
        "arrow" => ScreenMarkKind.Arrow,
        "box" or "rectangle" => ScreenMarkKind.Box,
        "highlight" => ScreenMarkKind.Highlight,
        _ => null
    };

    /// <summary>
    /// The shape for a mark of <paramref name="kind"/> on <paramref name="target"/> (a control's frame, or a point as an
    /// empty box), in the desktop's points, kept on <paramref name="display"/> where it can be.
    /// </summary>
    public static DrawShape Shape(ScreenMarkKind kind, CaptureRect target, CaptureRect display, Color colour) => kind switch
    {
        ScreenMarkKind.Circle => Box(DrawTool.Circle, Grown(target, Math.Max(8, Math.Max(target.Width, target.Height) * 0.15)), colour),
        ScreenMarkKind.Box => Box(DrawTool.Rectangle, Grown(target, 4), colour),
        ScreenMarkKind.Highlight => Highlight(target, colour),
        _ => Arrow(target, display, colour)
    };

    /// <summary>An arrow from where a drag starts to where it ends, in the desktop's points: a dry run's drag.</summary>
    public static DrawShape Drag(DrawPoint from, DrawPoint to, Color colour) => new(DrawTool.Arrow, new DrawStyle(colour, Line), [from, to]);

    static DrawShape Box(DrawTool tool, CaptureRect box, Color colour)
        => new(tool, new DrawStyle(colour, Line), [new DrawPoint(box.X, box.Y), new DrawPoint(box.Right, box.Bottom)]);

    /// <summary>The box grown by <paramref name="by"/> on every side, and to <see cref="Smallest"/> round its middle.</summary>
    static CaptureRect Grown(CaptureRect box, double by)
    {
        var width = Math.Max(Smallest, box.Width + by * 2);
        var height = Math.Max(Smallest, box.Height + by * 2);
        var middleX = box.X + box.Width / 2;
        var middleY = box.Y + box.Height / 2;
        return new CaptureRect(middleX - width / 2, middleY - height / 2, width, height);
    }

    /// <summary>
    /// A stroke along the middle of the box, as tall as it (within the highlighter's sizes), and at least
    /// <see cref="Smallest"/> long.
    /// </summary>
    static DrawShape Highlight(CaptureRect target, Color colour)
    {
        var size = PointerTools.Size(DrawTool.Highlighter);
        var width = Math.Clamp(target.Height, size.Min, size.Max);
        var length = Math.Max(Smallest, target.Width);
        var left = target.X + target.Width / 2 - length / 2;
        var middle = target.Y + target.Height / 2;
        return new DrawShape(DrawTool.Highlighter, new DrawStyle(colour, width),
            [new DrawPoint(left, middle), new DrawPoint(left + length / 2, middle), new DrawPoint(left + length, middle)]);
    }

    /// <summary>
    /// An arrow ending just off the box's left side, coming from up and to the left; from the right instead when there
    /// isn't the room on the display to the left.
    /// </summary>
    static DrawShape Arrow(CaptureRect target, CaptureRect display, Color colour)
    {
        var middle = target.Y + target.Height / 2;
        var rise = ArrowReach * 0.6;
        var fromLeft = target.X - 6 - ArrowReach >= display.X;
        var end = fromLeft ? new DrawPoint(target.X - 6, middle) : new DrawPoint(target.Right + 6, middle);
        var startX = fromLeft ? end.X - ArrowReach : end.X + ArrowReach;
        var startY = middle - rise >= display.Y ? middle - rise : middle + rise;
        return new DrawShape(DrawTool.Arrow, new DrawStyle(colour, Line), [new DrawPoint(startX, startY), end]);
    }
}

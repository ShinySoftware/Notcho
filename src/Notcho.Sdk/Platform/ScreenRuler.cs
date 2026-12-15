using System.Globalization;

namespace Notcho.Platform;

/// <summary>
/// What the ruler measures between two points on one display, in the display's own pixels: the distance (and in points,
/// where a point isn't one pixel), the box the drag spans, and the angle as a protractor reads it.
/// </summary>
/// <param name="Pixels">The distance, in the display's pixels.</param>
/// <param name="Points">The distance in points (on Windows, effective pixels), as the overlay draws in.</param>
/// <param name="Width">How far across the drag went, in pixels, whichever way.</param>
/// <param name="Height">How far up or down the drag went, in pixels, whichever way.</param>
/// <param name="Angle">Degrees anticlockwise from pointing right, as on a protractor (the screen's y grows downwards): 0 up to 360.</param>
/// <param name="Scale">The display's pixels to a point: 2 on a Retina display, 1.5 at Windows' 150%.</param>
public readonly record struct RulerReading(double Pixels, double Points, double Width, double Height, double Angle, double Scale)
{
    /// <summary>A point is more than one pixel here, so the distance is worth saying in both.</summary>
    public bool IsScaled => Math.Abs(this.Scale - 1) > 0.001;
}

/// <summary>
/// The arithmetic both heads draw the ruler with: what a drag measures, Shift keeping it level or upright, the tick marks
/// along its line (spaced in whole, round numbers of pixels, never too close to tell apart), and where its readout sits.
/// The overlay draws in points, so everything it places is in points; what's measured is in the display's pixels.
/// </summary>
public static class ScreenRuler
{
    /// <summary>Ticks are never closer than this, in points, however many pixels each stands for.</summary>
    public const double MinTickGap = 6;

    /// <summary>A minor tick's length off the line, in points.</summary>
    public const double TickLength = 5;

    /// <summary>A major tick's length off the line, in points: every few minor ones, on a rounder number.</summary>
    public const double MajorTickLength = 10;

    /// <summary>The bar across each end of the line, in points, so where the measure starts and stops is plain.</summary>
    public const double CapLength = 16;

    /// <summary>The readout sits this far past the end of the line, in points.</summary>
    public const double LabelGap = 14;

    /// <summary>The readout is kept at least this far inside the display's edges, in points.</summary>
    public const double LabelMargin = 8;

    /// <summary>More ticks than this along one line would be drawn as a smear: a longer line has none past it.</summary>
    const int MaxTicks = 2000;

    /// <summary>What a drag from <paramref name="from"/> to <paramref name="to"/>, in points, measures on a display <paramref name="scale"/> pixels to the point.</summary>
    public static RulerReading Measure(DrawPoint from, DrawPoint to, double scale)
    {
        var s = Scale(scale);
        var points = DrawGeometry.Distance(from, to);
        return new RulerReading(points * s, points, Math.Abs(to.X - from.X) * s, Math.Abs(to.Y - from.Y) * s, Angle(from, to), s);
    }

    /// <summary>
    /// The line's angle in degrees, anticlockwise from pointing right as on a protractor (the screen's y grows downwards, so
    /// a drag up and to the right is 45), from 0 up to but never 360. A drag that hasn't gone anywhere is 0.
    /// </summary>
    public static double Angle(DrawPoint from, DrawPoint to)
    {
        var degrees = Math.Atan2(from.Y - to.Y, to.X - from.X) * 180 / Math.PI;
        return degrees < 0 ? degrees + 360 : degrees;
    }

    /// <summary>Where a drag ends with Shift held: kept level or upright, whichever it's nearer, as long as it was dragged.</summary>
    public static DrawPoint Snap(DrawPoint from, DrawPoint to)
        => Math.Abs(to.X - from.X) >= Math.Abs(to.Y - from.Y) ? to with { Y = from.Y } : to with { X = from.X };

    /// <summary>
    /// How far apart the ticks are, in pixels, on a display <paramref name="scale"/> pixels to the point: the smallest of 1,
    /// 2, 5, 10, 20, 50… that leaves <see cref="MinTickGap"/> points between them; and every how many a tick is a major one,
    /// so the major ticks fall on round numbers (every 50 or 100 pixels, say).
    /// </summary>
    public static (double Step, int MajorEvery) TickStep(double scale)
    {
        var s = Scale(scale);
        var power = 1.0;
        while (true)
        {
            foreach (var lead in (ReadOnlySpan<int>)[1, 2, 5])
            {
                var step = lead * power;
                if (step / s >= MinTickGap)
                    return (step, lead == 5 ? 2 : 5);
            }
            power *= 10;
        }
    }

    /// <summary>
    /// The ticks along a line <paramref name="points"/> long on a display <paramref name="scale"/> pixels to the point: how
    /// far along each is, in points, and whether it's a major one. None at either end, where the caps are.
    /// </summary>
    public static IReadOnlyList<(double At, bool Major)> Ticks(double points, double scale)
    {
        var s = Scale(scale);
        var (step, majorEvery) = TickStep(s);
        var pixels = points * s;
        var count = Double.IsFinite(pixels) ? (int)Math.Min(MaxTicks, Math.Floor(pixels / step)) : 0;
        return Enumerable.Range(1, Math.Max(0, count))
            .Where(i => i * step < pixels)
            .Select(i => (i * step / s, i % majorEvery == 0))
            .ToList();
    }

    /// <summary>
    /// A point <paramref name="along"/> the line from <paramref name="from"/> towards <paramref name="to"/>, moved
    /// <paramref name="side"/> off it at a right angle (positive is to the line's right as it's drawn: below a line drawn
    /// to the right). A line with no length runs to the right.
    /// </summary>
    public static DrawPoint Along(DrawPoint from, DrawPoint to, double along, double side)
    {
        var (ux, uy) = Direction(from, to);
        return new DrawPoint(from.X + ux * along - uy * side, from.Y + uy * along + ux * side);
    }

    /// <summary>
    /// Where the readout goes, its top-left in points: just past the end of the line, along it, so it never sits on what's
    /// measured, and kept inside a display <paramref name="boundsWidth"/> by <paramref name="boundsHeight"/> points.
    /// </summary>
    public static DrawPoint LabelAt(DrawPoint from, DrawPoint to, double width, double height, double boundsWidth, double boundsHeight)
    {
        var (ux, uy) = Direction(from, to);
        // Far enough along that the readout's nearest edge, whichever way the line points, is the gap past the end.
        var reach = LabelGap + Math.Abs(ux) * width / 2 + Math.Abs(uy) * height / 2;
        var x = to.X + ux * reach - width / 2;
        var y = to.Y + uy * reach - height / 2;
        return new DrawPoint(Keep(x, width, boundsWidth), Keep(y, height, boundsHeight));
    }

    /// <summary>
    /// The readout's two lines: the distance in pixels, with points beside it where a point isn't one pixel
    /// (<paramref name="pointsUnit"/>: "pt" on a Mac, "epx" on Windows), then the box the drag spans and the angle. The
    /// box is left out of a line that's level or upright, as one side of it is nothing. Numbers are in the person's own way
    /// of writing them; the units are symbols, the same in every language.
    /// </summary>
    public static (string Distance, string Detail) Label(RulerReading reading, string pointsUnit, IFormatProvider? culture = null)
    {
        var c = culture ?? CultureInfo.CurrentCulture;
        var distance = $"{Number(reading.Pixels, c)} px";
        if (reading.IsScaled)
            distance += $"  ·  {Number(reading.Points, c)} {pointsUnit}";
        var angle = Math.Round(reading.Angle, 1);
        var degrees = (angle >= 360 ? 0 : angle).ToString("0.#", c) + "°";
        var width = Math.Round(reading.Width);
        var height = Math.Round(reading.Height);
        var detail = width > 0 && height > 0 ? $"{Number(width, c)} × {Number(height, c)} px  ·  {degrees}" : degrees;
        return (distance, detail);
    }

    /// <summary>A length as the readout shows it: whole pixels when it's within a tenth of one, else to a tenth.</summary>
    static string Number(double value, IFormatProvider culture) => Math.Round(value, 1).ToString("#,##0.#", culture);

    /// <summary>The line's direction as a unit vector, or to the right when it has no length yet.</summary>
    static (double X, double Y) Direction(DrawPoint from, DrawPoint to)
    {
        var length = DrawGeometry.Distance(from, to);
        return length < 0.001 ? (1, 0) : ((to.X - from.X) / length, (to.Y - from.Y) / length);
    }

    /// <summary>Something <paramref name="size"/> across starting at <paramref name="start"/>, moved inside <paramref name="bounds"/> with a margin.</summary>
    static double Keep(double start, double size, double bounds)
        => Math.Max(LabelMargin, Math.Min(start, bounds - size - LabelMargin));

    /// <summary>A display's scale as given, or one pixel to the point when it's nothing, less, or not a number at all.</summary>
    static double Scale(double scale) => Double.IsFinite(scale) && scale > 0 ? scale : 1;
}

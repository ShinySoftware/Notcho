namespace Notcho.Platform;

/// <summary>
/// The arithmetic both heads draw the pointer tools with (spotlight, magnifier, laser), in points: which tools they are,
/// the one size each has, the box the loupe enlarges, and the box a redraw has to cover as the pointer moves.
/// </summary>
public static class PointerTools
{
    /// <summary>The loupe's radius, in points, whatever it zooms.</summary>
    public const double LoupeRadius = 110;

    /// <summary>How dark the spotlight makes the rest of the display: the alpha of the black laid over it.</summary>
    public const double SpotlightDim = 0.62;

    /// <summary>How much of the spotlight's radius is its soft edge, from clear to dim.</summary>
    public const double SpotlightFeather = 0.22;

    /// <summary>How often the overlay looks where the pointer is while a pointer tool is on: about once a frame.</summary>
    public static readonly TimeSpan Frame = TimeSpan.FromMilliseconds(16);

    /// <summary>
    /// A tool that follows the pointer instead of drawing with drags: it never takes the mouse, draws nothing that stays,
    /// and has no colour of its own to keep until cleared.
    /// </summary>
    public static bool FollowsPointer(this DrawTool tool) => tool is DrawTool.Spotlight or DrawTool.Magnifier or DrawTool.Laser;

    /// <summary>A tool's colour shows in what it draws: every tool's but the spotlight's (it only dims) and the magnifier's.</summary>
    public static bool HasColour(this DrawTool tool) => tool is not (DrawTool.Spotlight or DrawTool.Magnifier);

    /// <summary>
    /// The one size a tool has, kept in its <see cref="DrawStyle.Width"/>: a drawing tool's line in points, the spotlight's
    /// radius in points, the magnifier's zoom (2 is twice as big), and the laser's dot across in points.
    /// </summary>
    public static (double Min, double Max, double Step, double Default) Size(DrawTool tool) => tool switch
    {
        DrawTool.Spotlight => (60, 400, 20, 140),
        DrawTool.Magnifier => (1.5, 5, 0.5, 2),
        DrawTool.Laser => (6, 30, 2, 12),
        _ => (DrawStyle.MinWidth, DrawStyle.MaxWidth, 1, DrawStyle.Default.Width)
    };

    /// <summary>
    /// What the loupe shows, on the display: the square around the pointer that, enlarged by <paramref name="zoom"/>,
    /// fills a loupe of <paramref name="radius"/>. Left, top, width, height.
    /// </summary>
    public static (double X, double Y, double Width, double Height) LoupeSource(DrawPoint pointer, double radius, double zoom)
    {
        var half = radius / Math.Max(1, zoom);
        return (pointer.X - half, pointer.Y - half, half * 2, half * 2);
    }

    /// <summary>
    /// The box a redraw needs as something round on the pointer moves from <paramref name="from"/> to <paramref name="to"/>:
    /// where it was and where it is, with <paramref name="radius"/> (and a little more for a shadow) around each.
    /// </summary>
    public static (double X, double Y, double Width, double Height) Dirty(DrawPoint from, DrawPoint to, double radius)
    {
        var r = radius + 4;
        var left = Math.Min(from.X, to.X) - r;
        var top = Math.Min(from.Y, to.Y) - r;
        return (left, top, Math.Max(from.X, to.X) + r - left, Math.Max(from.Y, to.Y) + r - top);
    }
}

/// <summary>
/// The laser's trail: where the pointer has been in the last <see cref="Life"/>, each point fading as it ages, so the dot
/// leaves a short streak that's gone half a second after the pointer stops.
/// </summary>
public sealed class LaserTrail
{
    /// <summary>How long a point of the trail lasts.</summary>
    public static readonly TimeSpan Life = TimeSpan.FromMilliseconds(500);

    /// <summary>A point closer than this to the last one adds nothing but work.</summary>
    const double Step = 1;

    readonly List<(DrawPoint Point, DateTimeOffset At)> points = [];

    /// <summary>Nothing left to draw: no point is younger than <see cref="Life"/>.</summary>
    public bool IsEmpty => this.points.Count == 0;

    /// <summary>The pointer is here now. A point that hasn't moved only keeps the last one fresh.</summary>
    public void Add(DrawPoint point, DateTimeOffset now)
    {
        this.Prune(now);
        if (this.points.Count > 0 && DrawGeometry.Distance(this.points[^1].Point, point) < Step)
            this.points[^1] = (this.points[^1].Point, now);
        else
            this.points.Add((point, now));
    }

    /// <summary>The trail as it is now, oldest first, each point with how much of it is left (1 new, towards 0 old).</summary>
    public IReadOnlyList<(DrawPoint Point, double Fade)> Visible(DateTimeOffset now)
    {
        this.Prune(now);
        return this.points.Select(p => (p.Point, 1 - (now - p.At) / Life)).ToList();
    }

    public void Clear() => this.points.Clear();

    void Prune(DateTimeOffset now) => this.points.RemoveAll(p => now - p.At >= Life);
}

/// <summary>
/// Showing keys and clicks: how a click's ring ripples out and fades, and how long a key's pill stays. Both heads draw
/// with these, so a click and a key look and last the same on each.
/// </summary>
public static class InputEcho
{
    /// <summary>How long a click's ring lasts.</summary>
    public static readonly TimeSpan RippleLife = TimeSpan.FromMilliseconds(450);

    /// <summary>How long a key's pill stays with no other key, before it fades.</summary>
    public static readonly TimeSpan PillLife = TimeSpan.FromMilliseconds(1600);

    /// <summary>How long the pill takes to fade, at the end of <see cref="PillLife"/>.</summary>
    public static readonly TimeSpan PillFade = TimeSpan.FromMilliseconds(300);

    /// <summary>Where the pill sits: this far above the bottom of the display, in points.</summary>
    public const double PillBottom = 96;

    const double RippleFrom = 6;
    const double RippleTo = 34;

    /// <summary>A click's ring, this long after the click: its radius in points and its alpha; null once it's gone.</summary>
    public static (double Radius, double Alpha)? Ripple(TimeSpan elapsed)
    {
        if (elapsed < TimeSpan.Zero || elapsed >= RippleLife)
            return null;
        var t = elapsed / RippleLife;
        // Quick at first, easing out, as a ring in water does.
        var eased = 1 - (1 - t) * (1 - t);
        return (RippleFrom + (RippleTo - RippleFrom) * eased, 1 - t);
    }

    /// <summary>The pill's alpha this long after its last key: whole, then fading over <see cref="PillFade"/>, then gone.</summary>
    public static double PillAlpha(TimeSpan elapsed)
    {
        if (elapsed < TimeSpan.Zero || elapsed >= PillLife)
            return 0;
        var fadeFrom = PillLife - PillFade;
        return elapsed <= fadeFrom ? 1 : 1 - (elapsed - fadeFrom) / PillFade;
    }
}

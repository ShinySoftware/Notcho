namespace Notcho.Platform;

/// <summary>
/// The arithmetic both heads draw the pointer tools with (spotlight, magnifier, laser), in points: which tools they are,
/// the one size each has, the box the loupe enlarges, and the box a redraw has to cover as the pointer moves.
/// </summary>
public static class PointerTools
{
    /// <summary>The loupe's radius, in points, until the person makes it bigger or smaller (<see cref="Lens"/>).</summary>
    public const double LoupeRadius = 110;

    /// <summary>
    /// The loupe's radius, in points: small enough to leave the slide around it seen, big enough for a line of text. Scrolling
    /// with <see cref="Scrolled"/>'s modifier changes it by <see cref="Lens"/>'s step.
    /// </summary>
    public static readonly (double Min, double Max, double Step, double Default) Lens = (60, 260, 10, LoupeRadius);

    /// <summary>A notch of a mouse's wheel, in the units Windows gives it (<c>WHEEL_DELTA</c>).</summary>
    public const double WheelNotch = 120;

    /// <summary>A trackpad's precise scroll, in points, that counts as one notch of a wheel.</summary>
    public const double PointsPerNotch = 24;

    /// <summary>Each notch of the wheel zooms in (or out) by this much, so zooming feels the same at 2× as at 5×.</summary>
    const double ZoomPerNotch = 1.12;

    /// <summary>How long the zoom's readout stays after a change, whole, before it fades.</summary>
    public static readonly TimeSpan ReadoutLife = TimeSpan.FromMilliseconds(1100);

    /// <summary>How long the readout takes to fade, at the end of <see cref="ReadoutLife"/>.</summary>
    public static readonly TimeSpan ReadoutFade = TimeSpan.FromMilliseconds(350);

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

    /// <summary>
    /// A tool that leaves nothing on the screen once it stops, so how long its drawings stay doesn't apply and its key can be
    /// held or pressed on and off (<see cref="PointerKey"/>): the pointer tools, and the ruler, which takes drags but only
    /// measures them.
    /// </summary>
    public static bool LeavesNothing(this DrawTool tool) => tool.FollowsPointer() || tool == DrawTool.Ruler || tool.PlaysOnce();

    /// <summary>
    /// A tool a press plays once rather than shows while held or toggled: finding the pointer. It's never the tool drawing,
    /// so its key has no hold or toggle of its own.
    /// </summary>
    public static bool PlaysOnce(this DrawTool tool) => tool == DrawTool.Locate || tool.IsCelebration();

    /// <summary>A celebration (confetti, nachos, fireworks), played by an <see cref="Notcho.Services.ICelebrationPlayer"/>, not the overlay.</summary>
    public static bool IsCelebration(this DrawTool tool) => tool is DrawTool.Confetti or DrawTool.Nachos or DrawTool.Fireworks;

    /// <summary>The celebration a celebration tool plays; null for any other tool.</summary>
    public static Notcho.Services.DecorCelebrationKind? Celebration(this DrawTool tool) => tool switch
    {
        DrawTool.Confetti => Notcho.Services.DecorCelebrationKind.Confetti,
        DrawTool.Nachos => Notcho.Services.DecorCelebrationKind.Nachos,
        DrawTool.Fireworks => Notcho.Services.DecorCelebrationKind.Fireworks,
        _ => null
    };

    /// <summary>The celebration tool that plays a celebration.</summary>
    public static DrawTool Tool(this Notcho.Services.DecorCelebrationKind kind) => kind switch
    {
        Notcho.Services.DecorCelebrationKind.Nachos => DrawTool.Nachos,
        Notcho.Services.DecorCelebrationKind.Fireworks => DrawTool.Fireworks,
        _ => DrawTool.Confetti
    };

    /// <summary>A tool's colour shows in what it draws: every tool's but the spotlight's (it only dims), the magnifier's and the celebrations'.</summary>
    public static bool HasColour(this DrawTool tool) => tool is not (DrawTool.Spotlight or DrawTool.Magnifier) && !tool.IsCelebration();

    /// <summary>A tool has a size to set: every one but the celebrations, whose length and amount are the decorations' Settings.</summary>
    public static bool HasSize(this DrawTool tool) => !tool.IsCelebration();

    /// <summary>
    /// The one size a tool has, kept in its <see cref="DrawStyle.Width"/>: a drawing tool's line in points, the spotlight's
    /// radius in points, the magnifier's zoom (2 is twice as big), the laser's dot across in points, the ruler's line,
    /// thin so it never hides what's measured, how far out finding the pointer's rings start, the highlighter's stroke, a
    /// numbered badge's radius and the blur's pixels across, all in points.
    /// </summary>
    public static (double Min, double Max, double Step, double Default) Size(DrawTool tool) => tool switch
    {
        DrawTool.Spotlight => (60, 400, 20, 140),
        DrawTool.Magnifier => (1.5, 6, 0.5, 2),
        DrawTool.Laser => (6, 30, 2, 12),
        DrawTool.Ruler => (1, 4, 1, 2),
        DrawTool.Locate => (60, 300, 20, 160),
        DrawTool.Highlighter => (8, 40, 2, 18),
        DrawTool.Steps => (12, 32, 2, 18),
        DrawTool.Blur => (6, 32, 2, 14),
        DrawTool.Text => (16, 96, 4, 32),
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
    /// The same square kept to whole pixels of a display <paramref name="scale"/> pixels to the point, so the loupe's picture
    /// is read pixel for pixel and doesn't shimmer as the pointer moves by less than one. Draw it with
    /// <see cref="LoupeImage"/>, which puts it back where its pixels belong.
    /// </summary>
    public static (double X, double Y, double Width, double Height) LoupeSource(DrawPoint pointer, double radius, double zoom, double scale)
    {
        var (x, y, width, height) = LoupeSource(pointer, radius, zoom);
        var s = Math.Max(1, scale);
        var left = Math.Floor(x * s) / s;
        var top = Math.Floor(y * s) / s;
        return (left, top, Math.Ceiling((x + width) * s) / s - left, Math.Ceiling((y + height) * s) / s - top);
    }

    /// <summary>
    /// Where the loupe's picture of <paramref name="source"/> goes, for a loupe centred on <paramref name="centre"/> that
    /// shows what's around <paramref name="pointer"/> at <paramref name="zoom"/>: the source enlarged about the pointer,
    /// so a source kept to whole pixels lands exactly where it would have.
    /// </summary>
    public static (double X, double Y, double Width, double Height) LoupeImage((double X, double Y, double Width, double Height) source, DrawPoint pointer, DrawPoint centre, double zoom)
    {
        var z = Math.Max(1, zoom);
        return (centre.X + (source.X - pointer.X) * z, centre.Y + (source.Y - pointer.Y) * z, source.Width * z, source.Height * z);
    }

    /// <summary>
    /// A scroll over the magnifier, in notches of a wheel (a trackpad's points over <see cref="PointsPerNotch"/>, Windows'
    /// units over <see cref="WheelNotch"/>; up or away is more): it zooms in or out, or with the modifier held
    /// (<paramref name="resize"/>) makes the lens bigger or smaller, each within its limits. The new zoom and radius.
    /// </summary>
    public static (double Zoom, double Lens) Scrolled(double zoom, double lens, double notches, bool resize)
    {
        var size = Size(DrawTool.Magnifier);
        if (!Double.IsFinite(notches) || notches == 0)
            return (Math.Clamp(zoom, size.Min, size.Max), Math.Clamp(lens, Lens.Min, Lens.Max));
        if (resize)
            return (Math.Clamp(zoom, size.Min, size.Max), Math.Clamp(Math.Round(lens + notches * Lens.Step), Lens.Min, Lens.Max));
        // Rounded to a hundredth, so the readout and what's stored are never 2.4999999.
        return (Math.Clamp(Math.Round(zoom * Math.Pow(ZoomPerNotch, notches), 2), size.Min, size.Max), Math.Clamp(lens, Lens.Min, Lens.Max));
    }

    /// <summary>The zoom as the loupe's readout shows it: "2.5×", one decimal at most, in the person's own way of writing it.</summary>
    public static string ZoomLabel(double zoom, IFormatProvider? culture = null)
        => Math.Round(zoom, 1).ToString("0.#", culture ?? System.Globalization.CultureInfo.CurrentCulture) + "×";

    /// <summary>The readout's alpha this long after the last change: whole, then fading over <see cref="ReadoutFade"/>, then gone.</summary>
    public static double ReadoutAlpha(TimeSpan elapsed)
    {
        if (elapsed < TimeSpan.Zero || elapsed >= ReadoutLife)
            return 0;
        var fadeFrom = ReadoutLife - ReadoutFade;
        return elapsed <= fadeFrom ? 1 : 1 - (elapsed - fadeFrom) / ReadoutFade;
    }

    /// <summary>A tool that needs to see the screen under the overlay (Screen Recording on a Mac): the magnifier and the blur.</summary>
    public static bool SeesScreen(this DrawTool tool) => tool is DrawTool.Magnifier or DrawTool.Blur;

    /// <summary>
    /// How long a new tool's drawings stay to start with: numbered badges and blurs until cleared (a walkthrough, and what
    /// mustn't be seen), everything else until released.
    /// </summary>
    public static bool KeepsUntilCleared(this DrawTool tool) => tool is DrawTool.Steps or DrawTool.Blur or DrawTool.Text;

    /// <summary>A tool that asks for words before it draws (the text tool): its key or button asks, and Add starts it.</summary>
    public static bool AsksFirst(this DrawTool tool) => tool == DrawTool.Text;

    /// <summary>A tool that can be left where it is while the pointer moves on: only the magnifier, as a lens over one spot.</summary>
    public static bool Pins(this DrawTool tool) => tool == DrawTool.Magnifier;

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

/// <summary>What a pointer tool's key asks for, pressed or let go (see <see cref="PointerKey"/>).</summary>
public enum PointerKeyAction
{
    /// <summary>Nothing changes.</summary>
    None,
    /// <summary>The tool shows, following the pointer.</summary>
    Show,
    /// <summary>The tool goes.</summary>
    Hide,
    /// <summary>The magnifier stays where it is while the pointer moves on.</summary>
    Pin,
    /// <summary>The magnifier follows the pointer again.</summary>
    Unpin
}

/// <summary>
/// A pointer tool's key, as the person uses it. Held (the first way every tool had): pressing shows the tool and letting
/// go hides it, and for the magnifier a quick tap (shorter than <see cref="Tap"/>) leaves the lens pinned where it is
/// instead, the next press picking it up again to follow the pointer while held. Toggled: a press shows the tool and the
/// next hides it, and for the magnifier holding the key for <see cref="LongPress"/> pins or unpins it instead of hiding
/// it. Both are decided as the key comes up, so nothing shows that's taken away a moment later. One for each tool's key.
/// </summary>
public sealed class PointerKey
{
    /// <summary>A press let go sooner than this, with the key held to show the tool, was a tap: it pins the magnifier.</summary>
    public static readonly TimeSpan Tap = TimeSpan.FromMilliseconds(300);

    /// <summary>A press held this long, with the key pressed to show and hide the tool, pins or unpins the magnifier.</summary>
    public static readonly TimeSpan LongPress = TimeSpan.FromMilliseconds(500);

    DateTimeOffset downAt;
    bool shownAtDown;
    bool pinnedAtDown;

    /// <summary>The key went down, with the tool <paramref name="shown"/> or not and the lens <paramref name="pinned"/> or not.</summary>
    public PointerKeyAction Down(bool toggles, bool shown, bool pinned, DateTimeOffset now)
    {
        this.downAt = now;
        this.shownAtDown = shown;
        this.pinnedAtDown = shown && pinned;
        if (!shown)
            return PointerKeyAction.Show;
        // Held, the key of a pinned lens picks it up: it follows the pointer for as long as it's held.
        return !toggles && this.pinnedAtDown ? PointerKeyAction.Unpin : PointerKeyAction.None;
    }

    /// <summary>The key came up. <paramref name="pins"/>: the tool can be pinned (<see cref="PointerTools.Pins"/>).</summary>
    public PointerKeyAction Up(bool toggles, bool pins, bool shown, bool pinned, DateTimeOffset now)
    {
        if (!shown)
            return PointerKeyAction.None;
        var held = now - this.downAt;
        if (toggles)
        {
            // The press that showed it: it stays until the next.
            if (!this.shownAtDown)
                return PointerKeyAction.None;
            if (pins && held >= LongPress)
                return pinned ? PointerKeyAction.Unpin : PointerKeyAction.Pin;
            return PointerKeyAction.Hide;
        }
        // A lens picked up goes when it's let go; one shown with a tap stays where it is.
        return pins && !this.pinnedAtDown && held < Tap ? PointerKeyAction.Pin : PointerKeyAction.Hide;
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

/// <summary>
/// Finding the pointer, worked out from the time since the press alone so both heads draw the same: rings that start
/// wide and close in on the pointer one after another, quick at the end, then a small ring popping out from it as they
/// land. Plain arithmetic, tested.
/// </summary>
public static class PointerLocate
{
    /// <summary>How many rings close in.</summary>
    public const int Rings = 3;

    /// <summary>How long each ring takes to close in.</summary>
    public static readonly TimeSpan Closing = TimeSpan.FromMilliseconds(550);

    /// <summary>How long after one ring the next starts.</summary>
    public static readonly TimeSpan Stagger = TimeSpan.FromMilliseconds(140);

    /// <summary>How long the last ring's pop takes, once it lands.</summary>
    public static readonly TimeSpan Pop = TimeSpan.FromMilliseconds(320);

    /// <summary>How long the whole of it plays: then there's nothing left to draw.</summary>
    public static readonly TimeSpan Life = Stagger * (Rings - 1) + Closing + Pop;

    /// <summary>Where a ring ends, in points from the pointer: just round the arrow, so it's never hidden.</summary>
    public const double Landing = 14;

    /// <summary>How far the pop goes out from the pointer, in points.</summary>
    const double PopTo = 46;

    /// <summary>A ring's line, in points; drawn on a darker one a little wider, so it reads on a light slide and a dark one.</summary>
    public const double Line = 4;

    /// <summary>
    /// The rings to draw this long after the press, for rings that start <paramref name="radius"/> points out: each one's
    /// radius and alpha, the widest first. Empty before the press and once it's played.
    /// </summary>
    public static IReadOnlyList<(double Radius, double Alpha)> At(TimeSpan elapsed, double radius)
    {
        if (elapsed < TimeSpan.Zero || elapsed >= Life)
            return [];
        var from = Math.Max(radius, Landing * 2);
        var rings = new List<(double Radius, double Alpha)>(Rings + 1);
        for (var i = 0; i < Rings; i++)
        {
            var t = (elapsed - Stagger * i) / Closing;
            if (t is >= 0 and < 1)
            {
                // Slow to start and quick to land, as if pulled in; each one a little smaller than the one before.
                var eased = t * t * t;
                var start = from * (1 - 0.12 * i);
                var alpha = Math.Min(1, t / 0.12) * (t > 0.85 ? 0.6 + 0.4 * (1 - t) / 0.15 : 1);
                rings.Add((start + (Landing - start) * eased, alpha));
            }
        }
        var popped = (elapsed - (Stagger * (Rings - 1) + Closing)) / Pop;
        if (popped is >= 0 and < 1)
        {
            var eased = 1 - (1 - popped) * (1 - popped);
            rings.Add((Landing + (PopTo - Landing) * eased, 1 - popped));
        }
        // A later ring may be wider for a moment as the one before it speeds up: the widest is always first.
        rings.Sort((x, y) => y.Radius.CompareTo(x.Radius));
        return rings;
    }

    /// <summary>How far from the pointer anything is drawn, for rings that start <paramref name="radius"/> out, with their line.</summary>
    public static double Reach(double radius) => Math.Max(Math.Max(radius, Landing * 2), PopTo) + Line * 2;
}

/// <summary>
/// The marks a drawing tool leaves that aren't lines, worked out alike on both heads: the highlighter's ink, a numbered
/// badge's number and colours, and how coarse a blur's picture is.
/// </summary>
public static class DrawMarks
{
    /// <summary>How much of the highlighter's colour shows: enough to see, little enough to read through.</summary>
    public const double HighlighterAlpha = 0.4;

    /// <summary>How often a blur takes a new picture of what's under it, so what changes there stays hidden.</summary>
    public static readonly TimeSpan BlurRefresh = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// The number on the badge at <paramref name="index"/> among <paramref name="shapes"/> (in the order drawn): how many
    /// numbered badges there are up to and including it, from 1. Zero for anything that isn't one.
    /// </summary>
    public static int Number(IReadOnlyList<DrawShape> shapes, int index)
        => index < 0 || index >= shapes.Count || shapes[index].Tool != DrawTool.Steps
            ? 0
            : shapes.Take(index + 1).Count(s => s.Tool == DrawTool.Steps);

    /// <summary>The badge's number in black on a light colour and white on a dark one, so it's read on any.</summary>
    public static bool DarkInk(Color colour) => 0.2126 * colour.Red + 0.7152 * colour.Green + 0.0722 * colour.Blue > 0.6;

    /// <summary>The text tool's words as lines: trimmed, empty lines kept between others but none at either end; empty for none.</summary>
    public static IReadOnlyList<string> Lines(string? text)
    {
        var lines = (text ?? "").Replace("\r\n", "\n").Split('\n').Select(l => l.TrimEnd()).ToList();
        var first = lines.FindIndex(l => l.Length > 0);
        if (first < 0)
            return [];
        var last = lines.FindLastIndex(l => l.Length > 0);
        return lines.GetRange(first, last - first + 1);
    }

    /// <summary>The label round the text: this much of the text's size inside its edge, across and down.</summary>
    public static (double Across, double Down) LabelPadding(double size) => (size * 0.45, size * 0.25);

    /// <summary>
    /// How many blocks across and down a blur of <paramref name="width"/> by <paramref name="height"/> points is drawn in,
    /// each <paramref name="block"/> points: at least one each way, so even a thin box hides what's under it.
    /// </summary>
    public static (int Across, int Down) Blocks(double width, double height, double block)
    {
        var b = Math.Max(1, block);
        return (Math.Max(1, (int)Math.Ceiling(Math.Abs(width) / b)), Math.Max(1, (int)Math.Ceiling(Math.Abs(height) / b)));
    }
}

/// <summary>
/// Where an audience's reaction is as it floats up a display, in closed form from how long it's been up and a number of its
/// own (so many sent at once spread out and sway differently): it rises from near the bottom right corner most of the way
/// up, swaying, growing in at the start and fading over its last stretch. Measured in the display's points from its top left.
/// </summary>
public static class ReactionFloat
{
    /// <summary>How long one is up.</summary>
    public static readonly TimeSpan Life = TimeSpan.FromSeconds(3.4);

    /// <summary>The most shown at once on a display; past that the oldest goes, so a room tapping fast never piles up.</summary>
    public const int MaxShown = 40;

    /// <summary>A reaction's size in points when it's fully in.</summary>
    public const double Size = 46;

    /// <summary>How far in from the right edge the reactions rise, and how far apart their lanes are.</summary>
    public const double Margin = 70, Lane = 26;

    /// <summary>
    /// Where a reaction is <paramref name="elapsed"/> after it came, on a display <paramref name="width"/> by
    /// <paramref name="height"/>: its centre, its size and its alpha; null once it's gone.
    /// </summary>
    public static (DrawPoint At, double Size, double Alpha)? At(TimeSpan elapsed, int seed, double width, double height)
    {
        if (elapsed < TimeSpan.Zero || elapsed >= Life)
            return null;
        var t = elapsed.TotalSeconds / Life.TotalSeconds;
        var lane = ((seed % 5) + 5) % 5;
        var phase = (((seed / 5) % 7) + 7) % 7 * 0.9;
        // Easing out: quick off the bottom, slowing as it nears the top.
        var rise = 1 - Math.Pow(1 - t, 1.6);
        var x = width - Margin - lane * Lane + Math.Sin(t * Math.PI * 2.2 + phase) * 18;
        var y = height - Size - rise * height * 0.6;
        var grow = Math.Min(1, elapsed.TotalSeconds / 0.22);
        var size = Size * (0.6 + 0.4 * grow);
        var alpha = t < 0.65 ? 1 : Math.Max(0, 1 - (t - 0.65) / 0.35);
        return (new DrawPoint(x, y), size, alpha);
    }
}


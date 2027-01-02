namespace Notcho.Platform;

/// <summary>The left or right edge of a display, where a side notch can be. Stored by name: never renamed.</summary>
public enum NotchSide
{
    Left,
    Right
}

/// <summary>Which half of a lip the pointer is on, for an edge holding two shelves.</summary>
public enum SideHalf
{
    Top,
    Bottom
}

/// <summary>
/// A display as the side notches see it, in points from the top left of the primary display, y down (as
/// <see cref="IDesktopWidgetWindows"/> has them).
/// </summary>
/// <param name="Id">The display's id, as the top notch's are spelled (<c>NotchDisplay.Id</c> on a Mac, a monitor's device name on Windows).</param>
/// <param name="Name">What the person calls it, for Settings.</param>
/// <param name="Frame">The whole display.</param>
/// <param name="Usable">The display without the menu bar, the Dock or the taskbar.</param>
/// <param name="DockSide">The left or right edge the Dock or the taskbar is on, if it's on one: that edge has no side.</param>
public sealed record SideDisplay(string Id, string Name, Rect Frame, Rect Usable, bool IsPrimary, NotchSide? DockSide = null);

/// <summary>
/// A lip drawn at an edge: the window it's drawn in (<see cref="Area"/>, which stays put while the pointer comes and goes)
/// and the pill inside it (<see cref="Pill"/>, which swells), both in the displays' points, in a colour.
/// </summary>
/// <param name="Key">The display's id and the side, so a head can keep one window per lip.</param>
public sealed record SideLip(string Key, Rect Area, Rect Pill, double Red, double Green, double Blue, double Opacity);

/// <summary>A side on one display's edge, and the stretch of it its lip runs along (from and to, y).</summary>
public sealed record SideSpot(SideDisplay Display, NotchSide Side, double From, double To)
{
    /// <summary>The display's id and the side: one lip, one rest, one shelf each.</summary>
    public string Key => $"{this.Display.Id}|{this.Side}";

    public (double From, double To) Span => (this.From, this.To);
}

/// <summary>
/// The side notches' arithmetic, with no platform or view in it so it's tested: which edges a display offers, where the
/// lip sits, how it swells as the pointer comes near, when a rest at the edge counts, its halves, and where the shelf
/// goes when it slides out.
/// </summary>
public static class SideEdge
{
    /// <summary>How thick the lip is with the pointer far away, in points.</summary>
    public const double RestThickness = 4;

    /// <summary>How thick it is with the pointer at the edge beside it.</summary>
    public const double SwollenThickness = 11;

    /// <summary>How near the pointer starts the lip swelling, in points from it.</summary>
    public const double SwellReach = 90;

    /// <summary>The swelling is kept in this many steps, so the pointer's every point of movement doesn't draw the lip again.</summary>
    public const int SwellSteps = 16;

    /// <summary>The shortest and longest a lip is along its edge. Never more than half the display's usable height.</summary>
    public const double MinLength = 80;
    public const double MaxLength = 220;

    /// <summary>How near the edge the pointer counts as at it, in points: a Windows display at 150% ends a fraction short.</summary>
    public const double EdgeBand = 2;

    /// <summary>Past either end of the lip that a rest still counts, so it needn't be hit exactly.</summary>
    public const double SpanSlack = 24;

    /// <summary>How far outside the shelf the pointer can stray before it folds away.</summary>
    public const double KeepMargin = 16;

    /// <summary>Kept clear above and below the shelf, inside the usable area.</summary>
    public const double ShelfMargin = 8;

    /// <summary>The widest a shelf is, as a share of the display's usable width.</summary>
    public const double MaxShelfShare = 0.45;

    /// <summary>The rests Settings offers, in milliseconds.</summary>
    public static readonly IReadOnlyList<int> Rests = [300, 500, 1000];

    /// <summary>The rest until one is picked.</summary>
    public const int DefaultRest = 500;

    static KvmEdge Kvm(NotchSide side) => side == NotchSide.Left ? KvmEdge.Left : KvmEdge.Right;

    /// <summary>
    /// The edges a display has a side on: the left and the right, unless the Dock or the taskbar is on it, or another
    /// display lies beyond it with too little of it left outer for a lip (as Keyboard and Mouse crosses only an outer edge,
    /// <see cref="KvmLayout.OuterStretches"/>).
    /// </summary>
    public static IReadOnlyList<NotchSide> Offered(IReadOnlyList<SideDisplay> displays, SideDisplay display)
        => new[] { NotchSide.Left, NotchSide.Right }
            .Where(side => side != display.DockSide)
            .Where(side => Stretch(displays, display, side, 0.5) != null)
            .ToList();

    /// <summary>
    /// Every side there is now: on each display picked (the primary alone when none is, or none of those picked is
    /// connected), on each edge turned on that the display offers, its lip where it was put (<paramref name="placeOf"/>).
    /// </summary>
    public static IReadOnlyList<SideSpot> Spots(IReadOnlyList<SideDisplay> displays, IReadOnlyList<string> picked, IReadOnlyList<NotchSide> edges, Func<SideDisplay, NotchSide, double> placeOf)
    {
        var on = displays.Where(d => picked.Contains(d.Id)).ToList();
        if (on.Count == 0)
            on = displays.Where(d => d.IsPrimary).Take(1).ToList();
        return on
            .SelectMany(d => Offered(displays, d).Where(edges.Contains).Select(side => (Display: d, Side: side)))
            .Select(s => (s.Display, s.Side, Span: Span(displays, s.Display, s.Side, placeOf(s.Display, s.Side))))
            .Where(s => s.Span != null)
            .Select(s => new SideSpot(s.Display, s.Side, s.Span!.Value.From, s.Span.Value.To))
            .ToList();
    }

    /// <summary>
    /// The stretch of the edge a lip can sit in: an outer stretch within the usable height, at least <see cref="MinLength"/>
    /// long, the one holding where it was put (<paramref name="place"/>, 0 the top to 1 the bottom) or else the longest.
    /// Null when the edge has none.
    /// </summary>
    public static (double From, double To)? Stretch(IReadOnlyList<SideDisplay> displays, SideDisplay display, NotchSide side, double place)
    {
        var frames = displays.Select(d => d.Frame).ToList();
        if (!frames.Contains(display.Frame))
            frames.Add(display.Frame);
        var usable = display.Usable;
        var stretches = KvmLayout.OuterStretches(frames, display.Frame, Kvm(side), 0)
            .Select(s => (From: Math.Max(s.From, usable.Top), To: Math.Min(s.To, usable.Bottom)))
            .Where(s => s.To - s.From >= MinLength)
            .ToList();
        if (stretches.Count == 0)
            return null;
        var at = usable.Top + Math.Clamp(place, 0, 1) * usable.Height;
        return stretches.Where(s => at >= s.From && at <= s.To).Select(s => ((double, double)?)s).FirstOrDefault()
            ?? stretches.MaxBy(s => s.To - s.From);
    }

    /// <summary>How long a lip is on a display: 30% of its usable height, within <see cref="MinLength"/> and <see cref="MaxLength"/>, never over half.</summary>
    public static double Length(SideDisplay display)
        => Math.Max(Math.Min(MinLength, display.Usable.Height / 2), Math.Min(Math.Min(MaxLength, display.Usable.Height / 2), display.Usable.Height * 0.3));

    /// <summary>
    /// Where the lip runs along its edge, from and to (y): centred on where it was put, kept inside its stretch. Null when
    /// the edge has no room for one.
    /// </summary>
    public static (double From, double To)? Span(IReadOnlyList<SideDisplay> displays, SideDisplay display, NotchSide side, double place)
    {
        if (Stretch(displays, display, side, place) is not { } stretch)
            return null;
        var length = Math.Min(Length(display), stretch.To - stretch.From);
        var centre = display.Usable.Top + Math.Clamp(place, 0, 1) * display.Usable.Height;
        var from = Math.Clamp(centre - length / 2, stretch.From, stretch.To - length);
        return (from, from + length);
    }

    /// <summary>The line of the edge: the display's left x, or its right.</summary>
    public static double Line(SideDisplay display, NotchSide side) => side == NotchSide.Left ? display.Frame.Left : display.Frame.Right;

    /// <summary>The window a lip is drawn in: as thick as the lip at its most swollen, along its span, against the edge.</summary>
    public static Rect Area(SideDisplay display, NotchSide side, (double From, double To) span)
    {
        var x = side == NotchSide.Left ? display.Frame.Left : display.Frame.Right - SwollenThickness;
        return new Rect(x, span.From, SwollenThickness, span.To - span.From);
    }

    /// <summary>The pill itself, as thick as the swelling makes it, flat against the edge.</summary>
    public static Rect Pill(SideDisplay display, NotchSide side, (double From, double To) span, double swell)
    {
        var thickness = Thickness(swell);
        var x = side == NotchSide.Left ? display.Frame.Left : display.Frame.Right - thickness;
        return new Rect(x, span.From, thickness, span.To - span.From);
    }

    /// <summary>The lip's thickness for a swelling from 0 (the pointer far) to 1 (at the edge beside it).</summary>
    public static double Thickness(double swell) => RestThickness + (SwollenThickness - RestThickness) * Math.Clamp(swell, 0, 1);

    /// <summary>
    /// How swollen the lip is, from 0 to 1, by the pointer's distance from it alone: 1 at the lip, easing off to 0 at
    /// <see cref="SwellReach"/>, in <see cref="SwellSteps"/> steps. Nothing depends on time, so nothing moves while the
    /// pointer doesn't, and nothing is drawn while it's elsewhere.
    /// </summary>
    public static double Swell(SideDisplay display, NotchSide side, (double From, double To) span, Point pointer)
    {
        if (!Inside(display.Frame, pointer))
            return 0;
        var distance = Distance(display, side, span, pointer);
        if (distance >= SwellReach)
            return 0;
        var t = 1 - distance / SwellReach;
        // Smoothstep: it starts gently and fills out as the pointer arrives.
        var eased = t * t * (3 - 2 * t);
        return Math.Round(eased * SwellSteps) / SwellSteps;
    }

    /// <summary>The pointer's distance from the lip's line, in points: across from the edge, and along it past either end.</summary>
    public static double Distance(SideDisplay display, NotchSide side, (double From, double To) span, Point pointer)
    {
        var across = Math.Abs(pointer.X - Line(display, side));
        var along = pointer.Y < span.From ? span.From - pointer.Y : pointer.Y > span.To ? pointer.Y - span.To : 0;
        return Math.Sqrt(across * across + along * along);
    }

    /// <summary>
    /// The pointer is at the edge beside the lip: within <see cref="EdgeBand"/> of the edge, on this display, and along the
    /// lip's span give or take <see cref="SpanSlack"/>. Where a rest counts.
    /// </summary>
    public static bool AtEdge(SideDisplay display, NotchSide side, (double From, double To) span, Point pointer)
    {
        if (!Inside(display.Frame, pointer))
            return false;
        var near = side == NotchSide.Left
            ? pointer.X <= display.Frame.Left + EdgeBand
            : pointer.X >= display.Frame.Right - EdgeBand;
        return near && pointer.Y >= span.From - SpanSlack && pointer.Y <= span.To + SpanSlack;
    }

    /// <summary>Which half of the lip the pointer is beside, for an edge with two shelves: the top half's up to the lip's middle.</summary>
    public static SideHalf Half((double From, double To) span, double y) => y < (span.From + span.To) / 2 ? SideHalf.Top : SideHalf.Bottom;

    /// <summary>The gap between a split lip's two pills, in points.</summary>
    public const double HalfGap = 6;

    /// <summary>
    /// One half of a lip split between two shelves: its own pill, the gap between them taken evenly from both, and the
    /// span its shelf slides out beside.
    /// </summary>
    public static (double From, double To) HalfOf((double From, double To) span, SideHalf half)
    {
        var middle = (span.From + span.To) / 2;
        return half == SideHalf.Top ? (span.From, middle - HalfGap / 2) : (middle + HalfGap / 2, span.To);
    }

    /// <summary>
    /// Where a shelf goes as it slides out of its lip: flat against the edge, as wide as it asks (never more than
    /// <see cref="MaxShelfShare"/> of the display), as tall as it asks within the usable height, centred on the lip and
    /// kept inside the usable area.
    /// </summary>
    public static Rect Shelf(SideDisplay display, NotchSide side, (double From, double To) span, Size wanted)
    {
        var usable = display.Usable;
        var width = Math.Min(wanted.Width, usable.Width * MaxShelfShare);
        var height = Math.Min(wanted.Height, usable.Height - ShelfMargin * 2);
        var centre = (span.From + span.To) / 2;
        var top = Math.Clamp(centre - height / 2, usable.Top + ShelfMargin, usable.Bottom - ShelfMargin - height);
        var x = side == NotchSide.Left ? usable.Left : usable.Right - width;
        return new Rect(x, top, width, height);
    }

    /// <summary>
    /// The pointer keeps an open shelf out: on it or within <see cref="KeepMargin"/> of it, or at the edge beside it (it
    /// came back the way it went in).
    /// </summary>
    public static bool KeepsOpen(SideDisplay display, NotchSide side, Rect shelf, Point pointer)
    {
        var kept = new Rect(shelf.X - KeepMargin, shelf.Y - KeepMargin, shelf.Width + KeepMargin * 2, shelf.Height + KeepMargin * 2);
        if (Inside(kept, pointer))
            return true;
        return AtEdge(display, side, (shelf.Top, shelf.Bottom), pointer);
    }

    /// <summary>Where along the usable height a lip's centre is, from 0 (the top) to 1 (the bottom): what's kept when it's put somewhere.</summary>
    public static double PlaceOf(SideDisplay display, double centreY)
        => display.Usable.Height <= 0 ? 0.5 : Math.Clamp((centreY - display.Usable.Top) / display.Usable.Height, 0, 1);

    /// <summary>The display the pointer is on, if any: its right and bottom edges counted out.</summary>
    public static SideDisplay? Under(IReadOnlyList<SideDisplay> displays, Point pointer) => displays.FirstOrDefault(d => Inside(d.Frame, pointer));

    static bool Inside(Rect r, Point p) => p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom;
}

/// <summary>
/// When a rest at the edge opens a side: the pointer held at the edge for the rest's length, without a mouse button
/// (pushing at the edge with one held is a window being dragged to Snap's half, or a selection). Once a side has opened,
/// or a button was pressed there, the edge waits for the pointer to leave before another rest counts, so a side folded
/// away with the pointer still at the edge doesn't open again by itself.
/// </summary>
public sealed class SideRest
{
    DateTimeOffset? since;
    bool armed = true;

    /// <summary>The pointer is at the edge now, and a rest has begun.</summary>
    public bool IsResting => this.since != null;

    /// <summary>
    /// Follows the pointer: true the moment the rest has lasted <paramref name="rest"/>, once (it then waits for the pointer
    /// to leave the edge).
    /// </summary>
    public bool Update(bool atEdge, bool buttonDown, DateTimeOffset now, TimeSpan rest)
    {
        if (!atEdge)
        {
            this.since = null;
            this.armed = true;
            return false;
        }
        if (buttonDown)
            this.armed = false;
        if (!this.armed)
        {
            this.since = null;
            return false;
        }
        this.since ??= now;
        if (now - this.since.Value < rest)
            return false;
        this.since = null;
        this.armed = false;
        return true;
    }

    /// <summary>A side opened or closed some other way (a shortcut, Esc): no rest counts until the pointer has left the edge.</summary>
    public void Disarm()
    {
        this.since = null;
        this.armed = false;
    }
}

namespace Notcho.Platform;

/// <summary>An edge of a computer's screens, where another computer can be put. Stored by name: never renamed.</summary>
public enum KvmEdge
{
    Left,
    Right,
    Top,
    Bottom
}

/// <summary>
/// A computer's displays as the Keyboard and Mouse feature sees them: their frames in that computer's own global
/// coordinates (points on a Mac, pixels on Windows, as <see cref="SnapDisplay.Frame"/> has them), and how many of those
/// make a point, so two computers' screens can be put side by side at about the size they look.
/// </summary>
public sealed record KvmScreens(IReadOnlyList<Rect> Displays, double UnitsPerPoint = 1)
{
    /// <summary>Every display together, in the computer's own units.</summary>
    public Rect Bounds => this.Displays.Count == 0
        ? Rect.Zero
        : this.Displays.Skip(1).Aggregate(this.Displays[0], (all, d) => all.Union(d));

    /// <summary>Every display together, in points.</summary>
    public Rect BoundsInPoints => Scale(this.Bounds, 1 / this.Safe);

    double Safe => this.UnitsPerPoint > 0 ? this.UnitsPerPoint : 1;

    /// <summary>A point in this computer's units, in points.</summary>
    public Point ToPoints(Point at) => new(at.X / this.Safe, at.Y / this.Safe);

    /// <summary>A point in points, in this computer's units.</summary>
    public Point FromPoints(Point at) => new(at.X * this.Safe, at.Y * this.Safe);

    static Rect Scale(Rect r, double by) => new(r.X * by, r.Y * by, r.Width * by, r.Height * by);
}

/// <summary>
/// Another computer put against an edge of this one's screens: on which edge, and where along it, as the other's start
/// along the edge less this one's, in points (0: their tops, or their lefts, line up). Kept by this computer only: it fits
/// this computer's displays.
/// </summary>
public sealed record KvmPlacement(string ComputerId, KvmEdge Edge, double Offset)
{
    /// <summary>The same placing, from the other computer's side: this one on the opposite edge, the offset the other way.</summary>
    public KvmPlacement Mirror(string thisComputerId) => new(thisComputerId, this.Edge.Opposite(), -this.Offset);
}

/// <summary>
/// A stretch of one of this computer's outer edges with another computer beyond it, in this computer's units: from
/// <see cref="From"/> to <see cref="To"/> along the line of the edge, both on it (the right edge of a display 1920 wide at
/// the origin is x 1920; its bottom edge y its height), <see cref="To"/> the last unit in it.
/// </summary>
public sealed record KvmBarrier(KvmEdge Edge, Point From, Point To);

/// <summary>The pointer crossing onto another computer: which one, where it comes in (in its own units), and by which of its edges.</summary>
public sealed record KvmCrossing(string ComputerId, Point Entry, KvmEdge EntryEdge);

/// <summary>
/// The arithmetic of the Keyboard and Mouse feature's edges, with no platform in it, so it can be tested: which edge the
/// pointer is pushing against, where another computer sits beside this one, where the pointer comes in on it, and where it
/// comes back.
/// </summary>
public static class KvmLayout
{
    /// <summary>How near the end of an edge counts as its corner, in points: reaching for a menu or a hot corner never crosses.</summary>
    public const double CornerPoints = 8;

    public static KvmEdge Opposite(this KvmEdge edge) => edge switch
    {
        KvmEdge.Left => KvmEdge.Right,
        KvmEdge.Right => KvmEdge.Left,
        KvmEdge.Top => KvmEdge.Bottom,
        _ => KvmEdge.Top
    };

    /// <summary>The edge runs up and down (left or right), so along it is Y; else along it is X.</summary>
    public static bool IsUpright(this KvmEdge edge) => edge is KvmEdge.Left or KvmEdge.Right;

    /// <summary>
    /// The outer edge the pointer is pushing against, if it is: at a display's edge, moving out across it, with no display
    /// of the same computer beyond it, and not in its corner. Null for anything else.
    /// </summary>
    /// <param name="cornerUnits">How near an edge's end is its corner, in the displays' own units.</param>
    public static KvmEdge? PushedEdge(IReadOnlyList<Rect> displays, Point at, double dx, double dy, double cornerUnits = CornerPoints)
    {
        var display = Containing(displays, at);
        if (display is not { } d)
            return null;
        KvmEdge? edge = null;
        if (dx < 0 && at.X <= d.Left + 0.5)
            edge = KvmEdge.Left;
        else if (dx > 0 && at.X >= d.Right - 1)
            edge = KvmEdge.Right;
        else if (dy < 0 && at.Y <= d.Top + 0.5)
            edge = KvmEdge.Top;
        else if (dy > 0 && at.Y >= d.Bottom - 1)
            edge = KvmEdge.Bottom;
        if (edge is not { } pushed)
            return null;

        // Another display just past it: the pointer goes on there, as it always has.
        var beyond = pushed switch
        {
            KvmEdge.Left => new Point(d.Left - 2, at.Y),
            KvmEdge.Right => new Point(d.Right + 1, at.Y),
            KvmEdge.Top => new Point(at.X, d.Top - 2),
            _ => new Point(at.X, d.Bottom + 1)
        };
        if (Containing(displays, beyond) != null)
            return null;

        var (start, end, along) = pushed.IsUpright() ? (d.Top, d.Bottom, at.Y) : (d.Left, d.Right, at.X);
        if (along - start < cornerUnits || end - along < cornerUnits)
            return null;
        return pushed;
    }

    /// <summary>Where another computer sits beside this one, in points, as it's placed.</summary>
    public static Rect Beside(KvmScreens home, KvmPlacement place, KvmScreens other)
    {
        var h = home.BoundsInPoints;
        var size = other.BoundsInPoints.Size;
        return place.Edge switch
        {
            KvmEdge.Right => new Rect(h.Right, h.Top + place.Offset, size.Width, size.Height),
            KvmEdge.Left => new Rect(h.Left - size.Width, h.Top + place.Offset, size.Width, size.Height),
            KvmEdge.Top => new Rect(h.Left + place.Offset, h.Top - size.Height, size.Width, size.Height),
            _ => new Rect(h.Left + place.Offset, h.Bottom, size.Width, size.Height)
        };
    }

    /// <summary>
    /// The pointer pushed out over <paramref name="edge"/> at <paramref name="at"/> (in this computer's units): the
    /// computer placed there along that stretch of the edge, if any, and where it comes in on it. A stretch with nothing
    /// beside it doesn't cross.
    /// </summary>
    public static KvmCrossing? Cross(KvmScreens home, IEnumerable<(KvmPlacement Place, KvmScreens Screens)> others, KvmEdge edge, Point at)
    {
        var p = home.ToPoints(at);
        var along = edge.IsUpright() ? p.Y : p.X;
        var found = others
            .Where(o => o.Place.Edge == edge && o.Screens.Displays.Count > 0)
            .Select(o => (o.Place, o.Screens, Beside: Beside(home, o.Place, o.Screens)))
            .Select(o => (o.Place, o.Screens, Start: edge.IsUpright() ? o.Beside.Top : o.Beside.Left, End: edge.IsUpright() ? o.Beside.Bottom : o.Beside.Right))
            .Where(o => along >= o.Start && along < o.End)
            .Select(o => ((KvmPlacement, KvmScreens, double)?)(o.Place, o.Screens, o.Start))
            .FirstOrDefault();
        if (found is not var (place, screens, start))
            return null;

        var bounds = screens.Bounds;
        var into = (along - start) * screens.UnitsPerPoint;
        var entry = edge switch
        {
            KvmEdge.Right => new Point(bounds.Left, bounds.Top + into),
            KvmEdge.Left => new Point(bounds.Right - 1, bounds.Top + into),
            KvmEdge.Bottom => new Point(bounds.Left + into, bounds.Top),
            _ => new Point(bounds.Left + into, bounds.Bottom - 1)
        };
        return new KvmCrossing(place.ComputerId, Nearest(screens.Displays, entry), edge.Opposite());
    }

    /// <summary>
    /// The pointer left another computer over the edge that faces this one, at <paramref name="along"/> (its own units,
    /// along that edge): where it comes back on this one, in this one's units, just inside its displays.
    /// </summary>
    public static Point Back(KvmScreens home, KvmPlacement place, KvmScreens other, double along)
    {
        var beside = Beside(home, place, other);
        var bounds = other.Bounds;
        var h = home.BoundsInPoints;
        var into = (along - (place.Edge.IsUpright() ? bounds.Top : bounds.Left)) / (other.UnitsPerPoint > 0 ? other.UnitsPerPoint : 1);
        var p = place.Edge switch
        {
            KvmEdge.Right => new Point(h.Right, beside.Top + into),
            KvmEdge.Left => new Point(h.Left, beside.Top + into),
            KvmEdge.Bottom => new Point(beside.Left + into, h.Bottom),
            _ => new Point(beside.Left + into, h.Top)
        };
        return Nearest(home.Displays, home.FromPoints(p));
    }

    /// <summary>
    /// Where the pointer can cross: each stretch of a display's edge that has no display of this computer beyond it, has a
    /// computer placed beyond it, and isn't in the edge's corners, as <see cref="PushedEdge"/> and <see cref="Cross"/> would
    /// find it pushed. For a head whose system stops the pointer only where it's told to (<see cref="IInputCapture.WatchEdges"/>).
    /// </summary>
    /// <param name="cornerUnits">How near an edge's end is its corner, in the displays' own units.</param>
    public static IReadOnlyList<KvmBarrier> Barriers(KvmScreens home, IEnumerable<(KvmPlacement Place, KvmScreens Screens)> others, double cornerUnits = CornerPoints)
    {
        var placed = others
            .Where(o => o.Screens.Displays.Count > 0)
            .Select(o => (o.Place.Edge, Beside: Beside(home, o.Place, o.Screens)))
            .Select(o => (o.Edge, Start: home.FromPoints(new Point(o.Beside.Left, o.Beside.Top)), End: home.FromPoints(new Point(o.Beside.Right, o.Beside.Bottom))))
            .Select(o => (o.Edge, Start: o.Edge.IsUpright() ? o.Start.Y : o.Start.X, End: o.Edge.IsUpright() ? o.End.Y : o.End.X))
            .ToList();
        var barriers = new List<KvmBarrier>();
        foreach (var d in home.Displays)
        {
            foreach (var edge in new[] { KvmEdge.Left, KvmEdge.Right, KvmEdge.Top, KvmEdge.Bottom })
            {
                var free = OuterStretches(home.Displays, d, edge, cornerUnits);
                var line = edge switch
                {
                    KvmEdge.Left => d.Left,
                    KvmEdge.Right => d.Right,
                    KvmEdge.Top => d.Top,
                    _ => d.Bottom
                };
                var stretches = placed
                    .Where(p => p.Edge == edge)
                    .SelectMany(p => free.Select(f => (From: Math.Max(f.From, p.Start), To: Math.Min(f.To, p.End))))
                    .Where(s => s.To - s.From >= 1);
                barriers.AddRange(stretches.Select(s => edge.IsUpright()
                    ? new KvmBarrier(edge, new Point(line, Math.Ceiling(s.From)), new Point(line, Math.Ceiling(s.To) - 1))
                    : new KvmBarrier(edge, new Point(Math.Ceiling(s.From), line), new Point(Math.Ceiling(s.To) - 1, line))));
            }
        }
        return barriers;
    }

    /// <summary>
    /// The stretches of a display's edge with no other display just beyond it, less its corners: where the pointer stops
    /// against the edge rather than going on to another display. Keyboard and Mouse crosses only there, and a side notch
    /// sits only there (<see cref="SideEdge"/>), by the same rule.
    /// </summary>
    /// <returns>From and to along the edge's line: y for the left and right edges, x for the top and bottom.</returns>
    public static IReadOnlyList<(double From, double To)> OuterStretches(IReadOnlyList<Rect> displays, Rect display, KvmEdge edge, double cornerUnits = CornerPoints)
    {
        var (start, end) = edge.IsUpright() ? (display.Top, display.Bottom) : (display.Left, display.Right);
        return Subtract([(start + cornerUnits, end - cornerUnits)], Covered(displays, display, edge));
    }

    /// <summary>The stretches of a display's edge that another of the displays lies just beyond.</summary>
    static IEnumerable<(double From, double To)> Covered(IReadOnlyList<Rect> displays, Rect d, KvmEdge edge)
        => displays
            .Where(o => o != d)
            .Where(o => edge switch
            {
                KvmEdge.Left => Math.Abs(o.Right - d.Left) < 1,
                KvmEdge.Right => Math.Abs(o.Left - d.Right) < 1,
                KvmEdge.Top => Math.Abs(o.Bottom - d.Top) < 1,
                _ => Math.Abs(o.Top - d.Bottom) < 1
            })
            .Select(o => edge.IsUpright() ? (o.Top, o.Bottom) : (o.Left, o.Right));

    static List<(double From, double To)> Subtract(List<(double From, double To)> from, IEnumerable<(double From, double To)> cuts)
    {
        foreach (var cut in cuts)
        {
            from = from
                .SelectMany(f => new[] { (f.From, Math.Min(f.To, cut.From)), (Math.Max(f.From, cut.To), f.To) })
                .Where(f => f.Item2 > f.Item1)
                .ToList();
        }
        return from;
    }

    /// <summary>The point, if it's on a display; else the nearest point that is, just inside its edge.</summary>
    public static Point Nearest(IReadOnlyList<Rect> displays, Point at)
    {
        if (displays.Count == 0 || Containing(displays, at) != null)
            return at;
        return displays
            .Select(d => new Point(Math.Clamp(at.X, d.Left, d.Right - 1), Math.Clamp(at.Y, d.Top, d.Bottom - 1)))
            .MinBy(p => (p.X - at.X) * (p.X - at.X) + (p.Y - at.Y) * (p.Y - at.Y));
    }

    /// <summary>The display a point is on, its right and bottom edges counted out.</summary>
    static Rect? Containing(IReadOnlyList<Rect> displays, Point at)
        => displays.Where(d => at.X >= d.Left && at.X < d.Right && at.Y >= d.Top && at.Y < d.Bottom).Select(d => (Rect?)d).FirstOrDefault();
}

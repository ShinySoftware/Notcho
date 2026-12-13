namespace Notcho.Platform;

/// <summary>
/// Where a window can be snapped. Stored by name (each one's shortcut, deck keys): never renamed.
/// </summary>
public enum SnapLayout
{
    LeftHalf,
    RightHalf,
    TopHalf,
    BottomHalf,
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight,
    LeftThird,
    CentreThird,
    RightThird,
    LeftTwoThirds,
    RightTwoThirds,
    /// <summary>The display's whole usable area.</summary>
    Maximise,
    /// <summary>Most of the usable area, centred, with the desktop showing round it.</summary>
    AlmostMaximise,
    /// <summary>The window's own size, in the middle of the display.</summary>
    Centre,
    /// <summary>Back to the size and place it had before it was first snapped.</summary>
    Restore,
    /// <summary>To the next display, keeping its layout there, or its place scaled to the new display.</summary>
    NextDisplay,
    /// <summary>To the previous display, the same way.</summary>
    PreviousDisplay
}

/// <summary>
/// The arithmetic both heads snap windows with, in whatever units the display is in (points on a Mac, pixels on Windows):
/// a layout's frame in a display's usable area with gaps between windows and round the edges, which edge or corner a drag
/// is near, which display a window or the pointer is on, moving a window from one display to another, turning AppKit's
/// bottom-left frames into the top-left ones Accessibility uses, and Windows' invisible resize borders.
/// </summary>
public static class SnapGeometry
{
    /// <summary>The most room Settings offers between windows, in points.</summary>
    public const double MaxGap = 24;

    /// <summary>The room between windows to start with, in points: enough to see they're apart, not enough to waste much.</summary>
    public const double DefaultGap = 6;

    /// <summary>The pointer this close to a display's edge, while dragging, snaps to that edge's half.</summary>
    public const double EdgeZone = 6;

    /// <summary>The pointer at an edge and this close to a corner snaps to that corner's quarter instead.</summary>
    public const double CornerZone = 80;

    /// <summary>How much of the usable area Almost maximise leaves round the window, on each side.</summary>
    const double AlmostMargin = 0.05;

    /// <summary>Every layout, in the order the tab and Settings show them.</summary>
    public static readonly IReadOnlyList<SnapLayout> All = Enum.GetValues<SnapLayout>();

    /// <summary>
    /// The part of the usable area a layout covers, as fractions of its width and height (left, top, right, bottom); null
    /// for a layout that isn't a part of the display (Centre, Restore, the displays).
    /// </summary>
    public static (double Left, double Top, double Right, double Bottom)? Cell(SnapLayout layout) => layout switch
    {
        SnapLayout.LeftHalf => (0, 0, 0.5, 1),
        SnapLayout.RightHalf => (0.5, 0, 1, 1),
        SnapLayout.TopHalf => (0, 0, 1, 0.5),
        SnapLayout.BottomHalf => (0, 0.5, 1, 1),
        SnapLayout.TopLeft => (0, 0, 0.5, 0.5),
        SnapLayout.TopRight => (0.5, 0, 1, 0.5),
        SnapLayout.BottomLeft => (0, 0.5, 0.5, 1),
        SnapLayout.BottomRight => (0.5, 0.5, 1, 1),
        SnapLayout.LeftThird => (0, 0, 1 / 3d, 1),
        SnapLayout.CentreThird => (1 / 3d, 0, 2 / 3d, 1),
        SnapLayout.RightThird => (2 / 3d, 0, 1, 1),
        SnapLayout.LeftTwoThirds => (0, 0, 2 / 3d, 1),
        SnapLayout.RightTwoThirds => (1 / 3d, 0, 1, 1),
        SnapLayout.Maximise => (0, 0, 1, 1),
        SnapLayout.AlmostMaximise => (AlmostMargin, AlmostMargin, 1 - AlmostMargin, 1 - AlmostMargin),
        _ => null
    };

    /// <summary>A layout that puts a window somewhere on the display it's on, rather than back or on another display.</summary>
    public static bool IsPlace(SnapLayout layout) => Cell(layout) != null || layout == SnapLayout.Centre;

    /// <summary>
    /// Where a layout puts a window in a usable area, in whole units, or null for one that isn't a place (Restore, the
    /// displays). An edge at the area's edge is <paramref name="gap"/> in from it, an edge between two windows half a gap
    /// back from the line, so two windows side by side are a whole gap apart, as they are from the edges. Centre keeps
    /// <paramref name="size"/>, made smaller only to fit.
    /// </summary>
    public static Rect? Frame(SnapLayout layout, Rect usable, double gap, Size size)
    {
        gap = Math.Clamp(gap, 0, Math.Min(usable.Width, usable.Height) / 4);
        if (layout == SnapLayout.Centre)
        {
            var width = Math.Min(size.Width, usable.Width - 2 * gap);
            var height = Math.Min(size.Height, usable.Height - 2 * gap);
            var x = Math.Round(usable.X + (usable.Width - width) / 2);
            var y = Math.Round(usable.Y + (usable.Height - height) / 2);
            return new Rect(x, y, Math.Round(width), Math.Round(height));
        }
        if (Cell(layout) is not { } cell)
            return null;

        double Edge(double fraction, double start, double length, bool leading)
        {
            var line = start + fraction * length;
            var inset = fraction is 0 or 1 ? gap : gap / 2;
            return Math.Round(leading ? line + inset : line - inset);
        }
        var left = Edge(cell.Left, usable.X, usable.Width, leading: true);
        var top = Edge(cell.Top, usable.Y, usable.Height, leading: true);
        var right = Edge(cell.Right, usable.X, usable.Width, leading: false);
        var bottom = Edge(cell.Bottom, usable.Y, usable.Height, leading: false);
        return new Rect(left, top, Math.Max(1, right - left), Math.Max(1, bottom - top));
    }

    /// <summary>
    /// The layout a window is in now on a display, give or take <paramref name="tolerance"/> on each edge, so moving it to
    /// another display can keep it; null when it's in none. A window that kept a size of its own matches nothing.
    /// </summary>
    public static SnapLayout? Matching(Rect window, Rect usable, double gap, double tolerance = 2)
    {
        foreach (var layout in All.Where(l => Cell(l) != null))
        {
            if (Frame(layout, usable, gap, window.Size) is { } frame && Near(window, frame, tolerance))
                return layout;
        }
        return null;
    }

    /// <summary>
    /// A window on one display moved to another: in the same layout there when it's in one here (each display's own gap),
    /// otherwise in the same place and size relative to the usable area, kept inside the new one.
    /// </summary>
    public static Rect ToDisplay(Rect window, Rect from, double fromGap, Rect to, double toGap)
    {
        if (Matching(window, from, fromGap) is { } layout && Frame(layout, to, toGap, window.Size) is { } same)
            return same;
        var sx = from.Width > 0 ? to.Width / from.Width : 1;
        var sy = from.Height > 0 ? to.Height / from.Height : 1;
        var scaled = new Rect(
            to.X + (window.X - from.X) * sx,
            to.Y + (window.Y - from.Y) * sy,
            window.Width * sx,
            window.Height * sy);
        return Fit(scaled, to);
    }

    /// <summary>A frame made no bigger than an area and moved inside it, in whole units.</summary>
    public static Rect Fit(Rect frame, Rect area)
    {
        var width = Math.Min(frame.Width, area.Width);
        var height = Math.Min(frame.Height, area.Height);
        var x = Math.Clamp(frame.X, area.X, area.Right - width);
        var y = Math.Clamp(frame.Y, area.Y, area.Bottom - height);
        return new Rect(Math.Round(x), Math.Round(y), Math.Round(width), Math.Round(height));
    }

    /// <summary>
    /// Where letting go of a dragged window snaps it, by where the pointer is on its display: at an edge and near a
    /// corner, that corner's quarter; at the top edge, the whole display; at another edge, that edge's half; elsewhere,
    /// nowhere (null), and the window stays where it's dropped.
    /// </summary>
    public static SnapLayout? DropZone(Point pointer, Rect display, double edge = EdgeZone, double corner = CornerZone)
    {
        var fromLeft = pointer.X - display.Left;
        var fromRight = display.Right - pointer.X;
        var fromTop = pointer.Y - display.Top;
        var fromBottom = display.Bottom - pointer.Y;
        var atLeft = fromLeft <= edge;
        var atRight = fromRight <= edge;
        var atTop = fromTop <= edge;
        var atBottom = fromBottom <= edge;
        if (!(atLeft || atRight || atTop || atBottom))
            return null;

        bool? left = fromLeft <= corner ? true : fromRight <= corner ? false : null;
        bool? top = fromTop <= corner ? true : fromBottom <= corner ? false : null;
        if (left is { } l && top is { } t)
        {
            return (l, t) switch
            {
                (true, true) => SnapLayout.TopLeft,
                (false, true) => SnapLayout.TopRight,
                (true, false) => SnapLayout.BottomLeft,
                _ => SnapLayout.BottomRight
            };
        }
        if (atTop)
            return SnapLayout.Maximise;
        if (atLeft)
            return SnapLayout.LeftHalf;
        if (atRight)
            return SnapLayout.RightHalf;
        return SnapLayout.BottomHalf;
    }

    /// <summary>The display a point is on, or the nearest one when it's on none; -1 when there are none.</summary>
    public static int DisplayAt(Point point, IReadOnlyList<Rect> displays)
    {
        if (displays.Count == 0)
            return -1;
        var inside = displays.Select((d, i) => (Display: d, Index: i)).Where(x => x.Display.Contains(point)).Select(x => x.Index).DefaultIfEmpty(-1).First();
        if (inside >= 0)
            return inside;
        return displays.Select((d, i) => (Distance: DistanceTo(point, d), Index: i)).MinBy(x => x.Distance).Index;
    }

    /// <summary>The display most of a window is on; for one on none at all, the display nearest its middle. -1 when there are none.</summary>
    public static int DisplayOf(Rect window, IReadOnlyList<Rect> displays)
    {
        if (displays.Count == 0)
            return -1;
        var best = displays.Select((d, i) => (Area: Overlap(window, d), Index: i)).MaxBy(x => x.Area);
        return best.Area > 0 ? best.Index : DisplayAt(window.Center, displays);
    }

    /// <summary>The display <paramref name="by"/> along from one, going round past the last back to the first.</summary>
    public static int Step(int index, int count, int by) => count <= 0 ? -1 : ((index + by) % count + count) % count;

    /// <summary>
    /// A frame flipped between AppKit's coordinates (from the primary display's bottom-left corner, y up) and
    /// Accessibility's (from its top-left corner, y down). Its own inverse; every display is flipped against the primary's height.
    /// </summary>
    public static Rect Flip(Rect frame, double primaryHeight) => new(frame.X, primaryHeight - frame.Bottom, frame.Width, frame.Height);

    /// <summary>
    /// The invisible resize borders round a Windows window: how far its window rectangle reaches past what's drawn (DWM's
    /// extended frame), on each side, never less than nothing.
    /// </summary>
    public static Thickness Borders(Rect window, Rect visible) => new(
        Math.Max(0, visible.Left - window.Left),
        Math.Max(0, visible.Top - window.Top),
        Math.Max(0, window.Right - visible.Right),
        Math.Max(0, window.Bottom - visible.Bottom));

    /// <summary>The window rectangle to ask Windows for, so that what's drawn of the window fills <paramref name="visible"/>.</summary>
    public static Rect Outer(Rect visible, Thickness borders) => new(
        visible.X - borders.Left,
        visible.Y - borders.Top,
        visible.Width + borders.Left + borders.Right,
        visible.Height + borders.Top + borders.Bottom);

    /// <summary>Two frames the same, give or take <paramref name="tolerance"/> on each edge.</summary>
    public static bool Near(Rect a, Rect b, double tolerance)
        => Math.Abs(a.Left - b.Left) <= tolerance && Math.Abs(a.Top - b.Top) <= tolerance
            && Math.Abs(a.Right - b.Right) <= tolerance && Math.Abs(a.Bottom - b.Bottom) <= tolerance;

    static double Overlap(Rect a, Rect b)
    {
        var width = Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left);
        var height = Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top);
        return width > 0 && height > 0 ? width * height : 0;
    }

    static double DistanceTo(Point p, Rect r)
    {
        var dx = Math.Max(0, Math.Max(r.Left - p.X, p.X - r.Right));
        var dy = Math.Max(0, Math.Max(r.Top - p.Y, p.Y - r.Bottom));
        return Math.Sqrt(dx * dx + dy * dy);
    }
}

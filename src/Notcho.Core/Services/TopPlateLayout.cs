namespace Notcho.Services;

/// <summary>How the plate at the top of the screen is drawn, at any width.</summary>
public enum TopPlateStyle
{
    /// <summary>One black shape with the notch, which popouts grow out of.</summary>
    Solid,
    /// <summary>The black notch, with a see-through pill round each group of widgets and popouts floating below them.</summary>
    Islands
}

/// <summary>A widget to be placed beside the notch, with how wide it is at each size.</summary>
/// <param name="Id">The widget's id.</param>
/// <param name="Wanted">The size picked for it: it's never drawn bigger.</param>
/// <param name="Small">Its width when small, which every widget has.</param>
/// <param name="Medium">Its width at medium, or null when it has none of its own and the small one is drawn.</param>
/// <param name="Large">Its width when large, or null when it has none of its own and the next smaller is drawn.</param>
/// <param name="Always">It has to be seen (a recording under way): it can shrink to small, but is never left out.</param>
public sealed record TopPlateWidget(string Id, WidgetSize Wanted, double Small, double? Medium = null, double? Large = null, bool Always = false);

/// <summary>A widget as it fits: its size, or null when there's no room and it waits in All Notchos.</summary>
public sealed record FittedWidget(string Id, WidgetSize? Size, double Width);

/// <summary>A widget where it's drawn, in the display's points.</summary>
/// <param name="Pinned">It's where what it stands in for is, rather than beside the notch, and has an island of its own.</param>
public sealed record PlacedWidget(string Id, WidgetSize Size, Rect Frame, bool Right, bool Pinned = false);

/// <summary>
/// How a popout joins the notch it drops down from, side by side: how far it reaches past the notch's end (the notch then
/// curves out onto it), or, negative, how far the notch reaches past it (it then curves out onto the notch). So the two are
/// one shape, as the open panel and its neck are.
/// </summary>
public readonly record struct PopoutJoin(double Left, double Right)
{
    /// <summary>The widest the curves get.</summary>
    public const double Curve = 12;

    /// <summary>A side's curve: smaller where the two ends nearly line up, and nothing where they do.</summary>
    public static double CurveOf(double over) => Math.Min(Curve, Math.Abs(over) / 2);

    /// <summary>The notch's bottom corner on a side: square under a popout that reaches past it, else its own.</summary>
    public static double NotchCorner(double over) => over >= 0 ? 0 : CurveOf(over);

    /// <summary>The popout's top corner on a side: rounded where it reaches past the notch, else square against it.</summary>
    public static double PopoutCorner(double over) => over > 0 ? CurveOf(over) : 0;
}

/// <summary>
/// The sums for the plate at the top of the screen, the one that holds the notch: how wide it is, which widgets fit
/// either side of the notch and at what size, and where a popout hangs. Apart from the platform so it's tested.
/// </summary>
/// <remarks>Points from the top left of the primary display, y down, as <see cref="PlateLayout"/>.</remarks>
public static class TopPlateLayout
{
    /// <summary>Between two widgets, and between the notch and the first.</summary>
    public const double Spacing = 4;
    /// <summary>How far in from the plate's own ends its widgets stay.</summary>
    public const double EndInset = 8;
    /// <summary>The closest a popout comes to the side of the display.</summary>
    public const double PopoutMargin = 8;
    /// <summary>Between an island and the popout floating below it.</summary>
    public const double IslandGap = 8;
    /// <summary>How much shallower a solid plate is than the notch, so the notch always stands out from it.</summary>
    public const double Dip = 4;
    /// <summary>Between an island's end and the widgets in it.</summary>
    public const double IslandPadding = 6;
    /// <summary>Between the notch and the island beside it.</summary>
    public const double IslandSide = 8;
    /// <summary>
    /// Left clear at the top right corner of a Mac's display, where macOS draws its recording indicator over everything:
    /// a 28 point window, 3 in from the edge, measured on macOS 27.3.
    /// </summary>
    public const double IndicatorRoom = 34;

    /// <summary>
    /// The notch on a display: the camera's place where there is one, else wherever the person has it along the top, kept on
    /// the display. Everything else here is worked out from it, so it's never moved, covered or written over.
    /// </summary>
    /// <param name="centre">How far along the display its middle is, 0 to 1: a camera's, or the notch's saved position.</param>
    public static Rect Notch(Rect display, double width, double depth, double centre = 0.5)
    {
        var wide = Math.Min(width, display.Width);
        var x = Math.Clamp(display.X + display.Width * centre - wide / 2, display.X, display.Right - wide);
        return new Rect(Math.Round(x), display.Y, wide, depth);
    }

    /// <summary>
    /// The plate's frame: against the display's top edge, from just the notch (<paramref name="share"/> 0) to the whole width
    /// (1). Each side grows from the notch towards its own end of the display, so the notch stays put at every width, in the
    /// middle or not.
    /// </summary>
    public static Rect Frame(Rect display, Rect notch, double share)
    {
        var grown = Math.Clamp(share, 0, 1);
        var left = Math.Round(notch.X - (notch.X - display.X) * grown);
        var right = Math.Round(notch.Right + (display.Right - notch.Right) * grown);
        return new Rect(left, notch.Y, right - left, notch.Height);
    }

    /// <summary>
    /// The plate draws the closed notch itself, rather than leaving it to a window of its own in front: solid and the whole
    /// width, so the top of the display is one surface with the notch in it. Narrower, or in islands, the notch stands alone.
    /// </summary>
    public static bool HoldsNotch(TopPlateStyle style, Rect plate, double displayWidth)
        => style == TopPlateStyle.Solid && plate.X <= 0 && plate.Right >= displayWidth;

    /// <summary>
    /// Where the middle of the notch is along a display, in points, the way its own window is placed: over the camera when
    /// it hugs one, else at its position (0 to 1), kept on the display at its width.
    /// </summary>
    public static double NotchMiddle(double displayWidth, double position, double width, bool hugsCamera)
    {
        var wanted = displayWidth * (hugsCamera ? 0.5 : Math.Clamp(position, 0, 1)) - width / 2;
        return Math.Round(Math.Clamp(wanted, 0, Math.Max(0, displayWidth - width))) + width / 2;
    }

    /// <summary>The <c>share</c> that puts an end of the plate here, for that end being dragged. The other way round from <see cref="Frame"/>.</summary>
    public static double ShareOf(Rect display, Rect notch, double end, bool right)
    {
        var (asked, spare) = right ? (end - notch.Right, display.Right - notch.Right) : (notch.X - end, notch.X - display.X);
        return spare <= 0 ? 0 : Math.Clamp(asked / spare, 0, 1);
    }

    /// <summary>Less than this and no widget fits: it's just the notch.</summary>
    public const double LeastShare = 0.05;
    /// <summary>How near an end of the plate the pointer takes hold of it.</summary>
    public const double EndGrip = 8;

    /// <summary>Where a dragged end settles: just the notch when there's next to nothing, the whole width when it's nearly there.</summary>
    public static double Settle(double share) => share < LeastShare ? 0 : share > 0.97 ? 1 : Math.Round(share, 3);

    /// <summary>
    /// The end of what's drawn the pointer is on, true for the right one; null on neither. A side with nothing on it
    /// (an island's) gives null for its end.
    /// </summary>
    public static bool? GripAt(Point pointer, double depth, double? leftEnd, double? rightEnd)
    {
        if (pointer.Y < 0 || pointer.Y > depth)
            return null;
        if (leftEnd is { } left && pointer.X >= left && pointer.X <= left + EndGrip)
            return false;
        return rightEnd is { } right && pointer.X <= right && pointer.X >= right - EndGrip ? true : null;
    }

    /// <summary>
    /// The room for widgets on one side of the notch, which is never part of it. With an indicator drawn in the display's
    /// corner, the right side gives up only what of that corner the plate reaches into.
    /// </summary>
    public static double SideRoom(Rect display, Rect plate, Rect notch, bool right, bool hasIndicator)
    {
        var side = (right ? plate.Right - notch.Right : notch.X - plate.X) - EndInset;
        var clearFrom = display.Right - IndicatorRoom;
        var corner = right && hasIndicator ? Math.Max(0, plate.Right - EndInset - clearFrom) : 0;
        return Math.Max(0, side - corner);
    }

    /// <summary>
    /// Fits a side's widgets into its room, given from the notch outwards. When there isn't enough, the outermost shrinks a
    /// size at a time down to small, then the next one in; with every one small, the outermost is left out, and so on.
    /// What has to be seen is never left out, even past the room. The order is kept.
    /// </summary>
    public static IReadOnlyList<FittedWidget> Fit(IReadOnlyList<TopPlateWidget> widgets, double room)
    {
        var sizes = widgets.Select(w => (WidgetSize?)Drawn(w, w.Wanted)).ToArray();

        for (var i = widgets.Count - 1; i >= 0; i--)
        {
            while (sizes[i] > WidgetSize.Small && Total(widgets, sizes) > room)
                sizes[i] = Drawn(widgets[i], sizes[i]!.Value - 1);
        }
        for (var i = widgets.Count - 1; i >= 0; i--)
        {
            if (!widgets[i].Always && Total(widgets, sizes) > room)
                sizes[i] = null;
        }
        return widgets.Select((w, i) => new FittedWidget(w.Id, sizes[i], sizes[i] is { } size ? WidthOf(w, size) : 0)).ToList();
    }

    /// <summary>What a side loses before its first widget and after its last, in each style, beyond <see cref="EndInset"/>.</summary>
    public static double Ends(TopPlateStyle style) => style == TopPlateStyle.Islands ? IslandSide + IslandPadding * 2 : 0;

    /// <summary>
    /// Where a side's widgets go, given from the notch outwards: side by side away from it, as deep as the notch. Those left
    /// out aren't placed.
    /// </summary>
    public static IReadOnlyList<PlacedWidget> Arrange(Rect notch, IReadOnlyList<FittedWidget> side, bool right, TopPlateStyle style)
    {
        var at = style == TopPlateStyle.Islands ? IslandSide + IslandPadding : Spacing;
        var placed = new List<PlacedWidget>();
        foreach (var widget in side.Where(w => w.Size != null))
        {
            var x = right ? notch.Right + at : notch.X - at - widget.Width;
            placed.Add(new PlacedWidget(widget.Id, widget.Size!.Value, new Rect(x, notch.Y, widget.Width, notch.Height), right));
            at += widget.Width + Spacing;
        }
        return placed;
    }

    /// <summary>
    /// A widget drawn exactly over what it stands in for, at <paramref name="x"/>: null when the plate doesn't cover all of that, or
    /// it runs into the notch.
    /// </summary>
    public static PlacedWidget? Pin(Rect plate, Rect notch, string id, double x, double width)
    {
        var frame = new Rect(x, notch.Y, width, notch.Height);
        var right = x >= notch.Center.X;
        var clear = right ? x >= notch.Right + Spacing : frame.Right <= notch.X - Spacing;
        return width > 0 && clear && x >= plate.X && frame.Right <= plate.Right ? new PlacedWidget(id, WidgetSize.Large, frame, right, Pinned: true) : null;
    }

    /// <summary>What's left of a side's room between the notch and what's pinned on that side.</summary>
    public static double RoomBeside(double room, Rect notch, IReadOnlyList<PlacedWidget> pinned, bool right) => pinned
        .Where(p => p.Right == right)
        .Select(p => (right ? p.Frame.X - notch.Right : notch.X - p.Frame.Right) - Spacing)
        .Append(room)
        .Select(r => Math.Max(0, r))
        .Min();

    /// <summary>The islands: one round each side's widgets, and one round each that's pinned.</summary>
    public static IReadOnlyList<(Rect Frame, bool Right)> Islands(IReadOnlyList<PlacedWidget> widgets) => widgets
        .GroupBy(w => (w.Right, Pin: w.Pinned ? w.Id : null))
        .Select(g => (Island(g.ToList())!.Value, g.Key.Right))
        .ToList();

    /// <summary>The island round a side's widgets, a little in from the top and bottom; null with none.</summary>
    public static Rect? Island(IReadOnlyList<PlacedWidget> side)
    {
        if (side.Count == 0)
            return null;
        var left = side.Min(w => w.Frame.X) - IslandPadding;
        var right = side.Max(w => w.Frame.Right) + IslandPadding;
        var first = side[0].Frame;
        return new Rect(left, first.Y + Dip, right - left, first.Height - Dip * 2);
    }

    /// <summary>The size drawn for one asked for: the next smaller that the widget has.</summary>
    static WidgetSize Drawn(TopPlateWidget widget, WidgetSize asked) => asked switch
    {
        WidgetSize.Large when widget.Large != null => WidgetSize.Large,
        WidgetSize.Large or WidgetSize.Medium when widget.Medium != null => WidgetSize.Medium,
        _ => WidgetSize.Small
    };

    static double WidthOf(TopPlateWidget widget, WidgetSize size) => size switch
    {
        WidgetSize.Large => widget.Large ?? widget.Medium ?? widget.Small,
        WidgetSize.Medium => widget.Medium ?? widget.Small,
        _ => widget.Small
    };

    static double Total(IReadOnlyList<TopPlateWidget> widgets, WidgetSize?[] sizes)
        => widgets.Select((w, i) => sizes[i] is { } size ? WidthOf(w, size) + Spacing : 0).Sum();

    /// <summary>How a popout joins the black it drops down from, whose ends are <paramref name="blackLeft"/> and <paramref name="blackRight"/>.</summary>
    public static PopoutJoin Join(double blackLeft, double blackRight, double popoutLeft, double width)
        => new(blackLeft - popoutLeft, popoutLeft + width - blackRight);

    /// <summary>
    /// Where a popout's top left goes: centred under the widget that opened it, kept on the display and on its own side of the
    /// notch, so the notch is there to open whatever else is. Only one too wide for its side goes under the notch, to stay
    /// on the display. It touches a solid plate, to grow out of it, and floats a little below an island.
    /// </summary>
    public static Point Popout(Rect display, Rect notch, Rect plate, double widgetCentre, double width, TopPlateStyle style)
    {
        var centred = widgetCentre - width / 2;
        var beside = widgetCentre >= notch.Center.X ? Math.Max(centred, notch.Right) : Math.Min(centred, notch.X - width);
        var left = display.X + PopoutMargin;
        var furthest = Math.Max(left, display.Right - PopoutMargin - width);
        return new Point(Math.Round(Math.Clamp(beside, left, furthest)), plate.Bottom + (style == TopPlateStyle.Islands ? IslandGap : 0));
    }
}

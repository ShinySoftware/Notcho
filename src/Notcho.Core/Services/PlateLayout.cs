namespace Notcho.Services;

/// <summary>Where the plate sits (Settings ▸ Plate ▸ Position).</summary>
public enum PlatePosition
{
    /// <summary>Always there, docked on its edge (just above the Dock or taskbar, at the bottom).</summary>
    AboveDock,
    /// <summary>Hidden until the pointer rests on its edge, then slides out.</summary>
    Reveal,
    /// <summary>Always there, wherever it was dragged.</summary>
    Floating
}

/// <summary>
/// The edge of the desktop the plate sits along (Settings ▸ Plate ▸ Edge). Along the bottom or the top its tiles run
/// across; on the left or the right they stack down. The bottom unless changed, where the plate has always been.
/// </summary>
public enum PlateEdge
{
    Bottom,
    Top,
    Left,
    Right
}

/// <summary>How the plate and app windows share the screen (Settings ▸ Plate ▸ Windows).</summary>
public enum PlateWindowMode
{
    /// <summary>The plate's band is reserved, as the taskbar's is: windows stop short of it, and it's above them.</summary>
    KeepClear,
    /// <summary>Nothing reserved; the plate floats over app windows.</summary>
    OnTop,
    /// <summary>Nothing reserved; the plate sits just above the desktop, and app windows cover it.</summary>
    Behind
}

/// <summary>How tall the plate is; its tiles and gaps scale with it.</summary>
public enum PlateSize
{
    Small,
    Medium,
    Large
}

/// <summary>
/// A display as the plate sees it, in points from the top left of the primary display (y down).
/// </summary>
/// <param name="Id">The display's id, as the notch knows it (<c>NotchDisplay.Id</c>).</param>
/// <param name="Frame">The whole display.</param>
/// <param name="Usable">
/// What's left clear of the menu bar and the system's Dock or taskbar (while it's shown), but not of the plate's
/// own reserved band.
/// </param>
/// <param name="DockHides">The system's dock or taskbar hides itself on this display, so its trigger is the edge it's on.</param>
/// <param name="DockEdge">The edge the system's dock or taskbar is on, so a revealed plate on that edge keeps clear of its trigger.</param>
public sealed record PlateScreen(string? Id, Rect Frame, Rect Usable, bool DockHides, PlateEdge DockEdge = PlateEdge.Bottom);

/// <summary>
/// The plate's geometry, apart from the platform so it's tested: where the plate goes on a display for the edge it's
/// on, where a widget opened from a tile goes, the band that reveals it, the band it keeps windows out of, and which
/// window mode is in effect.
/// </summary>
public static class PlateLayout
{
    /// <summary>Between the plate and the Dock, taskbar or menu bar on its edge, and between a widget and the plate.</summary>
    public const double Gap = 8;
    /// <summary>Kept clear either end of the plate, at its longest; past that its tiles are cut off.</summary>
    public const double SideMargin = 24;
    /// <summary>The shortest the plate is along its edge, even with almost nothing on it.</summary>
    public const double MinWidth = 120;
    /// <summary>How deep the band along the edge is that brings a revealed plate out.</summary>
    public const double TriggerDepth = 4;
    /// <summary>
    /// With the system's dock hiding on the plate's edge too, the plate's trigger is lifted this far in from the edge,
    /// clear of the dock's own (as CoolDock does), so either can be reached.
    /// </summary>
    public const double TriggerLift = 30;
    /// <summary>Kept between a widget and the edges of the usable area.</summary>
    public const double ScreenMargin = 8;
    /// <summary>How far past its edges the pointer can stray from a revealed plate before it goes away.</summary>
    public const double LeaveSlack = 12;
    /// <summary>
    /// The widest a plate on the left or right is, as a share of the display's usable width, so one long title can't
    /// make it cover the desktop.
    /// </summary>
    public const double MaxSideShare = 0.4;

    /// <summary>The plate's tiles stack down, rather than running across, on this edge.</summary>
    public static bool IsVertical(PlateEdge edge) => edge is PlateEdge.Left or PlateEdge.Right;

    /// <summary>The plate's height for a size: how deep it is from its edge along the bottom or the top.</summary>
    public static double Height(PlateSize size) => size switch
    {
        PlateSize.Small => 48,
        PlateSize.Large => 80,
        _ => 64
    };

    /// <summary>The widest the plate can be on a display, along the bottom or the top.</summary>
    public static double MaxWidth(PlateScreen screen) => Math.Max(MinWidth, screen.Usable.Width - 2 * SideMargin);

    /// <summary>The tallest the plate can be on a display, on the left or the right.</summary>
    public static double MaxHeight(PlateScreen screen) => Math.Max(MinWidth, screen.Usable.Height - 2 * SideMargin);

    /// <summary>The plate's width for what its tiles want, kept between <see cref="MinWidth"/> and the display's room.</summary>
    public static double Width(PlateScreen screen, double wanted) => Math.Ceiling(Math.Clamp(wanted, MinWidth, MaxWidth(screen)));

    /// <summary>
    /// The plate's size on an edge for what its tiles want. Along the bottom or the top: as long as its tiles want
    /// (within the display) and as tall as its size, as it always was. On the left or the right: as tall as its stacked
    /// tiles want (within the display) and as wide as its widest tile, never narrower than the bar is tall at the
    /// bottom, nor wider than <see cref="MaxSideShare"/> of the display.
    /// </summary>
    public static Size SizeFor(PlateScreen screen, PlateEdge edge, PlateSize size, Size wanted)
    {
        if (!IsVertical(edge))
            return new Size(Width(screen, wanted.Width), Height(size));
        var thickness = Height(size);
        var widest = Math.Max(thickness, Math.Floor(screen.Usable.Width * MaxSideShare));
        var width = Math.Ceiling(Math.Clamp(wanted.Width, thickness, widest));
        var height = Math.Ceiling(Math.Clamp(wanted.Height, MinWidth, MaxHeight(screen)));
        return new Size(width, height);
    }

    /// <summary>
    /// The display with the closed notch's depth off the top of its usable area, for a plate along the top to go below it. A
    /// Mac's menu bar is as deep as that already; Windows has none, so the plate was drawn over the notch.
    /// </summary>
    public static PlateScreen BelowNotch(PlateScreen screen, double notchHeight)
    {
        var usable = screen.Usable;
        var top = Math.Min(Math.Max(usable.Y, screen.Frame.Y + notchHeight), usable.Bottom);
        return screen with { Usable = new Rect(usable.X, top, usable.Width, usable.Bottom - top) };
    }

    /// <summary>
    /// Docked on its edge: a gap in from that side of the usable area (above the Dock or taskbar at the bottom, below the
    /// menu bar at the top, beside a Dock on the left or right), centred along it.
    /// </summary>
    public static Rect Docked(PlateScreen screen, double width, double height, PlateEdge edge = PlateEdge.Bottom)
    {
        var usable = screen.Usable;
        var across = usable.X + (usable.Width - width) / 2;
        var down = usable.Y + (usable.Height - height) / 2;
        var (x, y) = edge switch
        {
            PlateEdge.Top => (across, usable.Y + Gap),
            PlateEdge.Left => (usable.X + Gap, down),
            PlateEdge.Right => (usable.Right - Gap - width, down),
            _ => (across, usable.Bottom - Gap - height)
        };
        return new Rect(Math.Round(x), Math.Round(y), width, height);
    }

    /// <summary>
    /// A floating plate: where it was left, or docked on its edge the first time. Kept wholly on the display, so a plate
    /// left on a display that's smaller now (or a position from another arrangement) comes back into view.
    /// </summary>
    public static Rect Floating(PlateScreen screen, double width, double height, Point? saved, PlateEdge edge = PlateEdge.Bottom)
    {
        if (saved is not { } at)
            return Docked(screen, width, height, edge);
        var frame = screen.Frame;
        var x = Math.Clamp(at.X, frame.X, Math.Max(frame.X, frame.Right - width));
        var y = Math.Clamp(at.Y, frame.Y, Math.Max(frame.Y, frame.Bottom - height));
        return new Rect(Math.Round(x), Math.Round(y), width, height);
    }

    /// <summary>Where the plate goes for a position and an edge.</summary>
    public static Rect Place(PlateScreen screen, PlatePosition position, double width, double height, Point? saved, PlateEdge edge = PlateEdge.Bottom)
        => position == PlatePosition.Floating ? Floating(screen, width, height, saved, edge) : Docked(screen, width, height, edge);

    /// <summary>
    /// The band along the display's edge that brings a revealed plate out: on that edge, from end to end of the plate.
    /// With the system's dock hiding on the same edge, lifted in from it, clear of the dock's own trigger
    /// (<see cref="TriggerLift"/>).
    /// </summary>
    public static Rect RevealBand(PlateScreen screen, Rect plate, PlateEdge edge = PlateEdge.Bottom)
    {
        var frame = screen.Frame;
        var lift = screen.DockHides && screen.DockEdge == edge ? TriggerLift : 0;
        return edge switch
        {
            PlateEdge.Top => new Rect(plate.X, frame.Y + lift, plate.Width, TriggerDepth),
            PlateEdge.Left => new Rect(frame.X + lift, plate.Y, TriggerDepth, plate.Height),
            PlateEdge.Right => new Rect(frame.Right - lift - TriggerDepth, plate.Y, TriggerDepth, plate.Height),
            _ => new Rect(plate.X, frame.Bottom - lift - TriggerDepth, plate.Width, TriggerDepth)
        };
    }

    /// <summary>A revealed plate stays while the pointer is on it, a little round it, or on the band that brought it.</summary>
    public static bool KeepsRevealed(PlateScreen screen, Rect plate, Point pointer, PlateEdge edge = PlateEdge.Bottom)
        => Contains(Grow(plate, LeaveSlack), pointer) || Contains(Grow(RevealBand(screen, plate, edge), LeaveSlack), pointer);

    /// <summary>The pointer is on the band that brings a revealed plate out.</summary>
    public static bool Reveals(PlateScreen screen, Rect plate, Point pointer, PlateEdge edge = PlateEdge.Bottom)
        => Contains(RevealBand(screen, plate, edge), pointer);

    /// <summary>
    /// The band kept clear of windows: the whole of the usable area along the plate's edge, from that side of the usable
    /// area (the Dock, the taskbar or the menu bar) to a gap past the plate.
    /// </summary>
    public static Rect ReservedBand(PlateScreen screen, Rect plate, PlateEdge edge = PlateEdge.Bottom)
    {
        var usable = screen.Usable;
        return edge switch
        {
            PlateEdge.Top => new Rect(usable.X, usable.Y, usable.Width, Math.Max(0, plate.Bottom + Gap - usable.Y)),
            PlateEdge.Left => new Rect(usable.X, usable.Y, Math.Max(0, plate.Right + Gap - usable.X), usable.Height),
            PlateEdge.Right => new Rect(plate.X - Gap, usable.Y, Math.Max(0, usable.Right - (plate.X - Gap)), usable.Height),
            _ => new Rect(usable.X, plate.Y - Gap, usable.Width, Math.Max(0, usable.Bottom - (plate.Y - Gap)))
        };
    }

    /// <summary>
    /// The window mode in effect. Keep clear only reserves a band that stays put: docked on its edge, with the platform
    /// able to (a Mac needs Accessibility). Otherwise it's Always on top.
    /// </summary>
    public static PlateWindowMode Effective(PlateWindowMode asked, PlatePosition position, bool canReserve)
        => asked == PlateWindowMode.KeepClear && (position != PlatePosition.AboveDock || !canReserve) ? PlateWindowMode.OnTop : asked;

    /// <summary>
    /// Where a widget opened from a tile goes: centred on the tile along the plate, a gap off the plate on the side away
    /// from its edge (above a plate at the bottom, below one at the top, beside one on the left or right), on the other
    /// side when there's no room there, and kept within the usable area.
    /// </summary>
    /// <param name="tileCentre">The tile's middle along the plate: across at the bottom or top, down on the left or right.</param>
    /// <param name="plate">The plate's frame.</param>
    /// <param name="size">The widget's size.</param>
    public static Point WidgetTopLeft(PlateScreen screen, double tileCentre, Rect plate, Size size, PlateEdge edge = PlateEdge.Bottom)
    {
        var usable = screen.Usable;
        if (IsVertical(edge))
        {
            var y = KeepWithin(tileCentre - size.Height / 2, usable.Y, usable.Bottom, size.Height);
            var right = plate.Right + Gap;
            var left = plate.X - Gap - size.Width;
            var rightFits = right + size.Width <= usable.Right - ScreenMargin;
            var leftFits = left >= usable.X + ScreenMargin;
            var x = edge == PlateEdge.Left
                ? (rightFits || !leftFits ? right : left)
                : (leftFits || !rightFits ? left : right);
            return new Point(Math.Round(x), Math.Round(y));
        }

        var across = KeepWithin(tileCentre - size.Width / 2, usable.X, usable.Right, size.Width);
        var above = plate.Y - Gap - size.Height;
        var below = plate.Bottom + Gap;
        var aboveFits = above >= usable.Y + ScreenMargin;
        var belowFits = below + size.Height <= usable.Bottom - ScreenMargin;
        var down = edge == PlateEdge.Top
            ? (belowFits || !aboveFits ? below : above)
            : (aboveFits ? above : below);
        return new Point(Math.Round(across), Math.Round(down));
    }

    /// <summary>A start kept a margin inside a span, for something this long.</summary>
    static double KeepWithin(double start, double from, double to, double length)
        => Math.Clamp(start, from + ScreenMargin, Math.Max(from + ScreenMargin, to - ScreenMargin - length));

    /// <summary>
    /// Where another app's window goes to keep out of the reserved band: moved away from the plate's edge until it's
    /// clear of the band, and made shorter (narrower, on the left or right) if it doesn't fit in the room left. Null
    /// when it's clear already, or it isn't on this display's band at all.
    /// </summary>
    /// <param name="window">The window's frame.</param>
    /// <param name="band">The reserved band (see <see cref="ReservedBand"/>).</param>
    /// <param name="minLength">The shortest (or narrowest) a window is made; one that would be smaller is only moved.</param>
    public static Rect? KeepClear(Rect window, PlateScreen screen, Rect band, PlateEdge edge = PlateEdge.Bottom, double minLength = 120)
    {
        if (window.Bottom <= band.Y || window.Y >= band.Bottom || window.Right <= band.X || window.X >= band.Right)
            return null;
        var usable = screen.Usable;
        var vertical = IsVertical(edge);
        var room = edge switch
        {
            PlateEdge.Top => usable.Bottom - band.Bottom,
            PlateEdge.Left => usable.Right - band.Right,
            PlateEdge.Right => band.X - usable.X,
            _ => band.Y - usable.Y
        };
        if (room <= 0)
            return null;
        var length = vertical ? window.Width : window.Height;
        var fitted = length <= room ? length : Math.Max(Math.Min(minLength, length), room);
        return edge switch
        {
            PlateEdge.Top => new Rect(window.X, band.Bottom, window.Width, fitted),
            PlateEdge.Left => new Rect(band.Right, window.Y, fitted, window.Height),
            PlateEdge.Right => new Rect(length <= room ? band.X - length : usable.X, window.Y, fitted, window.Height),
            _ => new Rect(window.X, length <= room ? band.Y - length : usable.Y, window.Width, fitted)
        };
    }

    /// <summary>
    /// Where a window that wouldn't be made smaller goes, at its own size: just past the band, except that with the
    /// plate at the bottom or on the right it never goes past the top or the left of the usable area, where its title
    /// bar would be out of reach.
    /// </summary>
    public static Point Away(Rect window, PlateScreen screen, Rect band, PlateEdge edge = PlateEdge.Bottom)
    {
        var usable = screen.Usable;
        return edge switch
        {
            PlateEdge.Top => new Point(window.X, band.Bottom),
            PlateEdge.Left => new Point(band.Right, window.Y),
            PlateEdge.Right => new Point(Math.Max(usable.X, band.X - window.Width), window.Y),
            _ => new Point(window.X, Math.Max(usable.Y, band.Y - window.Height))
        };
    }

    static bool Contains(Rect rect, Point point) => point.X >= rect.X && point.X <= rect.Right && point.Y >= rect.Y && point.Y <= rect.Bottom;

    static Rect Grow(Rect rect, double by) => new(rect.X - by, rect.Y - by, rect.Width + 2 * by, rect.Height + 2 * by);
}

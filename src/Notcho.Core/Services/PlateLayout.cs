namespace Notcho.Services;

/// <summary>Where the plate sits (Settings ▸ Plate ▸ Position).</summary>
public enum PlatePosition
{
    /// <summary>Always there, just above the Dock or taskbar.</summary>
    AboveDock,
    /// <summary>Hidden until the pointer rests on the bottom edge, then slides up.</summary>
    Reveal,
    /// <summary>Always there, wherever it was dragged.</summary>
    Floating
}

/// <summary>How the plate and app windows share the screen (Settings ▸ Plate ▸ Windows).</summary>
public enum PlateWindowMode
{
    /// <summary>The plate's band is reserved, as the taskbar's is: windows stop above it, and it's above them.</summary>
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
/// <param name="DockHidesAtBottom">The system's dock is at the bottom and hides itself, so its trigger is the bottom edge.</param>
public sealed record PlateScreen(string? Id, Rect Frame, Rect Usable, bool DockHidesAtBottom);

/// <summary>
/// The plate's geometry, apart from the platform so it's tested: where the plate goes on a display, where a widget
/// opened from a tile goes, the band that reveals it, the band it keeps windows out of, and which window mode is
/// in effect.
/// </summary>
public static class PlateLayout
{
    /// <summary>Between the plate and the Dock or taskbar below it, and between a widget and the plate.</summary>
    public const double Gap = 8;
    /// <summary>Kept clear either side of the plate, at its widest; past that its tiles scroll.</summary>
    public const double SideMargin = 24;
    /// <summary>The narrowest the plate is, even with almost nothing on it.</summary>
    public const double MinWidth = 120;
    /// <summary>How deep the band along the bottom edge is that brings a revealed plate up.</summary>
    public const double TriggerDepth = 4;
    /// <summary>
    /// With the system's dock hiding at the bottom too, the plate's trigger is lifted this far above the edge,
    /// clear of the dock's own (as CoolDock does), so either can be reached.
    /// </summary>
    public const double TriggerLift = 30;
    /// <summary>Kept between a widget and the edges of the usable area.</summary>
    public const double ScreenMargin = 8;
    /// <summary>How far past its edges the pointer can stray from a revealed plate before it goes away.</summary>
    public const double LeaveSlack = 12;

    /// <summary>The plate's height for a size.</summary>
    public static double Height(PlateSize size) => size switch
    {
        PlateSize.Small => 48,
        PlateSize.Large => 80,
        _ => 64
    };

    /// <summary>The widest the plate can be on a display.</summary>
    public static double MaxWidth(PlateScreen screen) => Math.Max(MinWidth, screen.Usable.Width - 2 * SideMargin);

    /// <summary>The plate's width for what its tiles want, kept between <see cref="MinWidth"/> and the display's room.</summary>
    public static double Width(PlateScreen screen, double wanted) => Math.Ceiling(Math.Clamp(wanted, MinWidth, MaxWidth(screen)));

    /// <summary>Above the Dock: centred along the bottom of the usable area, a gap above the Dock or taskbar.</summary>
    public static Rect Docked(PlateScreen screen, double width, double height)
    {
        var usable = screen.Usable;
        var x = usable.X + (usable.Width - width) / 2;
        var y = usable.Bottom - Gap - height;
        return new Rect(Math.Round(x), Math.Round(y), width, height);
    }

    /// <summary>
    /// A floating plate: where it was left, or above the Dock the first time. Kept wholly on the display, so a plate
    /// left on a display that's smaller now (or a position from another arrangement) comes back into view.
    /// </summary>
    public static Rect Floating(PlateScreen screen, double width, double height, Point? saved)
    {
        if (saved is not { } at)
            return Docked(screen, width, height);
        var frame = screen.Frame;
        var x = Math.Clamp(at.X, frame.X, Math.Max(frame.X, frame.Right - width));
        var y = Math.Clamp(at.Y, frame.Y, Math.Max(frame.Y, frame.Bottom - height));
        return new Rect(Math.Round(x), Math.Round(y), width, height);
    }

    /// <summary>Where the plate goes for a position.</summary>
    public static Rect Place(PlateScreen screen, PlatePosition position, double width, double height, Point? saved)
        => position == PlatePosition.Floating ? Floating(screen, width, height, saved) : Docked(screen, width, height);

    /// <summary>
    /// The band along the bottom that brings a revealed plate up: under the plate, from edge to edge of it. With the
    /// system's dock hiding at the bottom, lifted above the dock's trigger (<see cref="TriggerLift"/>).
    /// </summary>
    public static Rect RevealBand(PlateScreen screen, Rect plate)
    {
        var bottom = screen.Frame.Bottom - (screen.DockHidesAtBottom ? TriggerLift : 0);
        return new Rect(plate.X, bottom - TriggerDepth, plate.Width, TriggerDepth);
    }

    /// <summary>A revealed plate stays while the pointer is on it, a little round it, or on the band that brought it.</summary>
    public static bool KeepsRevealed(PlateScreen screen, Rect plate, Point pointer)
    {
        var around = new Rect(plate.X - LeaveSlack, plate.Y - LeaveSlack, plate.Width + 2 * LeaveSlack, plate.Height + 2 * LeaveSlack);
        return Contains(around, pointer) || Contains(Grow(RevealBand(screen, plate), LeaveSlack), pointer);
    }

    /// <summary>The pointer is on the band that brings a revealed plate up.</summary>
    public static bool Reveals(PlateScreen screen, Rect plate, Point pointer) => Contains(RevealBand(screen, plate), pointer);

    /// <summary>
    /// The band kept clear of windows: the display's usable width, from a gap above the plate down to the bottom of
    /// the usable area (the top of the Dock or taskbar).
    /// </summary>
    public static Rect ReservedBand(PlateScreen screen, Rect plate)
    {
        var usable = screen.Usable;
        var top = plate.Y - Gap;
        return new Rect(usable.X, top, usable.Width, Math.Max(0, usable.Bottom - top));
    }

    /// <summary>
    /// The window mode in effect. Keep clear only reserves a band that stays put: above the Dock, with the platform
    /// able to (a Mac needs Accessibility). Otherwise it's Always on top.
    /// </summary>
    public static PlateWindowMode Effective(PlateWindowMode asked, PlatePosition position, bool canReserve)
        => asked == PlateWindowMode.KeepClear && (position != PlatePosition.AboveDock || !canReserve) ? PlateWindowMode.OnTop : asked;

    /// <summary>
    /// Where a widget opened from a tile goes: centred over the tile, its bottom a gap above the plate (below it, if
    /// the plate's at the top of the screen), and kept within the usable area.
    /// </summary>
    /// <param name="tileCentreX">The tile's middle, across.</param>
    /// <param name="plate">The plate's frame.</param>
    /// <param name="size">The widget's size.</param>
    public static Point WidgetTopLeft(PlateScreen screen, double tileCentreX, Rect plate, Size size)
    {
        var usable = screen.Usable;
        var x = Math.Clamp(tileCentreX - size.Width / 2, usable.X + ScreenMargin, Math.Max(usable.X + ScreenMargin, usable.Right - ScreenMargin - size.Width));
        var above = plate.Y - Gap - size.Height;
        var y = above >= usable.Y + ScreenMargin ? above : plate.Bottom + Gap;
        return new Point(Math.Round(x), Math.Round(y));
    }

    /// <summary>
    /// Where another app's window goes to keep out of the reserved band: moved up until its bottom is at the band's
    /// top, and made shorter if it's taller than the room above. Null when it's clear already, or it isn't on this
    /// display's band at all.
    /// </summary>
    /// <param name="window">The window's frame.</param>
    /// <param name="band">The reserved band (see <see cref="ReservedBand"/>).</param>
    /// <param name="minHeight">The shortest a window is made; one that would be shorter is only moved.</param>
    public static Rect? KeepClear(Rect window, PlateScreen screen, Rect band, double minHeight = 120)
    {
        if (window.Bottom <= band.Y || window.Y >= band.Bottom || window.Right <= band.X || window.X >= band.Right)
            return null;
        var top = screen.Usable.Y;
        var room = band.Y - top;
        if (room <= 0)
            return null;
        if (window.Height <= room)
            return new Rect(window.X, band.Y - window.Height, window.Width, window.Height);
        return new Rect(window.X, top, window.Width, Math.Max(Math.Min(minHeight, window.Height), room));
    }

    static bool Contains(Rect rect, Point point) => point.X >= rect.X && point.X <= rect.Right && point.Y >= rect.Y && point.Y <= rect.Bottom;

    static Rect Grow(Rect rect, double by) => new(rect.X - by, rect.Y - by, rect.Width + 2 * by, rect.Height + 2 * by);
}

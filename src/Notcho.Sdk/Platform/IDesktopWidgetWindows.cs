namespace Notcho.Platform;

/// <summary>
/// Turns ordinary windows into desktop widgets: no title bar or frame, see-through around their card, behind
/// every app window (just above the desktop's icons), on every desktop / Space, and kept out of the app
/// switcher and taskbar. Optional: a head registers one where it can (see <see cref="Services.DesktopWidgets"/>).
/// </summary>
public interface IDesktopWidgetWindows
{
    /// <summary>
    /// Makes a window a widget, once it has its native window. <paramref name="dragHandle"/> is the part of
    /// it that moves the window when dragged: the widget's header.
    /// </summary>
    void Configure(Window window, View dragHandle);

    /// <summary>
    /// The window's top left on screen, in points from the top left of the primary display; null where the
    /// platform won't say (Wayland).
    /// </summary>
    Point? GetPosition(Window window);

    /// <summary>Puts the window's top left there (same units as <see cref="GetPosition"/>), where the platform allows it.</summary>
    void SetPosition(Window window, Point topLeft);

    /// <summary>Sizes the window to its content, in points.</summary>
    void SetSize(Window window, Size size);

    /// <summary>
    /// Room the platform keeps above the page inside the window, in points: on AppKit, the hidden title bar's.
    /// The window has to be this much taller than its card, or the card's bottom is cut off.
    /// </summary>
    double TopInset(Window window) => 0;

    /// <summary>
    /// Brings the window to the front with the keyboard, as a widget opened from the plate is. <paramref name="lostFocus"/>,
    /// when given, is told once when it loses the keyboard (a click anywhere else), which puts it away.
    /// </summary>
    void Present(Window window, Action? lostFocus) { }

    /// <summary>A widget presented from the plate, dragged off to stay: back to a widget's place, behind app windows.</summary>
    void Rest(Window window) { }

    /// <summary>
    /// Keeps a widget above app windows, without bringing it forward to take the keyboard, until <see cref="Rest"/>: a
    /// card that floats (Pixel Pals' panel). Where a head can't, it stays behind them.
    /// </summary>
    void Float(Window window) { }

    /// <summary>The primary display's usable area (clear of the menu bar, Dock or taskbar), in the same units, for placing a new widget.</summary>
    Rect WorkArea { get; }
}

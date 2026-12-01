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

    /// <summary>The primary display's usable area (clear of the menu bar, Dock or taskbar), in the same units, for placing a new widget.</summary>
    Rect WorkArea { get; }
}

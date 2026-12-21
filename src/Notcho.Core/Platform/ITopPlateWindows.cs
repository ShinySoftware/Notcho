namespace Notcho.Platform;

/// <summary>
/// The window of the wide plate at the top of the screen, either side of the notch, on a platform that can put one there
/// (macOS for now; see <see cref="Services.TopPlate"/>). Over the menu bar, just behind the notch's own window, on every
/// Space. Without one the top plate is just the notch, and Settings doesn't offer more.
/// </summary>
/// <remarks>Points from the display's top left, y down, as the notch's window has them.</remarks>
public interface ITopPlateWindows
{
    /// <summary>Makes a window the plate's, once it has its native window.</summary>
    void Configure(Window window);

    /// <summary>Places the window on a display, right behind the notch's.</summary>
    /// <param name="covers">It hides the whole of what the system draws there: one solid shape, the whole width.</param>
    /// <param name="fullWidth">It's the whole width, which keeps the top of the display from other windows where the system can.</param>
    void Place(Window window, string? displayId, Rect frame, Window? notch, bool covers, bool fullWidth);

    /// <summary>
    /// Cuts the window to what's drawn, in its points, where a window can't be see-through itself (Windows); nothing
    /// elsewhere. Each piece with its corners.
    /// </summary>
    void Shape(Window window, IReadOnlyList<(Rect Frame, CornerRadius Corners)> pieces) { }

    /// <summary>
    /// How far below the very top of the display the system starts its work area now because of this plate's window, which
    /// the notch is placed from: the notch goes up by as much. Nothing where nothing's kept.
    /// </summary>
    double TopInset(string? displayId) => 0;

    /// <summary>
    /// How far below the display's top the plate starts, in its points: clear of a bar the system draws over every window
    /// (GNOME's top bar), and never moved by the plate's own band. Nothing where the plate can have the very top.
    /// </summary>
    double ClearTop(string? displayId) => 0;

    /// <summary>Lets go of the window, and of anything kept for it, before it closes.</summary>
    void Release(Window window) { }

    /// <summary>Shows or hides the window without closing it. Hidden, what's under it gets the clicks.</summary>
    void SetVisible(Window window, bool visible);

    /// <summary>An app or video is full screen on the display.</summary>
    bool IsFullScreen(string? displayId);

    /// <summary>Where the pointer is on the display.</summary>
    Point PointerOn(string? displayId);

    /// <summary>The key that moves the plate aside is down: the left or right Option on a Mac.</summary>
    bool IsAsideKeyDown { get; }

    /// <summary>The main mouse button is down, wherever the pointer is: an end of the plate being dragged.</summary>
    bool IsButtonDown { get; }

    /// <summary>The system draws its recording indicator in the display's top right corner, over everything.</summary>
    bool HasCornerIndicator { get; }

    /// <summary>
    /// Starts or stops watching for the pointer pushed up against the top of a display, past the plate, to reach the menu bar
    /// the system hides under it (see <see cref="IMenuBarHiding"/>). Asked for per display; <see cref="MenuBarPushed"/>
    /// says which. Nothing where the system has no such menu bar.
    /// </summary>
    void WatchMenuBarPush(string? displayId, bool on) { }

    /// <summary>
    /// The pointer was pushed up past the plate on a display being watched (<see cref="WatchMenuBarPush"/>): the system's
    /// menu bar is wanted. On the main thread.
    /// </summary>
    event Action<string?>? MenuBarPushed { add { } remove { } }

    /// <summary>One of the system's menus is open (an app's, from its menu bar or from the plate), which the plate stays aside for.</summary>
    bool IsMenuOpen => false;

    /// <summary>
    /// Keeps other apps' windows from going under the plate on a display: one whose top is above <paramref name="below"/>
    /// (the display's points, from its top) is moved down to start there. Zero stops it. Only where the system has given the
    /// plate's band to windows (a Mac whose menu bar hides itself).
    /// </summary>
    void KeepWindowsClear(string? displayId, double below) { }
}

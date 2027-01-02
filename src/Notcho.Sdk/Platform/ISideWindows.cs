namespace Notcho.Platform;

/// <summary>
/// The side notches' windows on a head that can keep a window at an edge over the others (a Mac, Windows, and Linux under X11): the lips, drawn
/// natively in windows every click goes through and that never take the keyboard, and the shelf's window, which slides out
/// over the apps without pushing them or taking the keyboard from the app in front. Also what the side needs of the
/// displays: where they are, the Dock's or taskbar's edge, the pointer and its buttons, and a full-screen app. Without one
/// (Linux under Wayland) there are no sides and Settings doesn't offer them.
/// </summary>
/// <remarks>Points from the top left of the primary display, y down, as <see cref="IDesktopWidgetWindows"/>. On the main thread.</remarks>
public interface ISideWindows
{
    /// <summary>Every display, the primary one first.</summary>
    IReadOnlyList<SideDisplay> Displays();

    /// <summary>Where the pointer is.</summary>
    Point PointerPosition { get; }

    /// <summary>A mouse button is held: a drag, a selection, a window being moved.</summary>
    bool IsButtonDown { get; }

    /// <summary>An app or a video is full screen on the display: no side there.</summary>
    bool IsFullScreen(SideDisplay display);

    /// <summary>
    /// Draws these lips, each in a window of its own at its <see cref="SideLip.Area"/>, and takes away any other. Empty takes
    /// them all away. Called again only when a lip swells, moves or changes colour, so a head redraws what it's given.
    /// </summary>
    void ShowLips(IReadOnlyList<SideLip> lips);

    /// <summary>Makes a window the shelf's, once it has its native window: no frame, over app windows, on every desktop, never taking the keyboard.</summary>
    void Configure(Window window);

    /// <summary>Moves and sizes the shelf's window.</summary>
    void SetFrame(Window window, Rect frame);

    /// <summary>Shows or hides the shelf's window without closing it.</summary>
    void SetVisible(Window window, bool visible);
}

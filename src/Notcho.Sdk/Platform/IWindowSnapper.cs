namespace Notcho.Platform;

/// <summary>
/// A display windows are snapped on, in the head's own units: points from the primary display's top-left corner on a Mac,
/// physical pixels from the same corner on Windows.
/// </summary>
/// <param name="Id">The head's name for it, stable while it's plugged in.</param>
/// <param name="Name">What it's called on screen ("Built-in Display", "Display 2").</param>
/// <param name="Frame">The whole display.</param>
/// <param name="Usable">What windows may cover: the display less the menu bar and the Dock, or the taskbar.</param>
/// <param name="Scale">Units to a point: 1 on a Mac, the display's scale on Windows, so a gap in points is the same everywhere.</param>
public sealed record SnapDisplay(string Id, string Name, Rect Frame, Rect Usable, double Scale = 1);

/// <summary>
/// Another app's window, as the head found it: who it is, where it is now (its visible frame, without Windows' invisible
/// resize borders) and what to call it. <see cref="Handle"/> is the head's own, for moving it later.
/// </summary>
/// <param name="Id">Stays the same for the window while it's open, so its place before a snap can be remembered.</param>
/// <param name="App">The app it belongs to, or its title, for the tab to say which window it is.</param>
public sealed record SnapWindow(string Id, string App, Rect Frame)
{
    /// <summary>The head's own handle on the window (an Accessibility element on a Mac, an HWND on Windows).</summary>
    public object? Handle { get; init; }

    /// <summary>
    /// Where its app is on disk (a Mac's bundle, a Windows program's .exe), so a window set can open it again and tell its
    /// windows from another app's of the same name; null where it can't be told.
    /// </summary>
    public string? AppPath { get; init; }
}

/// <summary>A window being dragged, and where the pointer is, in the head's units (see <see cref="SnapDisplay"/>).</summary>
public sealed record SnapDrag(SnapWindow Window, Point Pointer);

/// <summary>The keys held to drag a window from anywhere in it, rather than by its title bar. Stored by name: never renamed.</summary>
public enum SnapDragKey
{
    /// <summary>No key: windows are only moved by their title bars, as usual.</summary>
    Off,
    /// <summary>⌥ on a Mac, Alt on Windows.</summary>
    Option,
    /// <summary>⌃⌥ on a Mac, Ctrl+Alt on Windows: fewer apps do anything with a click while both are held.</summary>
    ControlOption
}

/// <summary>
/// Moving and resizing other apps' windows, for Snap: the displays and their usable areas, the window in front or under
/// the pointer, moving one to a frame, following a drag (with a key held, or by the title bar) and a see-through preview of
/// where a dragged window will land. One per head that can (macOS through Accessibility, Windows through Win32). Linux has
/// none: Wayland lets no app move another's windows.
/// </summary>
/// <remarks>Everything is called on the main thread, and every event comes on it.</remarks>
public interface IWindowSnapper
{
    /// <summary>The system lets Notcho move other apps' windows now (Accessibility on a Mac). Always true where there's nothing to allow.</summary>
    bool IsTrusted { get; }

    /// <summary>Asks for what <see cref="IsTrusted"/> needs: the system's prompt, and its settings opened where it's allowed.</summary>
    void RequestTrust();

    /// <summary>Every display, the primary one first.</summary>
    IReadOnlyList<SnapDisplay> Displays();

    /// <summary>The front window of another app than Notcho (so the one in front before the notch opened), or null when there's none.</summary>
    SnapWindow? FrontWindow();

    /// <summary>
    /// Every other app's ordinary window that's showing, front to back, each with its <see cref="SnapWindow.AppPath"/>: what a
    /// window set saves and puts back. Minimised windows and those on another Space or virtual desktop aren't among them.
    /// </summary>
    IReadOnlyList<SnapWindow> Windows() => [];

    /// <summary>
    /// Moves a window to a frame (its visible frame, in the head's units), restoring it first if it's maximised. Returns
    /// where it ended up, as some windows keep a size of their own; null when it can't be moved (gone, full screen, not allowed).
    /// </summary>
    Rect? Move(SnapWindow window, Rect frame);

    /// <summary>Windows dragged by their title bars can be followed too (macOS; Windows has its own Snap for that).</summary>
    bool CanFollowTitleBars { get; }

    /// <summary>
    /// Starts following drags, or switches what's followed: with <paramref name="key"/> held, a drag anywhere in a window
    /// moves it (the click never reaches the app); with <paramref name="titleBars"/>, a window dragged by its title bar is
    /// followed as it is. False when it can't (not allowed yet).
    /// </summary>
    bool FollowDrags(SnapDragKey key, bool titleBars);

    /// <summary>Stops following drags, and takes down whatever it watched them with.</summary>
    void StopDrags();

    /// <summary>A window followed is being dragged: the pointer moved.</summary>
    event EventHandler<SnapDrag>? Dragging;

    /// <summary>A window followed was let go.</summary>
    event EventHandler<SnapDrag>? Dropped;

    /// <summary>Shows where a dragged window will land, see-through and above everything, or hides it with null.</summary>
    void Preview(Rect? frame);
}

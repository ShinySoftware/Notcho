using Notcho.Services;

namespace Notcho.Platform;

/// <summary>
/// The plate's window on a platform that has one (macOS and Windows; see <see cref="NotchoPlate"/>): no frame,
/// clear round the plate, on every desktop / Space, kept out of the app switcher and taskbar, never taking the
/// keyboard, at the level its window mode asks, and the room it keeps clear of other windows. Without one the
/// plate isn't offered.
/// </summary>
/// <remarks>Points from the top left of the primary display, y down, as <see cref="IDesktopWidgetWindows"/>.</remarks>
public interface IPlateWindows
{
    /// <summary>Makes a window the plate's, once it has its native window.</summary>
    void Configure(Window window);

    /// <summary>Puts the window at the level a mode wants: above app windows, or just above the desktop.</summary>
    void SetMode(Window window, PlateWindowMode mode);

    /// <summary>
    /// The display the plate goes on: the one with this id, or the primary display for null, empty, or one that
    /// isn't connected. Its usable area leaves out the reserved band of <paramref name="window"/>, the plate asking, but
    /// keeps every other plate's, so plates on two edges meet rather than overlap.
    /// </summary>
    PlateScreen GetScreen(string? displayId, Window? window = null);

    /// <summary>Where the window is now, or null before it's shown.</summary>
    Rect? GetFrame(Window window);

    /// <summary>Moves and sizes the window.</summary>
    void SetFrame(Window window, Rect frame);

    /// <summary>Shows or hides the window without closing it, fading where the platform can.</summary>
    void SetVisible(Window window, bool visible);

    /// <summary>Dragging the window by this view moves it (a floating plate's grip).</summary>
    void AttachDrag(Window window, View handle);

    /// <summary>Other windows can be kept out of a band now. False on a Mac until Accessibility is allowed.</summary>
    bool CanReserve { get; }

    /// <summary>Asks for what <see cref="CanReserve"/> needs, where there's anything to ask for.</summary>
    void AskToReserve();

    /// <summary>Raised when <see cref="CanReserve"/> may have changed (Accessibility allowed while Notcho runs).</summary>
    event EventHandler? CanReserveChanged;

    /// <summary>
    /// Keeps other windows out of a band along an edge of the display, for as long as it's asked (again with a new band
    /// or edge, to move it). Windows are pushed away from that edge.
    /// </summary>
    void Reserve(Window window, PlateScreen screen, Rect band, PlateEdge edge);

    /// <summary>Gives the band back.</summary>
    void Release(Window window);

    /// <summary>Where the pointer is.</summary>
    Point PointerPosition { get; }

    /// <summary>An app or video is full screen on the display.</summary>
    bool IsFullScreen(PlateScreen screen);
}

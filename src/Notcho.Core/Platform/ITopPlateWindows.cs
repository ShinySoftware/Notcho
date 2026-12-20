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
    void Place(Window window, string? displayId, Rect frame, Window? notch, bool covers);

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
}

namespace Notcho.Platform;

/// <summary>A display as the Assistant's screen tools see it.</summary>
/// <param name="Id">Spelt as the notch and the plate spell a display's id.</param>
/// <param name="Frame">
/// Where it is on the desktop in points, from the primary display's top-left, y down: the space
/// <see cref="IScreenDrawing.Sketch"/> and <see cref="IScreenDrawing.PointAt"/> take their points in (on Windows, each
/// monitor's pixels over its own scale).
/// </param>
/// <param name="Scale">Its pixels to a point: 2 on a Retina display, a monitor's DPI over 96 on Windows.</param>
public sealed record ScreenDisplay(string Id, CaptureRect Frame, double Scale);

/// <summary>The window in front, belonging to another app: the one the person is working in.</summary>
/// <param name="App">The app's name, as the system shows it.</param>
/// <param name="ProcessId">The app's process, for reading its controls (<see cref="IScreenElements"/>).</param>
/// <param name="Frame">Where it is, in the desktop's points as <see cref="ScreenDisplay.Frame"/> is measured.</param>
/// <param name="Title">Its title where the system gives it; null where it doesn't (macOS without Screen Recording).</param>
public sealed record ScreenWindow(string App, int ProcessId, CaptureRect Frame, string? Title);

/// <summary>
/// One look at the screen: a picture of the display with the window in front (or the main display, when no other
/// app's window is), made small enough to send to a model, without Notcho's own windows; and what it was a picture of.
/// </summary>
/// <param name="Jpeg">The picture, as a JPEG.</param>
/// <param name="Width">The picture's width in pixels: at most <see cref="ScreenMap.LongSide"/> on its long side.</param>
/// <param name="Height">The picture's height in pixels.</param>
/// <param name="Display">The display it's a picture of. Pixels of the picture map to its points through <see cref="ScreenMap"/>.</param>
/// <param name="Window">The window in front, on that display; null when there's none of another app's.</param>
/// <param name="Pointer">Where the pointer is, in the desktop's points; null where the head can't say.</param>
public sealed record ScreenFrame(byte[] Jpeg, int Width, int Height, ScreenDisplay Display, ScreenWindow? Window, DrawPoint? Pointer)
{
    public const string MediaType = "image/jpeg";
}

/// <summary>
/// The screen as the Assistant sees it: a picture taken when one of its screen tools asks (never a stream, never
/// kept), of the display with the window the person is working in, at most <see cref="ScreenMap.LongSide"/> pixels
/// on its long side, as a JPEG, and without Notcho's own windows (the notch, the panel, the highlight). A head
/// registers one where it can see the screen; without one the Assistant has no screen tools.
/// </summary>
public interface IScreenFeed
{
    /// <summary>Whether the system lets Notcho see the screen now (on a Mac, Screen Recording, asked once by Capture).</summary>
    CapturePermission Permission { get; }

    /// <summary>Asks the system for it: the same ask as Capture's. True when granted.</summary>
    Task<bool> RequestPermissionAsync();

    /// <summary>
    /// A picture of the display with the window in front now, and what it was of. Throws when the screen can't be
    /// seen (no permission, no display), with a message that can be shown.
    /// </summary>
    Task<ScreenFrame> LookAsync(CancellationToken cancellationToken);
}

/// <summary>One of an app's controls, as Accessibility reports it.</summary>
/// <param name="Id">Its name for this look only ("e12"): the next look numbers them again.</param>
/// <param name="Role">What it is, in the system's words without its prefix ("button", "text field", "checkbox").</param>
/// <param name="Label">What it says or is called; null when it says nothing.</param>
/// <param name="Value">What's in it (a field's text, a checkbox's state); never a secure field's.</param>
/// <param name="Frame">Where it is, in the desktop's points as <see cref="ScreenDisplay.Frame"/> is measured.</param>
/// <param name="Secure">A password field: only its role is given, never what's typed in it.</param>
/// <param name="Enabled">It can be used now.</param>
public sealed record ScreenElement(string Id, string Role, string? Label, string? Value, CaptureRect Frame, bool Secure, bool Enabled);

/// <summary>
/// The controls of the window in front, read through Accessibility, so the Assistant can name what it points at by
/// what it is rather than by where it looks to be. Read only: nothing is pressed or typed through it yet. A head
/// registers one where it can read them (macOS); elsewhere the screen tools go by the picture alone.
/// </summary>
public interface IScreenElements
{
    /// <summary>The system lets Notcho read other apps' controls (on a Mac, Accessibility).</summary>
    bool IsTrusted { get; }

    /// <summary>Asks for what <see cref="IsTrusted"/> needs: the system's prompt, and its settings opened where it's allowed.</summary>
    void RequestTrust();

    /// <summary>
    /// The controls of the app's focused window, front to back as the app lists them, at most <paramref name="most"/>,
    /// within a moment (an app that's stuck gives fewer, or none). Empty without <see cref="IsTrusted"/>. Any thread.
    /// </summary>
    IReadOnlyList<ScreenElement> Read(int processId, int most);
}

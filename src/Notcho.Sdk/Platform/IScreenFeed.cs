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
    /// A picture of the display with the window in front now, and what it was of. The windows of the apps named in
    /// <paramref name="hiddenApps"/> (by the name <see cref="ScreenWindow.App"/> gives, any case) are left out of it where
    /// the head can (on a Mac and Windows), and one of theirs is never the <see cref="ScreenFrame.Window"/>. Throws when the
    /// screen can't be seen (no permission, no display), with a message that can be shown.
    /// </summary>
    Task<ScreenFrame> LookAsync(IReadOnlyCollection<string> hiddenApps, CancellationToken cancellationToken);
}

/// <summary>What's done to one of an app's controls: always through Accessibility, never with the mouse or the keyboard.</summary>
public enum ScreenActionKind
{
    /// <summary>What a click does: a button pressed, a checkbox ticked, a link followed, a menu item chosen.</summary>
    Press,
    /// <summary>The keyboard's focus put on it, as a click on a field would.</summary>
    Focus,
    /// <summary>A field's text set to <see cref="ScreenAction.Text"/>, in place of what was there.</summary>
    SetText,
    /// <summary>The option called <see cref="ScreenAction.Text"/> picked in a pop-up, a combo box or a list.</summary>
    Pick,
    /// <summary>The scroll area it's in (the window's, with no control) moved by <see cref="ScreenAction.Amount"/> pages.</summary>
    Scroll,
    /// <summary>It scrolled into view.</summary>
    Reveal,
    /// <summary>A slider or a stepper moved up by <see cref="ScreenAction.Amount"/> steps.</summary>
    Increase,
    /// <summary>A slider or a stepper moved down by <see cref="ScreenAction.Amount"/> steps.</summary>
    Decrease,
    /// <summary>Its menu opened, as a right click would.</summary>
    ShowMenu
}

/// <summary>Which way <see cref="ScreenActionKind.Scroll"/> goes.</summary>
public enum ScrollDirection
{
    Up,
    Down,
    Left,
    Right
}

/// <summary>Something to do to a control (<see cref="IScreenElements.Act"/>).</summary>
public sealed record ScreenAction(ScreenActionKind Kind, string? Text = null, ScrollDirection Direction = ScrollDirection.Down, int Amount = 1);

/// <summary>One of an app's controls, as Accessibility reports it.</summary>
/// <param name="Id">Its name for this look only ("e12"): the next look numbers them again.</param>
/// <param name="Role">What it is, in the system's words without its prefix ("button", "text field", "checkbox").</param>
/// <param name="Label">What it says or is called; null when it says nothing.</param>
/// <param name="Value">What's in it (a field's text, a checkbox's state); never a secure field's.</param>
/// <param name="Frame">
/// Where it is, in the desktop's points as <see cref="ScreenDisplay.Frame"/> is measured; empty (no width) where the
/// system doesn't say where on the screen it is (Linux under Wayland).
/// </param>
/// <param name="Secure">A password field: only its role is given, never what's typed in it.</param>
/// <param name="Enabled">It can be used now.</param>
public sealed record ScreenElement(string Id, string Role, string? Label, string? Value, CaptureRect Frame, bool Secure, bool Enabled);

/// <summary>The control that has the keyboard, as <see cref="IScreenElements.Focused"/> finds it just before a key goes.</summary>
/// <param name="App">Its app's name, as the system shows it.</param>
/// <param name="ProcessId">Its app's process.</param>
/// <param name="Role">What it is, as <see cref="ScreenElement.Role"/> says it; null where there's no focused control, only an app.</param>
/// <param name="Label">What it's called; never a secure field's value.</param>
/// <param name="Secure">A password field (or the system keeping keys from every app): nothing is ever typed into it.</param>
public sealed record ScreenFocus(string App, int ProcessId, string? Role, string? Label, bool Secure);

/// <summary>
/// The controls of the window in front, read through Accessibility, so the Assistant can name what it points at by
/// what it is rather than by where it looks to be, and use them where the head can (<see cref="CanAct"/>): pressed,
/// filled in, picked from, scrolled, always through the app's own Accessibility, so the pointer never moves and no key
/// is pressed. A head registers one where it can read them (Accessibility on a Mac, UI Automation on Windows, AT-SPI on
/// Linux); elsewhere the screen tools go by the picture alone.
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

    /// <summary>
    /// The controls of the window that has the keyboard, for a head whose picture of the screen can't say which window is
    /// in front (Linux under Wayland, where AT-SPI still knows the active window): its app's name and process with them.
    /// Null where the head can't, or there's none.
    /// </summary>
    (string App, int ProcessId)? FrontApp() => null;

    /// <summary>The head can act on the controls it reads (<see cref="Act"/>).</summary>
    bool CanAct => false;

    /// <summary>
    /// Does <paramref name="action"/> to one of the controls the last <see cref="Read"/> listed, by its id; with no id,
    /// to the window the last read was of (only <see cref="ScreenActionKind.Scroll"/>). Null once it's done; otherwise why
    /// it couldn't be, for the model ("e4 can't be pressed"). Never types into a secure field. Any thread; an app that
    /// doesn't answer within a moment fails it.
    /// </summary>
    string? Act(string? id, ScreenAction action) => "This computer can't use apps' controls.";

    /// <summary>
    /// The head can say which control has the keyboard (<see cref="Focused"/>): what the Assistant's Drive needs before it
    /// presses a key, so nothing is ever typed into a password field.
    /// </summary>
    bool CanTellFocus => false;

    /// <summary>
    /// The control that has the keyboard now, whatever app it's in, with whether it's a password field; null where the
    /// head can't say or there's none. Any thread; an app that doesn't answer within a moment gives its app alone.
    /// </summary>
    ScreenFocus? Focused() => null;

    /// <summary>
    /// The app whose window is at a point of the desktop (in the screen's points, as <see cref="ScreenDisplay.Frame"/> is
    /// measured), for the Assistant's Drive to refuse a click on an app kept from it or on Notcho itself; null where the
    /// head can't say.
    /// </summary>
    (string App, int ProcessId)? AppAt(DrawPoint at) => null;
}

/// <summary>
/// Opens an app by its name, a web address or a file, for the Assistant's <c>screen_open</c>: the system's own way on
/// each head (<c>open</c> on a Mac, the shell and the Start menu's shortcuts on Windows, desktop entries on Linux).
/// </summary>
public interface IAppLauncher
{
    /// <summary>
    /// Opens <paramref name="target"/>: an address (https:, mailto:), an existing file or folder, or else an app by the
    /// name it's shown with. Null once it's opened; otherwise why not, for the model.
    /// </summary>
    Task<string?> OpenAsync(string target, CancellationToken cancellationToken);
}

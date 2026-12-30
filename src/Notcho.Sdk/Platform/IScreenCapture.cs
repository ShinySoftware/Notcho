namespace Notcho.Platform;

/// <summary>A still picture of the screen, a recording of it, or the text in it.</summary>
public enum CaptureMode
{
    Screenshot,
    Record,
    /// <summary>The words in a picture of it, recognised and copied: the picture itself is never saved.</summary>
    Text
}

/// <summary>What's captured: an area dragged out on a display, one window, or a whole display.</summary>
public enum CaptureScope
{
    Area,
    Window,
    Screen
}

/// <summary>What a capture can choose besides its picture: the pointer in it, and for a recording, the sound.</summary>
[Flags]
public enum CaptureExtras
{
    None = 0,
    /// <summary>The pointer can be shown or left out.</summary>
    Cursor = 1,
    /// <summary>What the computer is playing can be recorded with the picture.</summary>
    SystemAudio = 2,
    /// <summary>The microphone can be recorded with the picture.</summary>
    Microphone = 4
}

/// <summary>Whether the system lets Notcho see the screen.</summary>
public enum CapturePermission
{
    Granted,
    /// <summary>Not asked yet, or the head can't tell until it tries (a desktop that asks each time).</summary>
    NotDetermined,
    Denied
}

/// <summary>A display to capture.</summary>
public sealed record CaptureDisplay(string Id, string Name, bool IsPrimary);

/// <summary>A rectangle in points, from the top-left corner of whatever it's measured against.</summary>
public readonly record struct CaptureRect(double X, double Y, double Width, double Height)
{
    public double Right => this.X + this.Width;

    public double Bottom => this.Y + this.Height;
}

/// <summary>A window to capture, for a head that lists them rather than picking one on screen.</summary>
/// <param name="Id">The platform's own id for it: only good until the window closes.</param>
public sealed record CaptureWindow(string Id, string Title, string? Application);

/// <summary>What was picked to capture.</summary>
/// <param name="DisplayId">The display a whole screen is captured from, or the one an area was dragged on. Null for the primary display, or where the system asks.</param>
/// <param name="Area">For an area: the rectangle on that display, in points from its top-left corner.</param>
/// <param name="WindowId">For a window: the platform's id for it. Null where the system asks which one.</param>
/// <param name="Name">What it is, in a few words ("Safari", "640 × 400").</param>
public sealed record CaptureTarget(CaptureScope Scope, string? DisplayId = null, CaptureRect? Area = null, string? WindowId = null, string? Name = null);

/// <summary>How a capture is taken.</summary>
/// <param name="ShowCursor">The pointer is in the picture.</param>
/// <param name="SystemAudio">A recording carries what the computer plays.</param>
/// <param name="Microphone">A recording carries the microphone.</param>
public sealed record CaptureSettings(bool ShowCursor, bool SystemAudio, bool Microphone);

/// <summary>What was done with a pick held on screen for a screenshot.</summary>
public enum CaptureConfirm
{
    /// <summary>Clicked: take it.</summary>
    Take,
    /// <summary>Clicked somewhere else: pick again.</summary>
    Again,
    /// <summary>Esc, or a right click: no screenshot.</summary>
    Cancel
}

/// <summary>What the on-screen recording controls show.</summary>
public enum RecordingControlsState
{
    /// <summary>Picked, waiting for Record (or Cancel).</summary>
    Ready,
    /// <summary>Record was pressed; the delay before it starts.</summary>
    CountingDown,
    /// <summary>Recording: Stop, and the time.</summary>
    Recording,
    /// <summary>Stopped, the file being finished.</summary>
    Finishing
}

/// <summary>
/// The controls a recording is started and stopped with, on screen beside what's being recorded, which stays
/// outlined. They float over everything and leave the rest of the screen to be used while recording; they're
/// Notcho's own, so they aren't in the recording. Events come on the main thread.
/// </summary>
public interface IRecordingControls
{
    event EventHandler? StartPressed;

    event EventHandler? StopPressed;

    event EventHandler? CancelPressed;

    /// <param name="countdown">The seconds left, while <see cref="RecordingControlsState.CountingDown"/>.</param>
    void Show(RecordingControlsState state, int countdown = 0);

    /// <summary>Takes them, and the outline, off screen.</summary>
    void Close();
}

/// <summary>A recording under way, writing to its file.</summary>
public interface ICaptureRecording
{
    /// <summary>How long it has been recording.</summary>
    TimeSpan Elapsed { get; }

    /// <summary>Stops and finishes the file. Safe to call again, and after it ended on its own.</summary>
    Task StopAsync();

    /// <summary>
    /// It ended without being asked to (the system's own stop control, the window it was recording closing), with
    /// why when it's worth saying. Raised on any thread, once the file is finished.
    /// </summary>
    event EventHandler<string?>? Ended;
}

/// <summary>
/// The screen held still for an area screenshot, as macOS's own and the Snipping Tool do: a picture of every display
/// taken at one moment. While it's held, the head's area picking and the held pick show that picture rather than the
/// live screen, so a video, a menu or a tooltip stays where it was, and a screenshot or the text of an area is cut
/// from it. Disposing it lets the screen go, and frees the pictures.
/// </summary>
public interface IFrozenScreen : IDisposable;

/// <summary>
/// Screenshots and screen recordings for the Capture tab. A head registers one where it can capture, and the tab
/// only offers what <see cref="Supports"/> says; without one there is no Capture tab.
/// </summary>
public interface IScreenCapture
{
    /// <summary>Whether this kind of capture of this scope can be taken here.</summary>
    bool Supports(CaptureMode mode, CaptureScope scope);

    /// <summary>What can be chosen for this kind of capture besides its picture.</summary>
    CaptureExtras Extras(CaptureMode mode);

    /// <summary>A line on what this desktop leaves out, or how it asks what to capture; null when there's nothing to say.</summary>
    string? Note { get; }

    /// <summary>A window is picked by pointing at it on screen (<see cref="ChooseAsync"/>), not from <see cref="WindowsAsync"/>.</summary>
    bool ChoosesWindowsOnScreen { get; }

    /// <summary>The windows that can be captured, for a head that doesn't pick them on screen.</summary>
    Task<IReadOnlyList<CaptureWindow>> WindowsAsync() => Task.FromResult<IReadOnlyList<CaptureWindow>>([]);

    /// <summary>
    /// The window in front now, another app's (never Notcho's own), to take a screenshot of without pointing at it, as
    /// the Assistant's screenshot of "the window" is; null where there's none, or the head can't say.
    /// </summary>
    Task<CaptureWindow?> FrontWindowAsync() => Task.FromResult<CaptureWindow?>(null);

    /// <summary>Whether Notcho may see the screen, as of now.</summary>
    CapturePermission Permission { get; }

    /// <summary>Asks the system for it (once; after that, only Settings can change it). True when granted.</summary>
    Task<bool> RequestPermissionAsync();

    /// <summary>Where the permission is given, to say in the tab ("System Settings ▸ Privacy &amp; Security ▸ …"); null where there's none.</summary>
    string? PermissionSettingsName { get; }

    /// <summary>Opens that, or false where there's nothing to open.</summary>
    bool OpenPermissionSettings();

    /// <summary>The displays connected now, the primary first.</summary>
    IReadOnlyList<CaptureDisplay> Displays { get; }

    /// <summary>Where the system's own screenshots go (macOS's screencapture location), or null where it has no such setting.</summary>
    string? SystemFolder { get; }

    /// <summary>A recording's file extension, dot included (".mov", ".mp4").</summary>
    string MovieExtension { get; }

    /// <summary>
    /// Lets the user pick what to capture: drag out an area, point at a window. Null when they cancelled (Esc). A
    /// head whose system asks during the capture itself returns a target without asking anything.
    /// </summary>
    /// <param name="displayId">The display a whole screen is wanted from; null for the primary.</param>
    Task<CaptureTarget?> ChooseAsync(CaptureScope scope, string? displayId, CancellationToken cancellationToken);

    /// <summary>
    /// Holds a pick on screen, lit, until it's clicked to take it (or somewhere else to pick again, or Esc). A head
    /// with no such step takes it at once.
    /// </summary>
    Task<CaptureConfirm> ConfirmAsync(CaptureTarget target, CancellationToken cancellationToken) => Task.FromResult(CaptureConfirm.Take);

    /// <summary>
    /// Outlines the pick and shows Record and Stop beside it (see <see cref="IRecordingControls"/>); null on a head
    /// without them, where a recording starts once it's picked and stops from the tab or the notch.
    /// </summary>
    IRecordingControls? ShowRecordingControls(CaptureTarget target) => null;

    /// <summary>Takes a screenshot of the target as a PNG at <paramref name="path"/>, leaving Notcho's own windows out where the system allows.</summary>
    Task ScreenshotAsync(CaptureTarget target, CaptureSettings settings, string path, CancellationToken cancellationToken);

    /// <summary>Starts recording the target into a movie at <paramref name="path"/> (its extension is <see cref="MovieExtension"/>).</summary>
    Task<ICaptureRecording> RecordAsync(CaptureTarget target, CaptureSettings settings, string path, CancellationToken cancellationToken);

    /// <summary>A small PNG of a capture (a movie's first frame), or null to leave it to Notcho, which reads pictures itself.</summary>
    Task<byte[]?> ThumbnailAsync(string path) => Task.FromResult<byte[]?>(null);

    /// <summary>
    /// The text in a picture of the target, taken in memory and never saved, in reading order with a line break between
    /// lines; empty when there's none. Only where <see cref="Supports"/> says so for <see cref="CaptureMode.Text"/>.
    /// </summary>
    Task<string> RecogniseTextAsync(CaptureTarget target, CancellationToken cancellationToken) => throw new NotSupportedException();

    /// <summary>
    /// The head can read the text in a picture that's already a file (<see cref="RecogniseFileTextAsync"/>), not only on
    /// the screen: a page photographed on a phone. False where it has no text recogniser.
    /// </summary>
    bool ReadsFileText => false;

    /// <summary>
    /// The text in a picture file (JPEG or PNG), with the same recogniser and in the same reading order as
    /// <see cref="RecogniseTextAsync"/>; empty when there's none. Only where <see cref="ReadsFileText"/> says so.
    /// </summary>
    Task<string> RecogniseFileTextAsync(string path, CancellationToken cancellationToken) => throw new NotSupportedException();

    /// <summary>The head can hold the screen still while an area is picked (<see cref="FreezeAsync"/>).</summary>
    bool CanFreeze => false;

    /// <summary>
    /// Takes a picture of every display now, at its own pixels and without Notcho's windows, and holds it (see
    /// <see cref="IFrozenScreen"/>) until the handle is disposed. Null on a head that can't, where the area is picked
    /// on the live screen as before. One at a time: a capture is.
    /// </summary>
    /// <param name="settings">Only <see cref="CaptureSettings.ShowCursor"/> counts: the pointer is in the picture, where it was.</param>
    Task<IFrozenScreen?> FreezeAsync(CaptureSettings settings, CancellationToken cancellationToken) => Task.FromResult<IFrozenScreen?>(null);

    /// <summary>The head has a colour picker (<see cref="PickColourAsync"/>).</summary>
    bool CanPickColour => false;

    /// <summary>
    /// A colour picked off any display: an overlay over every display shows a magnified loupe of the pixels round the
    /// pointer and the colour's value, a click picks the one under it and Esc (or a right click) calls it off (null).
    /// </summary>
    Task<ScreenColour?> PickColourAsync(CancellationToken cancellationToken) => Task.FromResult<ScreenColour?>(null);
}

namespace Notcho.Platform;

/// <summary>A display a slide show can go on.</summary>
/// <param name="Id">Spelt as the notch and the plate spell a display's id, so it can be remembered.</param>
/// <param name="Frame">In points from the top left of the primary display, y down.</param>
public sealed record ShowDisplay(string Id, string Name, bool IsBuiltIn, Rect Frame);

/// <summary>What a slide show's window is for.</summary>
public enum ShowWindowRole
{
    /// <summary>The slides, for the room: covering a display, above the menu bar and Dock, or in a window of its own.</summary>
    Audience,

    /// <summary>The presenter's own view: notes, next slide, timer and controls.</summary>
    Presenter,

    /// <summary>
    /// The audience view's invite: its code and address covering a display, with or without a show. Above a show's slides
    /// (it takes their place on that display while it's up), and its keys are its own (<see cref="IShowWindows.BeginInvite"/>).
    /// </summary>
    Invite,

    /// <summary>
    /// The teleprompter screen: the script large, covering a display (flipped for a teleprompter's glass when asked),
    /// with keys of its own (<see cref="IShowWindows.BeginPrompter"/>).
    /// </summary>
    Prompter
}

/// <summary>
/// The windows of Notcho's own slide show (the Presentation chip's), shaped once they have their native window: the
/// audience window full screen on a chosen display without a Space of its own, or in an ordinary window to share in a
/// call; the presenter window beside it. Optional: a head without one doesn't offer the show (macOS has one for now).
/// </summary>
/// <remarks>Called on the main thread. Points from the top left of the primary display, y down.</remarks>
public interface IShowWindows
{
    /// <summary>The connected displays, the primary first.</summary>
    IReadOnlyList<ShowDisplay> Displays { get; }

    /// <summary>A display came, went, or moved.</summary>
    event EventHandler? DisplaysChanged;

    /// <summary>Makes a window a show window, once it has its native window.</summary>
    void Configure(Window window, ShowWindowRole role);

    /// <summary>Covers the display with the window, above the menu bar and the Dock.</summary>
    void FullScreen(Window window, string displayId);

    /// <summary>An ordinary window of this size, centred on the display (the primary one for null), to share or move.</summary>
    void Windowed(Window window, string? displayId, Size size);

    /// <summary>Brings the window to the front with the keyboard.</summary>
    void Present(Window window);

    /// <summary>
    /// For as long as the show runs: keys pressed in a show window go to <paramref name="key"/> first ("Right", "Left",
    /// "Up", "Down", "Space", "PageDown", "PageUp", "Home", "End", "Return", "Escape", "Backspace", or the character
    /// typed, lower case), which says whether it used them; the display doesn't sleep. Dispose to stop.
    /// </summary>
    IDisposable BeginShow(Func<string, bool> key);

    /// <summary>
    /// For as long as invite windows (<see cref="ShowWindowRole.Invite"/>) are up: keys pressed in one go to
    /// <paramref name="key"/>, named as <see cref="BeginShow"/> names them (Esc puts the invite away), and never to the
    /// show. A head that can't says so by leaving this as it is: its invite is put away from the notch, the Deck or the
    /// phone. Dispose to stop.
    /// </summary>
    IDisposable BeginInvite(Func<string, bool> key) => NoKeys.Instance;

    /// <summary>
    /// For as long as the teleprompter screen (<see cref="ShowWindowRole.Prompter"/>) is up: keys pressed in it go to
    /// <paramref name="key"/>, named as <see cref="IPlatformUi.TrackKeys"/> names them (with "Shift+" and "Primary+"
    /// before them), which says whether it used them. A head that can't leaves this as it is, and the screen is driven
    /// from the notch. Dispose to stop.
    /// </summary>
    IDisposable BeginPrompter(Func<string, bool> key) => NoKeys.Instance;

    /// <summary>What <see cref="BeginInvite"/> gives back where keys can't be had: nothing to stop.</summary>
    private sealed class NoKeys : IDisposable
    {
        public static readonly NoKeys Instance = new();

        public void Dispose()
        {
        }
    }
}

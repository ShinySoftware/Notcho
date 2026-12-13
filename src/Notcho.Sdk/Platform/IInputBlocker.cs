namespace Notcho.Platform;

/// <summary>
/// What a clean blocks while the computer is wiped. Stored by name in the deck's keys, so a mode is never renamed.
/// </summary>
public enum CleanMode
{
    /// <summary>Every key the system lets an app catch; the screen and the pointer work as usual.</summary>
    Keyboard,
    /// <summary>Every key, and every display black, so smudges show; the pointer still moves.</summary>
    Screen,
    /// <summary>Every key, every display black, and the mouse and trackpad too: clicks, moves, scrolling and gestures.</summary>
    Everything
}

/// <summary>The rules of each mode, in one place, so both heads and the tab agree on what a mode does.</summary>
public static class CleanModes
{
    /// <summary>The modes in the order the tab offers them.</summary>
    public static readonly IReadOnlyList<CleanMode> All = [CleanMode.Keyboard, CleanMode.Screen, CleanMode.Everything];

    /// <summary>Every display goes black, with only a faint countdown in the middle.</summary>
    public static bool BlacksOut(this CleanMode mode) => mode != CleanMode.Keyboard;

    /// <summary>The mouse and trackpad are blocked as well as the keys.</summary>
    public static bool BlocksPointer(this CleanMode mode) => mode == CleanMode.Everything;

    /// <summary>
    /// The small indicator at the top of the screen with its Finish button: only while the screen can be seen and the
    /// pointer works, so it can be clicked.
    /// </summary>
    public static bool HasFinishButton(this CleanMode mode) => mode == CleanMode.Keyboard;
}

/// <summary>A key the blocker swallowed, as far as finishing early cares: Esc going down or up, or anything else.</summary>
public enum CleanKey
{
    EscapeDown,
    EscapeUp,
    /// <summary>Any other key pressed (a modifier, a media key too): Esc held with it isn't a hold to finish.</summary>
    Other
}

/// <summary>
/// What the blocker's overlay shows: the time left, a title (the indicator's, in Keyboard mode), how to finish, the
/// Finish button's text, and how far a hold of Esc has got (0 to 1). The chip's strings, so the heads have none.
/// </summary>
public sealed record CleanFace(string Time, string Title, string Hint, string Finish, double Hold);

/// <summary>
/// Blocks the keyboard (and in <see cref="CleanMode.Everything"/>, the mouse and trackpad) so the computer can be wiped,
/// and shows the overlay a mode asks for: every display black, or a small indicator at the top of the screen. One per
/// head that can (macOS: an event tap, which needs Accessibility; Windows: low-level hooks). Linux has none.
/// </summary>
/// <remarks>
/// The head keeps its own hard limit (<see cref="Start"/>'s <c>limit</c>) on its own thread, so input comes back even if
/// Notcho's main thread stops answering: a clean can never leave the computer stuck. Every key it swallows is still
/// reported (<see cref="Key"/>), so the chip can tell a hold of Esc.
/// </remarks>
public interface IInputBlocker
{
    /// <summary>The system lets Notcho block input now. Always true where there's nothing to allow.</summary>
    bool IsTrusted { get; }

    /// <summary>Asks for what <see cref="IsTrusted"/> needs: the system's prompt, and its settings opened where it's allowed.</summary>
    void RequestTrust();

    /// <summary>
    /// Starts blocking as the mode says, with its overlay showing the face. False when it can't (not allowed, or the
    /// system refused): nothing is left blocked then. On the main thread.
    /// </summary>
    /// <param name="limit">However the chip is getting on, the head stops blocking by itself once this much time has passed.</param>
    bool Start(CleanMode mode, CleanFace face, TimeSpan limit);

    /// <summary>The overlay shows this face from now: the time left, a hold of Esc filling. On the main thread.</summary>
    void Show(CleanFace face);

    /// <summary>Stops blocking and takes the overlay away. Safe to call when nothing is running. On the main thread.</summary>
    void Stop();

    /// <summary>A key went down or up while blocked (swallowed all the same). On any thread.</summary>
    event EventHandler<CleanKey>? Key;

    /// <summary>The indicator's Finish button was clicked. On any thread.</summary>
    event EventHandler? FinishPressed;

    /// <summary>The head stopped blocking by itself: its limit passed, or the system took the tap or hook away. On any thread.</summary>
    event EventHandler? Ended;
}

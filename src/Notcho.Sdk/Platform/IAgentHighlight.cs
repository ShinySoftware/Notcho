namespace Notcho.Platform;

/// <summary>What the Assistant is doing on the screen, which the highlight's border and pill show.</summary>
public enum HighlightState
{
    /// <summary>Only reading so far (looking, pointing, marking): a thin, dimmed border.</summary>
    Looking,
    /// <summary>Acting in the app: the full glow.</summary>
    Acting,
    /// <summary>Waiting for the person to answer: the border in the confirm colour.</summary>
    Waiting,
    /// <summary>Held while the person uses the mouse or keyboard: grey.</summary>
    Paused
}

/// <summary>What the highlight goes round.</summary>
/// <param name="Frame">In the desktop's points, as <see cref="ScreenDisplay.Frame"/> is measured.</param>
/// <param name="IsWindow">A window, with its rounded corners, rather than a whole display.</param>
public sealed record HighlightTarget(CaptureRect Frame, bool IsWindow);

/// <summary>
/// The sign that the Assistant is working on the screen: a coloured border round the window it's working in (or the
/// display), with a pill along the top saying what it's doing and a Stop button, from its first look until the turn
/// ends, so nobody wonders whether Notcho is driving. Over everything, never focused, every click going through the
/// border; the pill alone takes clicks, and never the keyboard. Left out of screen shares and of the Assistant's own
/// pictures of the screen, as the edge light is. On macOS and Windows; none under Wayland, where no app can keep a
/// window over the others.
/// </summary>
public interface IAgentHighlight
{
    /// <summary>
    /// Shows the border round <paramref name="target"/> and the pill over its top, or moves and restyles them while
    /// they're up. <paramref name="caption"/> is what it's doing in a few words; <paramref name="stop"/> the button's word,
    /// in Notcho's language. Any thread.
    /// </summary>
    /// <remarks>
    /// With <paramref name="go"/>, the pill has a second button after Stop, which raises <see cref="GoPressed"/>: the
    /// confirmation's Now, while Stop reads Cancel.
    /// </remarks>
    void Show(HighlightTarget target, HighlightState state, Color colour, string caption, string stop, string? go = null);

    /// <summary>Takes the border and the pill away. Any thread.</summary>
    void Hide();

    /// <summary>Stop on the pill was pressed: the person wants the Assistant to stop. On any thread.</summary>
    event EventHandler? StopPressed;

    /// <summary>The pill's second button (<c>go</c> in <see cref="Show"/>) was pressed. On any thread.</summary>
    event EventHandler? GoPressed;
}

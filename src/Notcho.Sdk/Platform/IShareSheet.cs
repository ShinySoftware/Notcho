namespace Notcho.Platform;

/// <summary>
/// The system's share sheet, for text: Messages, Mail, AirDrop, Notes and whatever else the system offers, so something
/// meant to be sent (an invitation) goes straight to where it's sent rather than through the clipboard. A head without
/// one (Linux) has none, and the feature hides its share button.
/// </summary>
public interface IShareSheet
{
    /// <summary>
    /// The sheet's choices are showing (macOS: the menu of where to share), so the panel it was opened from stays open
    /// under it. False where the system's own window takes over at once (Windows).
    /// </summary>
    bool IsOpen { get; }

    /// <summary><see cref="IsOpen"/> changed: a panel held open for the sheet may close again.</summary>
    event EventHandler? OpenChanged;

    /// <summary>
    /// Offers <paramref name="text"/> to share, the sheet shown by <paramref name="anchor"/> (the button pressed).
    /// <paramref name="subject"/> is the title where one is asked for: Mail's subject, the share UI's heading.
    /// </summary>
    void ShareText(View anchor, string subject, string text);
}

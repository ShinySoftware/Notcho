namespace Notcho.Platform;

/// <summary>
/// The system's own way of silencing notifications: macOS's Focus, GNOME's Do Not Disturb. The real setting, the one a
/// person would change by hand, so anything that turns it on must put it back. One per head that can set it; a head
/// without one registers none, and whatever offers it hides the option. Features don't call this directly: they hold
/// Focus through <see cref="Notcho.Services.FocusModeService"/>, so two of them at once never turn it off under each other.
/// </summary>
public interface IFocusMode
{
    /// <summary>What silencing notifications is called here, or <see cref="DesktopFocus.None"/> where it can't be set now.</summary>
    DesktopFocus Kind { get; }

    /// <summary>Focus is on now, read from the system; null where the system doesn't say (macOS).</summary>
    bool? IsOn { get; }

    /// <summary>
    /// The shortcuts turning Focus on and off needs that aren't made yet, by name (macOS, where only a Shortcuts shortcut
    /// can set a Focus). Empty when there's nothing to set up. Asks the system: not every second.
    /// </summary>
    IReadOnlyList<string> ShortcutsMissing { get; }

    /// <summary>Opens Shortcuts on a new shortcut with this name, to add its Set Focus action to.</summary>
    void MakeShortcut(string name);

    /// <summary>
    /// Turns Focus on or off. Can take a few seconds (a shortcut runs), so not on the main thread. Throws with a sentence
    /// to show when the system won't.
    /// </summary>
    void Set(bool on);
}

/// <summary>What the system calls silencing notifications, where Notcho can turn it on.</summary>
public enum DesktopFocus
{
    None,

    /// <summary>macOS's Focus, turned on and off by the user's own shortcuts.</summary>
    Focus,

    /// <summary>GNOME's Do Not Disturb.</summary>
    DoNotDisturb
}

using Notcho.Services;

namespace Notcho.Platform;

/// <summary>
/// The desktop's own settings a presentation changes: the icons on the desktop, the Dock (taskbar, panel),
/// light or dark mode, and Focus (Do Not Disturb).
/// Each is the system's real setting, the one a person would change by hand. One per head; on the main thread.
/// </summary>
public interface IPresentationDesktop
{
    bool CanHideIcons { get; }

    bool CanHideDock { get; }

    /// <summary>What this system calls its dock: "Dock", "taskbar", "dock".</summary>
    string DockName { get; }

    /// <summary>The desktop's icons are hidden now. Read from the system.</summary>
    bool IconsHidden { get; }

    /// <summary>The dock hides itself now. Read from the system.</summary>
    bool DockHidden { get; }

    void SetIconsHidden(bool hidden);

    void SetDockHidden(bool hidden);

    /// <summary>Light or dark mode can be read and set here.</summary>
    bool CanSetAppearance { get; }

    /// <summary>The desktop's appearance now, read from the system; null when it can't be read.</summary>
    DesktopAppearance? Appearance { get; }

    /// <summary>
    /// Sets the desktop's appearance (<see cref="DesktopAppearance.Auto"/> only where the system has it).
    /// Throws with a sentence to show when the system won't, such as a permission it needs.
    /// </summary>
    void SetAppearance(DesktopAppearance appearance);

    /// <summary>What silencing notifications is called here, or <see cref="DesktopFocus.None"/> where it can't be set.</summary>
    DesktopFocus FocusKind { get; }

    /// <summary>Focus is on now, read from the system; null where the system doesn't say (macOS).</summary>
    bool? FocusOn { get; }

    /// <summary>
    /// The shortcuts turning Focus on and off needs that aren't made yet, by name (macOS, where only a Shortcuts
    /// shortcut can set a Focus). Empty when there's nothing to set up. Asks the system: not every second.
    /// </summary>
    IReadOnlyList<string> FocusShortcutsMissing { get; }

    /// <summary>Opens Shortcuts on a new shortcut with this name, to add its Set Focus action to.</summary>
    void MakeFocusShortcut(string name);

    /// <summary>
    /// Turns Focus on or off. Can take a few seconds (a shortcut runs), so not on the main thread. Throws with a
    /// sentence to show when the system won't.
    /// </summary>
    void SetFocus(bool on);
}

/// <summary>Light or dark for the whole desktop, as the system's own appearance setting has it.</summary>
public enum DesktopAppearance
{
    Light,
    Dark,

    /// <summary>macOS's Auto: light by day and dark by night. Never asked for; only ever put back.</summary>
    Auto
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

using Notcho.Services;

namespace Notcho.Platform;

/// <summary>
/// The desktop's own settings a presentation changes: the icons on the desktop, the Dock (taskbar, panel) and
/// light or dark mode. Focus (Do Not Disturb) is <see cref="IFocusMode"/>, which other features share.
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
}

/// <summary>Light or dark for the whole desktop, as the system's own appearance setting has it.</summary>
public enum DesktopAppearance
{
    Light,
    Dark,

    /// <summary>macOS's Auto: light by day and dark by night. Never asked for; only ever put back.</summary>
    Auto
}

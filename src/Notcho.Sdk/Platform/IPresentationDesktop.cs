using Notcho.Services;

namespace Notcho.Platform;

/// <summary>
/// The desktop's own settings a presentation changes: the icons on the desktop and the Dock (taskbar, panel). Light or
/// dark mode is <see cref="IDesktopAppearance"/> and Focus (Do Not Disturb) is <see cref="IFocusMode"/>, which other
/// features share.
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
}

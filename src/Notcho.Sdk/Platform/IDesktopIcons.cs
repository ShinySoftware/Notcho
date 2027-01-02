namespace Notcho.Platform;

/// <summary>The menu bar's own icons a reading is shown over. Stored by name nowhere: only ever found on screen.</summary>
public enum MenuBarIconKind
{
    Battery,
    Sound,
    Clock,
    WiFi,
    NowPlaying
}

/// <summary>One of the system's menu bar icons and where it is, in the displays' points from the primary's top left.</summary>
public sealed record MenuBarIcon(MenuBarIconKind Kind, Rect Frame);

/// <summary>An app's icon in the Dock and where it is, in the same points.</summary>
/// <param name="AppPath">Where the app is on disk, which tells it from another of the same name; null for what isn't an app.</param>
public sealed record DockIcon(string Title, string? AppPath, Rect Frame, bool IsRunning);

/// <summary>One of an app's windows, minimised to the Dock or not. <see cref="Handle"/> is the head's own, to bring it forward.</summary>
public sealed record DockWindow(string Title, bool IsMinimized)
{
    public object? Handle { get; init; }
}

/// <summary>
/// The system's own icons on the desktop, found through Accessibility (a Mac's alone: <c>MacDesktopIcons</c>): the menu
/// bar's battery, sound, clock, Wi-Fi and Now Playing, and the Dock's apps, with an app's windows and a way to bring one
/// forward or to hand it files; and the folder a file manager's window under the pointer shows. Windows' taskbar shows an
/// app's windows itself, so Windows' (<c>WindowsDesktopIcons</c>) has only the folder; Linux's docks and file managers are
/// the desktop's own, so it has none (Reasons in AGENTS.md).
/// </summary>
public interface IDesktopIcons
{
    /// <summary>Accessibility is allowed (the same switch Snap and the menu bar need).</summary>
    bool IsTrusted { get; }

    /// <summary>The menu bar's icons and the Dock are read here, so Settings offers resting on them; a head without them has the folders alone.</summary>
    bool HasMenuBarAndDock => true;

    /// <summary>Asks for Accessibility, and opens where it's allowed.</summary>
    void RequestTrust();

    /// <summary>The menu bar icons it can read over, on every display's menu bar.</summary>
    IReadOnlyList<MenuBarIcon> MenuBarIcons();

    /// <summary>The Dock's apps, in its order; none while the Dock is hidden away.</summary>
    IReadOnlyList<DockIcon> DockIcons();

    /// <summary>An app's windows, the minimised ones too; none when it isn't running.</summary>
    IReadOnlyList<DockWindow> WindowsOf(DockIcon icon);

    /// <summary>Brings one of its windows forward, out of the Dock if minimised, and its app with it.</summary>
    void Bring(DockIcon icon, DockWindow window);

    /// <summary>Opens files with the app, as a drop on its icon does.</summary>
    void OpenFiles(DockIcon icon, IReadOnlyList<string> paths);

    /// <summary>
    /// The folder a file manager's window under the pointer shows (the Desktop's, over the desktop itself); null over
    /// anything else. Asked only as a drag rests, as it may ask the file manager.
    /// </summary>
    string? FolderAt(Point pointer) => null;
}

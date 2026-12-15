using Shiny;
using Notcho.Platform;

namespace Notcho.Linux;

/// <summary>
/// Locks the session as the desktop's own Lock does. First <c>loginctl lock-session</c>, which asks systemd-logind to
/// send this session its Lock signal, which GNOME, KDE, Cinnamon and XFCE's screen lockers all answer; then, without
/// logind, <c>xdg-screensaver lock</c>, which asks whichever screen saver the desktop runs over D-Bus or its own tool.
/// Neither needs a permission. Without either tool, the key is hidden.
/// </summary>
[Singleton]
sealed class LinuxScreenLock : IScreenLock
{
    // Whether the tools are installed doesn't change while Notcho runs, and the deck asks whether its keys can run
    // every second: looked up once.
    readonly Lazy<bool> loginctl = new(() => OnPath("loginctl"));
    readonly Lazy<bool> xdgScreensaver = new(() => OnPath("xdg-screensaver"));

    public bool IsSupported => this.loginctl.Value || this.xdgScreensaver.Value;

    public bool Lock()
    {
        // An empty answer is still a success: both print nothing when they've done it.
        if (this.loginctl.Value && Command.Read("loginctl", "lock-session") != null)
            return true;
        return this.xdgScreensaver.Value && Command.Read("xdg-screensaver", "lock") != null;
    }

    /// <summary>A tool of this name is in one of PATH's folders.</summary>
    static bool OnPath(string tool)
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? "/usr/bin:/bin";
        return path.Split(':', StringSplitOptions.RemoveEmptyEntries).Any(folder => File.Exists(Path.Combine(folder, tool)));
    }
}

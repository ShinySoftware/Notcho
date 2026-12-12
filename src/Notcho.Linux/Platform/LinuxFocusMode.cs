using Shiny;
using Notcho.Platform;

namespace Notcho.Linux;

/// <summary>
/// GNOME's Do Not Disturb, which is its notification banners turned off: read and set with <c>gsettings</c>, so unlike
/// macOS it can say whether it's on, and a Do Not Disturb the person turned on is never touched. Offered only where the
/// setting is there (GNOME and desktops built on it).
/// </summary>
[Singleton]
sealed class LinuxFocusMode : IFocusMode
{
    const string NotificationsSchema = "org.gnome.desktop.notifications";

    // Whether the desktop has the setting doesn't change while Notcho runs, and finding out runs a tool: asked once.
    readonly Lazy<bool> banners = new(() => Banners() != null);
    readonly LinuxFocusModeLocalized l;

    public LinuxFocusMode(Notcho.Linux.LinuxFocusModeLocalized l) => this.l = l;

    public DesktopFocus Kind => this.banners.Value ? DesktopFocus.DoNotDisturb : DesktopFocus.None;

    // Do Not Disturb is the banners turned off.
    public bool? IsOn => Banners() is { } shown ? shown == "false" : null;

    public IReadOnlyList<string> ShortcutsMissing => [];

    public void MakeShortcut(string name)
    {
    }

    public void Set(bool on)
    {
        if (Command.Read("gsettings", "set", NotificationsSchema, "show-banners", on ? "false" : "true") == null)
            throw new InvalidOperationException(this.l.DoNotDisturbNotChanged);
    }

    static string? Banners() => Command.Read("gsettings", "get", NotificationsSchema, "show-banners")?.Trim();
}

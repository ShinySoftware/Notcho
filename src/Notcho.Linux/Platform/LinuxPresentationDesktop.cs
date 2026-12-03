using Shiny;
using Notcho.Platform;

namespace Notcho.Linux;

/// <summary>
/// The desktop's icons and the dock, where the desktop has a setting for them: GNOME's desktop icons
/// extension (Ubuntu's) or XFCE's icon style, and Ubuntu Dock / Dash to Dock or XFCE's first panel. Anything
/// else (KDE's panels, Cinnamon) isn't offered.
/// </summary>
[Singleton]
sealed class LinuxPresentationDesktop : IPresentationDesktop
{
    static readonly string[] IconExtensions = ["ding@rastersoft.com", "gtk4-ding@smedius.gitlab.com"];
    const string DockSchema = "org.gnome.shell.extensions.dash-to-dock";
    const string XfceIcons = "/desktop-icons/style";
    const string XfcePanel = "/panels/panel-1/autohide-behavior";

    // What this desktop has doesn't change while Notcho runs, and finding out runs tools: asked once. The
    // deck asks whether its keys can run every second.
    readonly Lazy<string?> iconExtension = new(IconExtension);
    readonly Lazy<bool> dashToDock = new(HasDashToDock);
    readonly Lazy<bool> xfceDesktop = new(() => Xfconf("xfce4-desktop", XfceIcons) != null);
    readonly Lazy<bool> xfcePanel = new(() => Xfconf("xfce4-panel", XfcePanel) != null);

    /// <summary>XFCE's icon style before Notcho hid them (0 is none), to put back.</summary>
    string xfceStyle = "2";

    public bool CanHideIcons => this.iconExtension.Value != null || this.xfceDesktop.Value;

    public bool CanHideDock => this.dashToDock.Value || this.xfcePanel.Value;

    public string DockName => this.dashToDock.Value ? "dock" : "panel";

    public bool IconsHidden
    {
        get
        {
            if (this.iconExtension.Value is { } extension)
                return !(Command.Read("gnome-extensions", "list", "--enabled") ?? "").Split('\n').Contains(extension);
            return Xfconf("xfce4-desktop", XfceIcons) == "0";
        }
    }

    public bool DockHidden => this.dashToDock.Value
        ? Command.Read("gsettings", "get", DockSchema, "dock-fixed")?.Trim() == "false" && Command.Read("gsettings", "get", DockSchema, "autohide")?.Trim() == "true"
        : Xfconf("xfce4-panel", XfcePanel) == "2";

    public void SetIconsHidden(bool hidden)
    {
        if (this.iconExtension.Value is { } extension)
        {
            Require(Command.Read("gnome-extensions", hidden ? "disable" : "enable", extension), "the desktop icons extension");
            return;
        }

        if (hidden)
            this.xfceStyle = Xfconf("xfce4-desktop", XfceIcons) is { } style && style != "0" ? style : "2";
        Require(Command.Read("xfconf-query", "-c", "xfce4-desktop", "-p", XfceIcons, "-s", hidden ? "0" : this.xfceStyle), "XFCE's desktop");
    }

    public void SetDockHidden(bool hidden)
    {
        if (this.dashToDock.Value)
        {
            // A fixed dock ignores auto-hide; unfixed, it slides away until the pointer reaches the edge.
            Require(Command.Read("gsettings", "set", DockSchema, "autohide", hidden ? "true" : "false"), "the dock");
            Require(Command.Read("gsettings", "set", DockSchema, "dock-fixed", hidden ? "false" : "true"), "the dock");
            return;
        }
        Require(Command.Read("xfconf-query", "-c", "xfce4-panel", "-p", XfcePanel, "-s", hidden ? "2" : "0"), "XFCE's panel");
    }

    static string? IconExtension()
    {
        var installed = Command.Read("gnome-extensions", "list");
        if (installed == null)
            return null;
        var names = installed.Split('\n', StringSplitOptions.TrimEntries);
        return IconExtensions.FirstOrDefault(names.Contains);
    }

    static bool HasDashToDock() => Command.Read("gsettings", "get", DockSchema, "dock-fixed") != null;

    static string? Xfconf(string channel, string property) => Command.Read("xfconf-query", "-c", channel, "-p", property)?.Trim();

    static void Require(string? output, string what)
    {
        if (output == null)
            throw new InvalidOperationException($"Couldn't change {what}.");
    }
}

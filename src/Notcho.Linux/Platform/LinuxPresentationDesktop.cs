using Shiny;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Linux;

/// <summary>
/// The desktop's icons and the dock, where the desktop has a setting for them: GNOME's desktop icons
/// extension (Ubuntu's) or XFCE's icon style, and Ubuntu Dock / Dash to Dock or XFCE's first panel. Anything
/// else (KDE's panels, Cinnamon) isn't offered. Light and dark mode is GNOME's <c>color-scheme</c> (GNOME 42
/// and later, and desktops built on it), with the GTK theme's dark variant alongside where it has one, so
/// GTK 3 apps follow too. Do Not Disturb is GNOME's notification banners turned off.
/// </summary>
[Singleton]
sealed class LinuxPresentationDesktop : IPresentationDesktop
{
    static readonly string[] IconExtensions = ["ding@rastersoft.com", "gtk4-ding@smedius.gitlab.com"];
    const string DockSchema = "org.gnome.shell.extensions.dash-to-dock";
    const string InterfaceSchema = "org.gnome.desktop.interface";
    const string NotificationsSchema = "org.gnome.desktop.notifications";
    const string XfceIcons = "/desktop-icons/style";
    const string XfcePanel = "/panels/panel-1/autohide-behavior";

    // What this desktop has doesn't change while Notcho runs, and finding out runs tools: asked once. The
    // deck asks whether its keys can run every second.
    readonly Lazy<string?> iconExtension = new(IconExtension);
    readonly Lazy<bool> dashToDock = new(HasDashToDock);
    readonly Lazy<bool> xfceDesktop = new(() => Xfconf("xfce4-desktop", XfceIcons) != null);
    readonly Lazy<bool> xfcePanel = new(() => Xfconf("xfce4-panel", XfcePanel) != null);
    readonly Lazy<bool> colorScheme = new(() => Gsettings("color-scheme") != null);
    readonly Lazy<bool> banners = new(() => Banners() != null);
    readonly LinuxPresentationDesktopLocalized l;

    public LinuxPresentationDesktop(Notcho.Linux.LinuxPresentationDesktopLocalized l) => this.l = l;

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
            Require(Command.Read("gnome-extensions", hidden ? "disable" : "enable", extension), this.l.IconsExtensionNotChanged);
            return;
        }

        if (hidden)
            this.xfceStyle = Xfconf("xfce4-desktop", XfceIcons) is { } style && style != "0" ? style : "2";
        Require(Command.Read("xfconf-query", "-c", "xfce4-desktop", "-p", XfceIcons, "-s", hidden ? "0" : this.xfceStyle), this.l.XfceDesktopNotChanged);
    }

    public void SetDockHidden(bool hidden)
    {
        if (this.dashToDock.Value)
        {
            // A fixed dock ignores auto-hide; unfixed, it slides away until the pointer reaches the edge.
            Require(Command.Read("gsettings", "set", DockSchema, "autohide", hidden ? "true" : "false"), this.l.DockNotChanged);
            Require(Command.Read("gsettings", "set", DockSchema, "dock-fixed", hidden ? "false" : "true"), this.l.DockNotChanged);
            return;
        }
        Require(Command.Read("xfconf-query", "-c", "xfce4-panel", "-p", XfcePanel, "-s", hidden ? "2" : "0"), this.l.XfcePanelNotChanged);
    }

    public bool CanSetAppearance => this.colorScheme.Value;

    public DesktopAppearance? Appearance => Gsettings("color-scheme") is { } scheme
        ? scheme == "prefer-dark" ? DesktopAppearance.Dark : DesktopAppearance.Light
        : null;

    public void SetAppearance(DesktopAppearance appearance)
    {
        var dark = appearance == DesktopAppearance.Dark;
        Require(Command.Read("gsettings", "set", InterfaceSchema, "color-scheme", dark ? "prefer-dark" : "default"), this.l.ColourSchemeNotChanged);

        // GTK 3 apps read the theme's name: Adwaita and Adwaita-dark, Yaru and Yaru-dark. Only a theme that
        // has a dark twin installed is swapped, and swapping back only takes the suffix off.
        if (Gsettings("gtk-theme") is not { Length: > 0 } theme)
            return;
        var isDark = theme.EndsWith("-dark", StringComparison.OrdinalIgnoreCase);
        var wanted = dark ? (isDark ? theme : theme + "-dark") : (isDark ? theme[..^5] : theme);
        if (wanted != theme && ThemeInstalled(wanted))
            Command.Read("gsettings", "set", InterfaceSchema, "gtk-theme", wanted);
    }

    public DesktopFocus FocusKind => this.banners.Value ? DesktopFocus.DoNotDisturb : DesktopFocus.None;

    // Do Not Disturb is the banners turned off.
    public bool? FocusOn => Banners() is { } shown ? shown == "false" : null;

    public IReadOnlyList<string> FocusShortcutsMissing => [];

    public void MakeFocusShortcut(string name)
    {
    }

    public void SetFocus(bool on)
        => Require(Command.Read("gsettings", "set", NotificationsSchema, "show-banners", on ? "false" : "true"), this.l.DoNotDisturbNotChanged);

    static string? Banners() => Command.Read("gsettings", "get", NotificationsSchema, "show-banners")?.Trim();

    static string? Gsettings(string key) => Command.Read("gsettings", "get", InterfaceSchema, key)?.Trim().Trim('\'');

    static bool ThemeInstalled(string name)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] roots = ["/usr/share/themes", Path.Combine(home, ".themes"), Path.Combine(home, ".local/share/themes")];
        // Adwaita's dark variant is built into GTK 3, so it has no folder.
        return name.Equals("Adwaita-dark", StringComparison.OrdinalIgnoreCase) || roots.Any(r => Directory.Exists(Path.Combine(r, name)));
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

    static void Require(string? output, string failure)
    {
        if (output == null)
            throw new InvalidOperationException(failure);
    }
}

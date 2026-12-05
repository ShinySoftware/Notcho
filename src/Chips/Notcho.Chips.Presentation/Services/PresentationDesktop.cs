using Microsoft.Extensions.Logging;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// The desktop as presentation mode and its keys see it: the icons and the Dock (hidden by the mode, or a key, and shown
/// again by their records), the appearance and Focus. The system is asked what's hidden at most every few seconds: the
/// deck reads its keys' states every second while it's shown.
/// </summary>
[Singleton]
public sealed class PresentationDesktop
{
    static readonly TimeSpan ReadEvery = TimeSpan.FromSeconds(5);

    readonly IPresentationDesktop desktop;
    readonly DesktopSettings settings;
    readonly TimeProvider time;
    readonly ILogger<PresentationDesktop> logger;
    readonly PresentationServiceLocalized l;
    bool iconsHidden;
    bool dockHidden;
    DateTimeOffset readAt = DateTimeOffset.MinValue;

    public PresentationDesktop(IPresentationDesktop desktop, DesktopSettings settings, TimeProvider time, ILogger<PresentationDesktop> logger, Notcho.Services.PresentationServiceLocalized l)
    {
        this.desktop = desktop;
        this.settings = settings;
        this.time = time;
        this.logger = logger;
        this.l = l;
    }

    /// <summary>A key hid or showed the icons or the Dock.</summary>
    public event EventHandler? Changed;

    public IPresentationDesktop System => this.desktop;

    public bool CanHideIcons => this.desktop.CanHideIcons;

    public bool CanHideDock => this.desktop.CanHideDock;

    public bool CanSetAppearance => this.desktop.CanSetAppearance;

    /// <summary>What silencing notifications is called here; <see cref="DesktopFocus.None"/> where it can't be set.</summary>
    public DesktopFocus FocusKind => this.desktop.FocusKind;

    public bool CanSetFocus => this.FocusKind != DesktopFocus.None;

    /// <summary>The shortcuts Focus needs that aren't made yet (macOS); empty when it's ready.</summary>
    public IReadOnlyList<string> FocusShortcutsMissing => this.CanSetFocus ? this.desktop.FocusShortcutsMissing : [];

    /// <summary>Opens Shortcuts on a new shortcut with this name.</summary>
    public void MakeFocusShortcut(string name) => this.desktop.MakeFocusShortcut(name);

    /// <summary>"Dock", "taskbar" or "dock".</summary>
    public string DockName => this.desktop.DockName;

    /// <summary>The Dock, taskbar or panel with its article, in the language Notcho is shown in: "the Dock".</summary>
    public string DockPhrase => PresentationPlan.DockPhrase(this.DockName);

    /// <summary>The Dock, taskbar or panel on its own, for a key: "Dock".</summary>
    public string DockLabel => this.DockName switch
    {
        "taskbar" => this.l.Taskbar,
        "panel" => this.l.Panel,
        var name => Capitalised(name)
    };

    /// <summary>"Hide the Dock", "Hide the taskbar"…</summary>
    public string HideDockTitle => this.l.HideFormat(this.DockPhrase);

    /// <summary>"Dock hidden", "Taskbar hidden"…, for the card.</summary>
    public string DockHiddenText => this.DockName switch
    {
        "taskbar" => this.l.TaskbarHidden,
        "panel" => this.l.PanelHidden,
        var name => this.l.DockHiddenFormat(Capitalised(name))
    };

    public bool IconsHidden
    {
        get
        {
            this.ReadIfStale();
            return this.iconsHidden;
        }
    }

    public bool DockHidden
    {
        get
        {
            this.ReadIfStale();
            return this.dockHidden;
        }
    }

    /// <summary>Hides the desktop's icons, or shows them. Throws when the system won't.</summary>
    public void ToggleIcons()
    {
        this.ReadIfStale(force: true);
        this.SetIcons(!this.iconsHidden);
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Hides the Dock, or brings it back. Throws when the system won't.</summary>
    public void ToggleDock()
    {
        this.ReadIfStale(force: true);
        this.SetDock(!this.dockHidden);
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Hidden by Notcho: shown again later. Shown by Notcho: nothing left to put back.</summary>
    public void SetIcons(bool hidden)
    {
        this.desktop.SetIconsHidden(hidden);
        this.iconsHidden = hidden;
        this.settings.PresentRestoreIcons = hidden;
    }

    public void SetDock(bool hidden)
    {
        this.desktop.SetDockHidden(hidden);
        this.dockHidden = hidden;
        this.settings.PresentRestoreDock = hidden;
    }

    /// <summary>Icons and the Dock, by their leftover records: whatever Notcho hid, a key's change included.</summary>
    public void PutBackHidden()
    {
        if (this.settings.PresentRestoreIcons)
            this.Try("show the desktop's icons again", () => this.SetIcons(false));
        if (this.settings.PresentRestoreDock)
            this.Try($"bring the {this.DockName} back", () => this.SetDock(false));
    }

    public DesktopAppearance? ReadAppearance()
    {
        if (!this.desktop.CanSetAppearance)
            return null;
        try
        {
            return this.desktop.Appearance;
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Couldn't read the appearance");
            return null;
        }
    }

    /// <summary>Whether Focus is on; null where the system doesn't say, or reading it failed.</summary>
    public bool? ReadFocus()
    {
        try
        {
            return this.desktop.FocusOn;
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Couldn't read Focus");
            return null;
        }
    }

    public void ReadIfStale(bool force = false)
    {
        var now = this.time.GetUtcNow();
        if (!force && now - this.readAt < ReadEvery)
            return;
        this.readAt = now;
        try
        {
            this.iconsHidden = this.desktop.CanHideIcons && this.desktop.IconsHidden;
            this.dockHidden = this.desktop.CanHideDock && this.desktop.DockHidden;
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Couldn't read the desktop's settings");
        }
    }

    public bool Try(string what, Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Couldn't {What}", what);
            return false;
        }
    }

    static string Capitalised(string text) => text.Length == 0 ? text : Char.ToUpperInvariant(text[0]) + text[1..];
}

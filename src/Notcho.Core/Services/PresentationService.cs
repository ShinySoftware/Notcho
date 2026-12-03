using Microsoft.Extensions.Logging;
using Shiny;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// Presentation mode: the desktop's icons hidden, the Dock hidden and the screen kept on, with one switch or
/// each on its own - and every one of them put back the way it was.
/// </summary>
/// <remarks>
/// <para>
/// <b>Only what Notcho changed is put back, and only to what it was.</b> Icons the user had already hidden
/// stay hidden when the mode ends, and a Keep Awake session the user started keeps running.
/// </para>
/// <para>
/// <b>A quit doesn't strand the desktop.</b> What's still changed is written to settings, put back on the way
/// out, and put back the next time Notcho starts if it didn't get the chance (a crash, a forced quit).
/// </para>
/// <para>
/// The system is asked what's hidden at most every few seconds: the deck reads its keys' states every second
/// while it's shown.
/// </para>
/// </remarks>
[Singleton]
public sealed class PresentationService
{
    static readonly TimeSpan ReadEvery = TimeSpan.FromSeconds(5);

    readonly IPresentationDesktop desktop;
    readonly KeepAwakeService awake;
    readonly AppSettings settings;
    readonly TimeProvider time;
    readonly ILogger<PresentationService> logger;
    bool iconsHidden;
    bool dockHidden;
    DateTimeOffset readAt = DateTimeOffset.MinValue;
    /// <summary>The mode started the Keep Awake session running, so ending the mode may stop it.</summary>
    bool startedAwake;

    public PresentationService(IPresentationDesktop desktop, KeepAwakeService awake, AppSettings settings, TimeProvider time, ILogger<PresentationService> logger)
    {
        this.desktop = desktop;
        this.awake = awake;
        this.settings = settings;
        this.time = time;
        this.logger = logger;
        // Someone stopping Keep Awake by hand while the mode runs: the mode no longer owns a session.
        awake.StateChanged += (_, _) =>
        {
            if (!awake.IsActive)
                this.startedAwake = false;
            this.Changed?.Invoke(this, EventArgs.Empty);
        };
        AppDomain.CurrentDomain.ProcessExit += (_, _) => this.PutBack();
    }

    public bool IsOn { get; private set; }

    public bool CanHideIcons => this.desktop.CanHideIcons;

    public bool CanHideDock => this.desktop.CanHideDock;

    /// <summary>"Dock", "taskbar" or "dock".</summary>
    public string DockName => this.desktop.DockName;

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

    /// <summary>The mode, or what it changed, changed. On the main thread.</summary>
    public event EventHandler? Changed;

    public void Toggle()
    {
        if (this.IsOn)
            this.Stop();
        else
            this.Start();
    }

    /// <summary>Hides what Settings says the mode hides, and keeps the screen on, where they aren't already.</summary>
    public void Start()
    {
        if (this.IsOn)
            return;
        this.IsOn = true;
        this.ReadIfStale(force: true);

        if (this.settings.PresentHideIcons && this.CanHideIcons && !this.iconsHidden)
            this.Try("hide the desktop's icons", () => this.SetIcons(true));
        if (this.settings.PresentHideDock && this.CanHideDock && !this.dockHidden)
            this.Try($"hide the {this.DockName}", () => this.SetDock(true));
        if (this.settings.PresentKeepAwake && !this.awake.IsActive)
        {
            this.awake.Start(null, keepDisplayOn: true);
            this.startedAwake = true;
        }
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Puts back what the mode (or a key) changed, and stops the Keep Awake session it started.</summary>
    public void Stop()
    {
        if (!this.IsOn)
            return;
        this.IsOn = false;
        this.PutBack();
        if (this.startedAwake && this.awake.IsActive && this.awake.IsIndefinite)
            this.awake.Stop();
        this.startedAwake = false;
        this.Changed?.Invoke(this, EventArgs.Empty);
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

    /// <summary>At start: whatever a Notcho that quit too soon left changed is put back.</summary>
    public void PutBackLeftovers()
    {
        if (this.settings.PresentRestoreIcons || this.settings.PresentRestoreDock)
            this.logger.LogInformation("Putting back what presentation mode changed before Notcho last quit");
        this.PutBack();
    }

    void PutBack()
    {
        if (this.settings.PresentRestoreIcons)
            this.Try("show the desktop's icons again", () => this.SetIcons(false));
        if (this.settings.PresentRestoreDock)
            this.Try($"bring the {this.DockName} back", () => this.SetDock(false));
    }

    void SetIcons(bool hidden)
    {
        this.desktop.SetIconsHidden(hidden);
        this.iconsHidden = hidden;
        // Hidden by Notcho: shown again later. Shown by Notcho: nothing left to put back.
        this.settings.PresentRestoreIcons = hidden;
    }

    void SetDock(bool hidden)
    {
        this.desktop.SetDockHidden(hidden);
        this.dockHidden = hidden;
        this.settings.PresentRestoreDock = hidden;
    }

    void ReadIfStale(bool force = false)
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

    void Try(string what, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Couldn't {What}", what);
        }
    }
}

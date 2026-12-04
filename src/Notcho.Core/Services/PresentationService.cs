using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Shiny;
using Notcho.Deck.Server;
using Notcho.Platform;
using Notcho.Services.Deck;

namespace Notcho.Services;

/// <summary>
/// Presentation mode as a profile: one switch that turns on the deck's Remote, sets the monitors'
/// resolutions, turns on light or dark mode, hides the desktop's icons and the Dock, turns on Focus, keeps the
/// screen on, opens the slide keys and lets phones use the mouse and keyboard - each piece only if the profile includes
/// it - and puts every one of them back the way it was.
/// </summary>
/// <remarks>
/// <para>
/// <b>Only what Notcho changed is put back, and only to what it was.</b> Icons the user had already hidden
/// stay hidden when the mode ends, a Keep Awake session the user started keeps running, and Remote that was
/// already on stays on. Everything the mode did change goes back to its original setting, even if it was
/// changed again during the talk. The decisions are <see cref="PresentationPlan"/>'s, so they're tested apart
/// from the system.
/// </para>
/// <para>
/// <b>A quit doesn't strand the desktop.</b> What's still changed is written to settings, put back on the way
/// out, and put back the next time Notcho starts if it didn't get the chance (a crash, a forced quit). A
/// resolution on a Mac needs no record: it's set for Notcho only, and macOS puts it back itself.
/// </para>
/// <para>
/// A resolution is set at once, with none of the Display tab's keep-or-revert trial: a profile is a deliberate
/// choice. One a monitor doesn't offer any more is skipped and said on the deck's card.
/// </para>
/// <para>
/// <b>Focus on a Mac is the user's own shortcuts.</b> macOS has no way for an app to set a Focus, so the mode
/// runs the "Notcho Focus On" shortcut when it starts and "Notcho Focus Off" when it stops, each with Shortcuts'
/// Set Focus action. Nor does macOS say whether a Focus is on, so a Focus already on when the talk starts is
/// still turned off after it. On GNOME it's Do Not Disturb, which can be read, so one already on stays on.
/// A shortcut takes a few seconds, so Focus is set off the main thread.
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

    /// <summary>One run of presentation mode: what it changed, and its resolution work, which runs on after Start returns.</summary>
    sealed class Session
    {
        public PresentationChanges Changes { get; set; } = new();
        public Task Displays { get; set; } = Task.CompletedTask;
        public Task Focus { get; set; } = Task.CompletedTask;
    }

    readonly IPresentationDesktop desktop;
    readonly KeepAwakeService awake;
    readonly AppSettings settings;
    readonly TimeProvider time;
    readonly IDispatcher dispatcher;
    readonly IServiceProvider services;
    readonly ILogger<PresentationService> logger;
    readonly PresentationServiceLocalized l;
    readonly List<string> done = [];
    readonly List<string> problems = [];
    bool iconsHidden;
    bool dockHidden;
    DateTimeOffset readAt = DateTimeOffset.MinValue;
    Session? session;

    public PresentationService(IPresentationDesktop desktop, KeepAwakeService awake, AppSettings settings, TimeProvider time, IDispatcher dispatcher, IServiceProvider services, ILogger<PresentationService> logger, Notcho.Services.PresentationServiceLocalized l)
    {
        this.l = l;
        this.desktop = desktop;
        this.awake = awake;
        this.settings = settings;
        this.time = time;
        this.dispatcher = dispatcher;
        this.services = services;
        this.logger = logger;
        // Someone stopping Keep Awake by hand while the mode runs: the mode no longer owns a session.
        awake.StateChanged += (_, _) =>
        {
            if (!awake.IsActive && this.session != null)
                this.session.Changes = this.session.Changes with { AwakeStarted = false };
            this.Changed?.Invoke(this, EventArgs.Empty);
        };
        AppDomain.CurrentDomain.ProcessExit += (_, _) => this.PutBackOnExit();
    }

    // The deck and the displays are reached when first needed: the deck's catalog needs this service to be built.
    DeckRemote Remote => this.services.GetRequiredService<DeckRemote>();

    DeckService Deck => this.services.GetRequiredService<DeckService>();

    /// <summary>The monitors, for the profile's resolution pickers.</summary>
    public DisplayService Displays => this.services.GetRequiredService<DisplayService>();

    public bool IsOn => this.session != null;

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

    string FocusOnText => this.FocusKind == DesktopFocus.DoNotDisturb ? this.l.DoNotDisturbOn : this.l.FocusOn;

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

    string DockHiddenText => this.DockName switch
    {
        "taskbar" => this.l.TaskbarHidden,
        "panel" => this.l.PanelHidden,
        var name => this.l.DockHiddenFormat(Capitalised(name))
    };

    /// <summary>What the running mode changed, to show on the deck's card. Empty while it's off.</summary>
    public IReadOnlyList<string> Done => this.done;

    /// <summary>What the running mode couldn't do, and why.</summary>
    public IReadOnlyList<string> Problems => this.problems;

    /// <summary>The profile as Settings has it, less what this computer can't do.</summary>
    public PresentationProfile Profile => new(
        Remote: this.settings.PresentRemote,
        Displays: this.settings.PresentDisplays,
        Modes: this.settings.PresentDisplayModes,
        Appearance: this.CanSetAppearance ? this.settings.PresentAppearance : PresentAppearance.Leave,
        HideIcons: this.settings.PresentHideIcons && this.CanHideIcons,
        HideDock: this.settings.PresentHideDock && this.CanHideDock,
        KeepAwake: this.settings.PresentKeepAwake,
        SlideKeys: this.settings.PresentSlideKeys,
        PhoneInput: this.settings.PresentPhoneInput && this.Remote.Input.IsAvailable,
        Focus: this.settings.PresentFocus && this.CanSetFocus);

    /// <summary>A sentence saying what starting the mode does, for a tooltip where the profile isn't shown.</summary>
    public string Summary => PresentationPlan.Describe(this.Profile, this.DockName, this.FocusKind);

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

    /// <summary>Applies every piece the profile includes, where it isn't already the way a presentation wants it.</summary>
    public void Start()
    {
        if (this.IsOn)
            return;
        var session = new Session();
        this.session = session;
        this.done.Clear();
        this.problems.Clear();
        this.ReadIfStale(force: true);

        var profile = this.Profile;
        var remote = this.Remote;
        var displays = this.Displays;
        var before = new PresentationBefore(remote.IsOn, this.settings.DeckInputEnabled, this.ReadAppearance(), this.iconsHidden, this.dockHidden, this.awake.IsActive,
            profile.Focus ? this.ReadFocus() : null);
        var abilities = new PresentationAbilities(this.CanHideIcons, this.CanHideDock, this.CanSetAppearance, remote.Input.IsAvailable, displays.IsSupported, this.CanSetFocus);
        var steps = PresentationPlan.Steps(profile, before, abilities);

        if (steps.SetAppearance is { } appearance)
            this.StartAppearance(session, before.Appearance, appearance);
        if (steps.HideIcons && this.Do("hide the desktop's icons", this.l.IconsHidden, this.l.CouldntHideIconsFormat, () => this.SetIcons(true)))
            session.Changes = session.Changes with { IconsHidden = true };
        if (steps.HideDock && this.Do($"hide the {this.DockName}", this.DockHiddenText, reason => this.l.CouldntHideDockFormat(this.DockPhrase, reason), () => this.SetDock(true)))
            session.Changes = session.Changes with { DockHidden = true };
        if (steps.StartAwake)
        {
            this.awake.Start(null, keepDisplayOn: true);
            session.Changes = session.Changes with { AwakeStarted = true };
            this.done.Add(this.l.KeptAwake);
        }
        if (steps.EnableInput)
        {
            this.settings.DeckInputEnabled = true;
            this.settings.PresentRestoreInput = true;
            session.Changes = session.Changes with { InputTurnedOn = true };
            this.done.Add(this.l.PhonesHaveInput);
        }
        if (profile.PhoneInput)
            this.CheckInput(remote);
        if (steps.SlideKeys)
        {
            var folderWas = this.Deck.NotchFolderId;
            if (this.OpenSlideKeys())
                session.Changes = session.Changes with { OpenedSlideKeys = true, NotchFolderWas = folderWas };
        }
        if (steps.TurnOnRemote)
        {
            session.Changes = session.Changes with { RemoteTurnedOn = true };
            this.done.Add(this.l.RemoteOn);
            _ = this.TurnOnRemoteAsync(session);
        }
        if (steps.ChangeDisplays)
            session.Displays = this.StartDisplaysAsync(session, profile.DisplayModes);
        if (steps.TurnOnFocus)
            session.Focus = this.TurnOnFocusAsync(session);
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Puts every setting the mode (or a key) changed back to what it was before the mode started.</summary>
    public void Stop()
    {
        if (this.session is not { } session)
            return;
        this.session = null;
        this.done.Clear();
        this.problems.Clear();

        var remote = this.Remote;
        var now = new PresentationNow(remote.IsOn, this.settings.DeckInputEnabled, this.ReadAppearance(), this.awake.IsActive, this.awake.IsIndefinite);
        var restore = PresentationPlan.Restore(session.Changes with { Displays = [] }, now);

        this.PutBackDesktop();
        if (restore.SetAppearance is { } appearance)
            this.Try($"put {Name(appearance)} back", () => this.desktop.SetAppearance(appearance));
        this.settings.PresentRestoreAppearance = "";
        if (restore.DisableInput)
            this.settings.DeckInputEnabled = false;
        this.settings.PresentRestoreInput = false;
        if (restore.StopAwake)
            this.awake.Stop();
        if (restore.TurnOffRemote)
            _ = remote.TurnOffAsync();
        if (session.Changes.OpenedSlideKeys)
            this.Deck.OpenNotchFolder(session.Changes.NotchFolderWas);
        _ = this.PutBackDisplaysAsync(session);
        _ = this.PutBackFocusAsync(session);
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
        var s = this.settings;
        var appearance = PresentationPlan.ParseAppearance(s.PresentRestoreAppearance);
        var displays = s.PresentRestoreDisplays;
        if (s.PresentRestoreIcons || s.PresentRestoreDock || appearance != null || s.PresentRestoreInput || displays.Length > 0 || s.PresentRestoreFocus)
            this.logger.LogInformation("Putting back what presentation mode changed before Notcho last quit");

        this.PutBackDesktop();
        if (appearance is { } was)
            this.Try($"put {Name(was)} back", () => this.desktop.SetAppearance(was));
        s.PresentRestoreAppearance = "";
        if (s.PresentRestoreInput)
            s.DeckInputEnabled = false;
        s.PresentRestoreInput = false;
        if (displays.Length > 0)
            _ = this.PutBackLeftoverDisplaysAsync(displays);
        if (s.PresentRestoreFocus)
            _ = this.PutBackLeftoverFocusAsync();
    }

    void StartAppearance(Session session, DesktopAppearance? was, DesktopAppearance appearance)
    {
        if (was is not { } original)
        {
            this.problems.Add(this.l.AppearanceUnread);
            return;
        }
        // Written first: a crash between the change and the record would leave nothing to put it back by.
        this.settings.PresentRestoreAppearance = PresentationPlan.AppearanceRecord(original);
        if (this.Do($"turn on {Name(appearance)}", this.AppearanceOn(appearance), reason => this.AppearanceFailed(appearance, reason), () => this.desktop.SetAppearance(appearance)))
            session.Changes = session.Changes with { AppearanceWas = original, AppearanceSet = appearance };
        else
            this.settings.PresentRestoreAppearance = "";
    }

    void CheckInput(DeckRemote remote)
    {
        var input = remote.Input;
        input.CheckTrust();
        if (!input.IsTrusted)
            this.problems.Add(this.l.NeedsAccessibility);
        else if (remote.Devices.Count > 0 && remote.Devices.All(d => !input.IsAllowed(d.Id)))
            this.problems.Add(this.l.NoPhoneHasInput);
    }

    /// <summary>The deck's Presentation folder, added if it's missing and there's room, and opened in the notch.</summary>
    bool OpenSlideKeys()
    {
        var deck = this.Deck;
        var folder = DeckDefaults.PresentationFolderId(deck.Layout);
        if (folder == null && DeckDefaults.CanAddPresentationFolder(deck.Layout, out var slot))
        {
            deck.Save(DeckDefaults.AddPresentationFolder(deck.Layout, deck.Catalog, slot));
            folder = DeckDefaults.PresentationFolderId(deck.Layout);
        }
        if (folder == null)
        {
            this.problems.Add(this.l.NoRoomForSlideKeys);
            return false;
        }
        deck.OpenNotchFolder(folder);
        this.done.Add(this.l.SlideKeysOpen);
        return true;
    }

    async Task TurnOnRemoteAsync(Session session)
    {
        var remote = this.Remote;
        try
        {
            await remote.TurnOnAsync();
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Couldn't turn on Remote");
        }
        this.dispatcher.Dispatch(() =>
        {
            if (!ReferenceEquals(this.session, session) || remote.Status != DeckServerStatus.Failed)
                return;
            this.problems.Add(this.l.RemoteFailedFormat(remote.Error ?? this.l.SomethingWentWrong));
            this.Changed?.Invoke(this, EventArgs.Empty);
        });
    }

    /// <summary>Runs what turns Focus on, off the main thread: a shortcut takes a few seconds.</summary>
    async Task TurnOnFocusAsync(Session session)
    {
        // Written first: a crash between the change and the record would leave nothing to turn it off by.
        this.settings.PresentRestoreFocus = true;
        string? failure = null;
        try
        {
            await Task.Run(() => this.desktop.SetFocus(true));
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Couldn't turn on Focus");
            failure = ex.Message;
        }

        if (failure == null)
            session.Changes = session.Changes with { FocusTurnedOn = true };
        else
            this.settings.PresentRestoreFocus = false;
        // Said only while this run is still on: a stopped one has cleared its lists.
        if (!ReferenceEquals(this.session, session))
            return;
        if (failure == null)
            this.done.Add(this.FocusOnText);
        else
            this.problems.Add(this.FocusKind == DesktopFocus.DoNotDisturb ? this.l.CouldntTurnOnDoNotDisturbFormat(failure) : this.l.CouldntTurnOnFocusFormat(failure));
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Once Focus is on (its shortcut may still be running when the talk stops), turns it off again.</summary>
    async Task PutBackFocusAsync(Session session)
    {
        await session.Focus;
        if (!session.Changes.FocusTurnedOn)
            return;
        var now = await Task.Run(this.ReadFocus);
        var restore = PresentationPlan.Restore(new PresentationChanges { FocusTurnedOn = true }, new PresentationNow(FocusOn: now));
        if (restore.TurnOffFocus)
            await Task.Run(() => this.Try("turn off Focus", () => this.desktop.SetFocus(false)));
        this.settings.PresentRestoreFocus = false;
    }

    async Task PutBackLeftoverFocusAsync()
    {
        if (this.CanSetFocus && await Task.Run(this.ReadFocus) != false)
            await Task.Run(() => this.Try("turn off Focus", () => this.desktop.SetFocus(false)));
        this.settings.PresentRestoreFocus = false;
    }

    /// <summary>Reads the monitors as they are, then sets each saved resolution that's connected and offered.</summary>
    async Task StartDisplaysAsync(Session session, IReadOnlyList<SavedDisplayMode> saved)
    {
        var displays = this.Displays;
        // A Display tab trial waiting to be kept would go back over the profile's mode when its time ran out.
        if (displays.Pending != null)
            displays.RevertMode();
        var monitors = await displays.ReadNowAsync();
        if (!ReferenceEquals(this.session, session))
            return;

        var match = PresentationPlan.MatchDisplays(saved, Connected(monitors));
        this.problems.AddRange(match.Problems.Select(p => this.l.DisplayProblemFormat(p)));
        this.done.AddRange(match.Skipped.Select(s => this.l.SkippedFormat(s)));
        foreach (var change in match.Changes)
        {
            var applied = await displays.SetSessionModeAsync(change.MonitorId, change.Target);
            if (applied)
            {
                session.Changes = session.Changes with { Displays = [.. session.Changes.Displays, change] };
                if (!displays.SessionModesEndWithApp)
                    this.settings.PresentRestoreDisplays = PresentationPlan.DisplayRecords(session.Changes.Displays);
            }
            // Said only while this run is still on: a stopped one has cleared its lists.
            var current = ReferenceEquals(this.session, session);
            if (current && applied)
                this.done.Add(this.l.MonitorAtFormat(change.MonitorName, DisplayModes.Describe(change.Target)));
            else if (current)
                this.problems.Add(this.l.MonitorNotSetFormat(change.MonitorName, DisplayModes.Describe(change.Target)));
        }
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Once the run's resolutions are all set, puts each monitor back to the mode it had before.</summary>
    async Task PutBackDisplaysAsync(Session session)
    {
        await session.Displays;
        if (session.Changes.Displays.Count == 0)
            return;
        var displays = this.Displays;
        var monitors = await displays.ReadNowAsync();
        var restore = PresentationPlan.Restore(new PresentationChanges { Displays = session.Changes.Displays }, new PresentationNow(Monitors: Connected(monitors)));
        foreach (var (id, name, mode) in restore.Displays)
        {
            var applied = await displays.SetSessionModeAsync(id, mode);
            if (!applied)
                this.logger.LogWarning("Couldn't put {Monitor} back to {Mode}", name, DisplayModes.Describe(mode));
        }
        this.settings.PresentRestoreDisplays = [];
    }

    async Task PutBackLeftoverDisplaysAsync(string[] records)
    {
        var displays = this.Displays;
        var monitors = await displays.ReadNowAsync();
        foreach (var (monitor, mode) in PresentationPlan.LeftoverDisplays(records, Connected(monitors)))
            await displays.SetSessionModeAsync(monitor.Id, mode);
        this.settings.PresentRestoreDisplays = [];
    }

    /// <summary>On the way out, everything still changed goes back at once: there's no later to answer on.</summary>
    void PutBackOnExit()
    {
        this.PutBackDesktop();
        if (PresentationPlan.ParseAppearance(this.settings.PresentRestoreAppearance) is { } appearance)
        {
            if (this.ReadAppearance() != appearance)
                this.Try($"put {Name(appearance)} back", () => this.desktop.SetAppearance(appearance));
            this.settings.PresentRestoreAppearance = "";
        }
        if (this.settings.PresentRestoreInput)
        {
            this.settings.DeckInputEnabled = false;
            this.settings.PresentRestoreInput = false;
        }
        if (this.settings.PresentRestoreFocus && this.CanSetFocus)
        {
            if (this.ReadFocus() != false)
                this.Try("turn off Focus", () => this.desktop.SetFocus(false));
            this.settings.PresentRestoreFocus = false;
        }

        var records = SavedDisplayMode.ParseAll(this.settings.PresentRestoreDisplays);
        if (records.Count == 0)
            return;
        var displays = this.Displays;
        var all = records.Select(r => displays.SetSessionModeNow(r.MonitorId, r.Mode)).ToList();
        if (all.All(ok => ok))
            this.settings.PresentRestoreDisplays = [];
    }

    static IReadOnlyList<ConnectedMonitor> Connected(IReadOnlyList<MonitorState> monitors)
        => monitors.Select(m => new ConnectedMonitor(m.Info.Id, m.Name, m.Info.Modes)).ToList();

    /// <summary>Icons and the Dock, by their leftover records: whatever Notcho hid, a key's change included.</summary>
    void PutBackDesktop()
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

    DesktopAppearance? ReadAppearance()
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
    bool? ReadFocus()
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

    /// <summary>Does one piece of the mode, saying on the card that it's done or why it isn't.</summary>
    /// <param name="what">For the log.</param>
    /// <param name="doneText">For the card when it's done.</param>
    /// <param name="failed">For the card when it isn't, given the system's reason.</param>
    bool Do(string what, string doneText, Func<string, string> failed, Action action)
    {
        try
        {
            action();
            this.done.Add(doneText);
            return true;
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Couldn't {What}", what);
            this.problems.Add(failed(ex.Message));
            return false;
        }
    }

    bool Try(string what, Action action)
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

    static string Name(DesktopAppearance appearance) => appearance switch
    {
        DesktopAppearance.Dark => "dark mode",
        DesktopAppearance.Light => "light mode",
        _ => "the automatic appearance"
    };

    string AppearanceOn(DesktopAppearance appearance) => appearance switch
    {
        DesktopAppearance.Dark => this.l.DarkModeOn,
        DesktopAppearance.Light => this.l.LightModeOn,
        _ => this.l.AutoAppearanceOn
    };

    string AppearanceFailed(DesktopAppearance appearance, string reason) => appearance switch
    {
        DesktopAppearance.Dark => this.l.CouldntDarkModeFormat(reason),
        DesktopAppearance.Light => this.l.CouldntLightModeFormat(reason),
        _ => this.l.CouldntAutoAppearanceFormat(reason)
    };

    static string Capitalised(string text) => text.Length == 0 ? text : Char.ToUpperInvariant(text[0]) + text[1..];
}

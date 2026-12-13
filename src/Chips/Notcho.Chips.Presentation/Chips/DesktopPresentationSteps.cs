using Notcho.Platform;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;

namespace Notcho.Chips;

/// <summary>
/// Presentation mode setting light or dark mode. The appearance before is written down first: a crash between the change
/// and the record would leave nothing to put it back by.
/// </summary>
sealed class AppearancePresentationStep(PresentationDesktop desktop, DesktopSettings settings, PresentationServiceLocalized l, DesktopPresentationStepsLocalized s) : IPresentationStep
{
    DesktopAppearance? was;

    readonly PresentationOption<string> appearance = settings.PresentOptions.Text(nameof(DesktopSettings.PresentAppearance),
        () => settings.PresentAppearance.ToString(), v => settings.PresentAppearance = Parse(v), nameof(PresentAppearance.Leave));

    public string Id => "desktop.appearance";
    public int Order => 30;
    public bool CanDo => desktop.CanSetAppearance;

    public IEnumerable<IPresentationOption> Options => [this.appearance];

    /// <summary>The appearance a mode asks for.</summary>
    PresentAppearance AppearanceOf(string profileId) => Parse(this.appearance[profileId]);

    static PresentAppearance Parse(string text) => Enum.TryParse<PresentAppearance>(text, out var parsed) && Enum.IsDefined(parsed) ? parsed : PresentAppearance.Leave;

    public bool IsIncluded(string profileId) => this.AppearanceOf(profileId) != PresentAppearance.Leave;

    public string? Describe(string profileId) => PresentationPlan.Appearance(this.AppearanceOf(profileId));

    public void BuildSettings(PresentationSettings page)
    {
        var chosen = this.AppearanceOf(page.ProfileId);
        var choices = Enum.GetValues<PresentAppearance>()
            .Select(choice => Chip(choice switch { PresentAppearance.Light => s.PresentLight, PresentAppearance.Dark => s.PresentDark, _ => s.PresentLeave }, () =>
            {
                this.appearance.Set(page.ProfileId, choice.ToString());
                page.Rebuild();
            }, chosen == choice, Ui.Purple))
            .ToList();
        page.WhenItStarts.Cells.Add(Captioned(s.PresentAppearance, ChipRows(choices), s.PresentAppearanceNote));
    }

    public Task StartAsync(string profileId, PresentationReport report, CancellationToken ct)
    {
        this.was = null;
        var before = desktop.ReadAppearance();
        if (PresentationPlan.AppearanceToSet(this.AppearanceOf(profileId), before, desktop.CanSetAppearance) is not { } appearance)
            return Task.CompletedTask;
        if (before is not { } original)
        {
            report.Problem(l.AppearanceUnread);
            return Task.CompletedTask;
        }
        settings.PresentRestoreAppearance = PresentationPlan.AppearanceRecord(original);
        try
        {
            desktop.System.SetAppearance(appearance);
            this.was = original;
            report.Did(this.On(appearance));
        }
        catch (Exception ex)
        {
            settings.PresentRestoreAppearance = "";
            report.Problem(this.Failed(appearance, ex.Message));
        }
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        if (PresentationPlan.AppearanceToRestore(this.was, desktop.ReadAppearance()) is { } back)
            desktop.Try($"put {Name(back)} back", () => desktop.System.SetAppearance(back));
        this.was = null;
        settings.PresentRestoreAppearance = "";
        return Task.CompletedTask;
    }

    public void PutBackNow()
    {
        if (PresentationPlan.ParseAppearance(settings.PresentRestoreAppearance) is not { } appearance)
            return;
        if (desktop.ReadAppearance() != appearance)
            desktop.Try($"put {Name(appearance)} back", () => desktop.System.SetAppearance(appearance));
        settings.PresentRestoreAppearance = "";
    }

    public Task PutBackLeftoversAsync(CancellationToken ct)
    {
        if (PresentationPlan.ParseAppearance(settings.PresentRestoreAppearance) is { } was)
            desktop.Try($"put {Name(was)} back", () => desktop.System.SetAppearance(was));
        settings.PresentRestoreAppearance = "";
        return Task.CompletedTask;
    }

    static string Name(DesktopAppearance appearance) => appearance switch
    {
        DesktopAppearance.Dark => "dark mode",
        DesktopAppearance.Light => "light mode",
        _ => "the automatic appearance"
    };

    string On(DesktopAppearance appearance) => appearance switch
    {
        DesktopAppearance.Dark => l.DarkModeOn,
        DesktopAppearance.Light => l.LightModeOn,
        _ => l.AutoAppearanceOn
    };

    string Failed(DesktopAppearance appearance, string reason) => appearance switch
    {
        DesktopAppearance.Dark => l.CouldntDarkModeFormat(reason),
        DesktopAppearance.Light => l.CouldntLightModeFormat(reason),
        _ => l.CouldntAutoAppearanceFormat(reason)
    };
}

/// <summary>
/// Presentation mode hiding the desktop's icons and the Dock, each only if it isn't hidden already; afterwards whatever
/// Notcho hid (a key's change included) comes back, by its record.
/// </summary>
sealed class HidePresentationStep(PresentationDesktop desktop, DesktopSettings settings, PresentationServiceLocalized l, DesktopPresentationStepsLocalized s) : IPresentationStep
{
    readonly PresentationOption<bool> icons = settings.PresentOptions.Flag(nameof(DesktopSettings.PresentHideIcons), () => settings.PresentHideIcons, v => settings.PresentHideIcons = v);
    readonly PresentationOption<bool> dock = settings.PresentOptions.Flag(nameof(DesktopSettings.PresentHideDock), () => settings.PresentHideDock, v => settings.PresentHideDock = v);

    public string Id => "desktop.hide";
    public int Order => 40;
    public bool CanDo => desktop.CanHideIcons || desktop.CanHideDock;

    public IEnumerable<IPresentationOption> Options => [this.icons, this.dock];

    bool Icons(string profileId) => this.icons[profileId] && desktop.CanHideIcons;

    bool Dock(string profileId) => this.dock[profileId] && desktop.CanHideDock;

    public bool IsIncluded(string profileId) => this.Icons(profileId) || this.Dock(profileId);

    public string? Describe(string profileId) => PresentationPlan.Hides(this.Icons(profileId), this.Dock(profileId), desktop.DockName);

    public void BuildSettings(PresentationSettings page)
    {
        var profile = page.ProfileId;
        if (desktop.CanHideIcons)
            page.WhenItStarts.Cells.Add(Switch(s.PresentHideIcons, "eye.slash", Ui.Orange, this.icons[profile], on =>
            {
                this.icons.Set(profile, on);
                page.Rebuild();
            }));
        if (desktop.CanHideDock)
            page.WhenItStarts.Cells.Add(Switch(this.HideDockTitle(desktop.DockName), "dock.rectangle", Ui.Orange, this.dock[profile], on =>
            {
                this.dock.Set(profile, on);
                page.Rebuild();
            }));
    }

    public Task StartAsync(string profileId, PresentationReport report, CancellationToken ct)
    {
        desktop.ReadIfStale(force: true);
        if (this.Icons(profileId) && !desktop.IconsHidden)
            Do(report, l.IconsHidden, l.CouldntHideIconsFormat, () => desktop.SetIcons(true));
        if (this.Dock(profileId) && !desktop.DockHidden)
            Do(report, desktop.DockHiddenText, reason => l.CouldntHideDockFormat(desktop.DockPhrase, reason), () => desktop.SetDock(true));
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        desktop.PutBackHidden();
        return Task.CompletedTask;
    }

    public void PutBackNow() => desktop.PutBackHidden();

    public Task PutBackLeftoversAsync(CancellationToken ct)
    {
        desktop.PutBackHidden();
        return Task.CompletedTask;
    }

    static void Do(PresentationReport report, string done, Func<string, string> failed, Action action)
    {
        try
        {
            action();
            report.Did(done);
        }
        catch (Exception ex)
        {
            report.Problem(failed(ex.Message));
        }
    }

    /// <summary>"Hide the Dock" in words for each platform's name for it (Dock, taskbar, dock, panel).</summary>
    string HideDockTitle(string dockName) => dockName switch
    {
        "Dock" => s.PresentHideMacDock,
        "taskbar" => s.PresentHideTaskbar,
        "dock" => s.PresentHideLinuxDock,
        "panel" => s.PresentHidePanel,
        _ => s.PresentHideOtherFormat(dockName)
    };
}

/// <summary>
/// Presentation mode turning on Focus (Do Not Disturb on GNOME), held through <see cref="FocusModeService"/> as
/// <see cref="Owner"/> so a Timer work phase running alongside never turns it off mid-talk. On a Mac it's the user's own
/// two shortcuts, "Notcho Focus On" and "Notcho Focus Off": macOS has no way for an app to set a Focus, nor to say whether
/// one is on, so a Focus already on is still turned off afterwards. A shortcut takes a few seconds, so Focus is set off
/// the main thread.
/// </summary>
sealed class FocusPresentationStep(FocusModeService focus, DesktopSettings settings, PresentationServiceLocalized l, DesktopPresentationStepsLocalized s) : IPresentationStep
{
    /// <summary>Presentation mode's name among Focus's holders.</summary>
    public const string Owner = "Presentation";

    Task running = Task.CompletedTask;

    readonly PresentationOption<bool> include = settings.PresentOptions.Flag(nameof(DesktopSettings.PresentFocus), () => settings.PresentFocus, v => settings.PresentFocus = v);

    public string Id => "desktop.focus";
    public int Order => 50;
    public int SettingsOrder => 90;
    public bool CanDo => focus.IsSupported;

    public IEnumerable<IPresentationOption> Options => [this.include];

    public bool IsIncluded(string profileId) => this.include[profileId] && focus.IsSupported;

    public string? Describe(string profileId) => this.IsIncluded(profileId) ? PresentationPlan.Focus(focus.Kind) : null;

    /// <summary>
    /// On a Mac it's two shortcuts the user makes in Shortcuts: until both are there, it says so, and once it's switched on
    /// there's a button for each missing one that opens Shortcuts on it.
    /// </summary>
    public void BuildSettings(PresentationSettings page)
    {
        var dnd = focus.Kind == DesktopFocus.DoNotDisturb;
        var missing = focus.ShortcutsMissing;
        var included = this.include[page.ProfileId];
        var cell = Switch(dnd ? s.PresentDoNotDisturb : s.PresentFocus, "moon.fill", Ui.Purple, included, on =>
        {
            this.include.Set(page.ProfileId, on);
            page.Rebuild();
        });
        cell.Description = dnd
            ? s.PresentDoNotDisturbNote
            : missing.Count > 0 ? s.PresentFocusSetUp : s.PresentFocusReady;
        page.WhenItStarts.Cells.Add(cell);

        var buttons = included ? missing : [];
        foreach (var name in buttons)
        {
            page.WhenItStarts.Cells.Add(Button(s.PresentMakeShortcutFormat(name), () =>
            {
                focus.MakeShortcut(name);
                page.Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(3), page.Rebuild);
            }));
        }
    }

    public Task StartAsync(string profileId, PresentationReport report, CancellationToken ct)
    {
        this.running = this.TurnOnAsync(report);
        return Task.CompletedTask;
    }

    async Task TurnOnAsync(PresentationReport report)
    {
        // Written first: a crash between the change and the record would leave nothing to turn it off by.
        settings.PresentRestoreFocus = true;
        var result = await focus.HoldAsync(Owner);
        settings.PresentRestoreFocus = result.Ours;
        var dnd = focus.Kind == DesktopFocus.DoNotDisturb;
        if (result.Ours)
            report.Did(dnd ? l.DoNotDisturbOn : l.FocusOn);
        else if (result.Outcome == FocusHold.Failed)
            report.Problem(dnd ? l.CouldntTurnOnDoNotDisturbFormat(result.Problem ?? "") : l.CouldntTurnOnFocusFormat(result.Problem ?? ""));
    }

    /// <summary>
    /// Once Focus is on (its shortcut may still be running when the talk stops), lets it go: off again, unless another
    /// feature still holds it, or it was the person's own.
    /// </summary>
    public async Task StopAsync(CancellationToken ct)
    {
        await this.running;
        if (!focus.IsHeldBy(Owner))
            return;
        await focus.ReleaseAsync(Owner);
        settings.PresentRestoreFocus = false;
    }

    public void PutBackNow()
    {
        if (!settings.PresentRestoreFocus || !focus.IsSupported)
            return;
        focus.PutBackNow(Owner);
        settings.PresentRestoreFocus = false;
    }

    public async Task PutBackLeftoversAsync(CancellationToken ct)
    {
        if (!settings.PresentRestoreFocus)
            return;
        await focus.PutBackLeftoverAsync(Owner);
        settings.PresentRestoreFocus = false;
    }
}

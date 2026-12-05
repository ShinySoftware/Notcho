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

    public string Id => "desktop.appearance";
    public int Order => 30;
    public bool CanDo => desktop.CanSetAppearance;

    public bool IsIncluded(string profileId) => settings.PresentAppearance != PresentAppearance.Leave;

    public string? Describe(string profileId) => PresentationPlan.Appearance(settings.PresentAppearance);

    public void BuildSettings(PresentationSettings page)
    {
        var choices = Enum.GetValues<PresentAppearance>()
            .Select(choice => Chip(choice switch { PresentAppearance.Light => s.PresentLight, PresentAppearance.Dark => s.PresentDark, _ => s.PresentLeave }, () =>
            {
                settings.PresentAppearance = choice;
                page.Rebuild();
            }, settings.PresentAppearance == choice, Ui.Purple))
            .ToList();
        page.WhenItStarts.Cells.Add(Captioned(s.PresentAppearance, ChipRows(choices), s.PresentAppearanceNote));
    }

    public Task StartAsync(string profileId, PresentationReport report, CancellationToken ct)
    {
        this.was = null;
        var before = desktop.ReadAppearance();
        if (PresentationPlan.AppearanceToSet(settings.PresentAppearance, before, desktop.CanSetAppearance) is not { } appearance)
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
    public string Id => "desktop.hide";
    public int Order => 40;
    public bool CanDo => desktop.CanHideIcons || desktop.CanHideDock;

    bool Icons => settings.PresentHideIcons && desktop.CanHideIcons;

    bool Dock => settings.PresentHideDock && desktop.CanHideDock;

    public bool IsIncluded(string profileId) => this.Icons || this.Dock;

    public string? Describe(string profileId) => PresentationPlan.Hides(this.Icons, this.Dock, desktop.DockName);

    public void BuildSettings(PresentationSettings page)
    {
        if (desktop.CanHideIcons)
            page.WhenItStarts.Cells.Add(Switch(s.PresentHideIcons, "eye.slash", Ui.Orange, settings.PresentHideIcons, on =>
            {
                settings.PresentHideIcons = on;
                page.Rebuild();
            }));
        if (desktop.CanHideDock)
            page.WhenItStarts.Cells.Add(Switch(this.HideDockTitle(desktop.DockName), "dock.rectangle", Ui.Orange, settings.PresentHideDock, on =>
            {
                settings.PresentHideDock = on;
                page.Rebuild();
            }));
    }

    public Task StartAsync(string profileId, PresentationReport report, CancellationToken ct)
    {
        desktop.ReadIfStale(force: true);
        if (this.Icons && !desktop.IconsHidden)
            Do(report, l.IconsHidden, l.CouldntHideIconsFormat, () => desktop.SetIcons(true));
        if (this.Dock && !desktop.DockHidden)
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
/// Presentation mode turning on Focus (Do Not Disturb on GNOME). On a Mac it's the user's own two shortcuts, "Notcho Focus
/// On" and "Notcho Focus Off": macOS has no way for an app to set a Focus, nor to say whether one is on, so a Focus already
/// on is still turned off afterwards. A shortcut takes a few seconds, so Focus is set off the main thread.
/// </summary>
sealed class FocusPresentationStep(PresentationDesktop desktop, DesktopSettings settings, PresentationServiceLocalized l, DesktopPresentationStepsLocalized s) : IPresentationStep
{
    Task running = Task.CompletedTask;
    bool turnedOn;

    public string Id => "desktop.focus";
    public int Order => 50;
    public int SettingsOrder => 90;
    public bool CanDo => desktop.CanSetFocus;

    public bool IsIncluded(string profileId) => settings.PresentFocus && desktop.CanSetFocus;

    public string? Describe(string profileId) => this.IsIncluded(profileId) ? PresentationPlan.Focus(desktop.FocusKind) : null;

    /// <summary>
    /// On a Mac it's two shortcuts the user makes in Shortcuts: until both are there, it says so, and once it's switched on
    /// there's a button for each missing one that opens Shortcuts on it.
    /// </summary>
    public void BuildSettings(PresentationSettings page)
    {
        var dnd = desktop.FocusKind == DesktopFocus.DoNotDisturb;
        var missing = desktop.FocusShortcutsMissing;
        var focus = Switch(dnd ? s.PresentDoNotDisturb : s.PresentFocus, "moon.fill", Ui.Purple, settings.PresentFocus, on =>
        {
            settings.PresentFocus = on;
            page.Rebuild();
        });
        focus.Description = dnd
            ? s.PresentDoNotDisturbNote
            : missing.Count > 0 ? s.PresentFocusSetUp : s.PresentFocusReady;
        page.WhenItStarts.Cells.Add(focus);

        var buttons = settings.PresentFocus ? missing : [];
        foreach (var name in buttons)
        {
            page.WhenItStarts.Cells.Add(Button(s.PresentMakeShortcutFormat(name), () =>
            {
                desktop.MakeFocusShortcut(name);
                page.Page.Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(3), page.Rebuild);
            }));
        }
    }

    public Task StartAsync(string profileId, PresentationReport report, CancellationToken ct)
    {
        this.turnedOn = false;
        if (!PresentationPlan.TurnOnFocus(desktop.ReadFocus()))
            return Task.CompletedTask;
        this.running = this.TurnOnAsync(report);
        return Task.CompletedTask;
    }

    async Task TurnOnAsync(PresentationReport report)
    {
        // Written first: a crash between the change and the record would leave nothing to turn it off by.
        settings.PresentRestoreFocus = true;
        string? failure = null;
        try
        {
            await Task.Run(() => desktop.System.SetFocus(true));
        }
        catch (Exception ex)
        {
            failure = ex.Message;
        }

        if (failure == null)
            this.turnedOn = true;
        else
            settings.PresentRestoreFocus = false;
        if (failure == null)
            report.Did(desktop.FocusKind == DesktopFocus.DoNotDisturb ? l.DoNotDisturbOn : l.FocusOn);
        else
            report.Problem(desktop.FocusKind == DesktopFocus.DoNotDisturb ? l.CouldntTurnOnDoNotDisturbFormat(failure) : l.CouldntTurnOnFocusFormat(failure));
    }

    /// <summary>Once Focus is on (its shortcut may still be running when the talk stops), turns it off again.</summary>
    public async Task StopAsync(CancellationToken ct)
    {
        await this.running;
        if (!this.turnedOn)
            return;
        this.turnedOn = false;
        var now = await Task.Run(desktop.ReadFocus);
        if (PresentationPlan.TurnOffFocus(now))
            await Task.Run(() => desktop.Try("turn off Focus", () => desktop.System.SetFocus(false)));
        settings.PresentRestoreFocus = false;
    }

    public void PutBackNow()
    {
        if (!settings.PresentRestoreFocus || !desktop.CanSetFocus)
            return;
        if (desktop.ReadFocus() != false)
            desktop.Try("turn off Focus", () => desktop.System.SetFocus(false));
        settings.PresentRestoreFocus = false;
    }

    public async Task PutBackLeftoversAsync(CancellationToken ct)
    {
        if (!settings.PresentRestoreFocus)
            return;
        if (desktop.CanSetFocus && await Task.Run(desktop.ReadFocus) != false)
            await Task.Run(() => desktop.Try("turn off Focus", () => desktop.System.SetFocus(false)));
        settings.PresentRestoreFocus = false;
    }
}

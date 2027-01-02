using Shiny.Maui.Controls;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// What's always there: the notch itself, the strip, the plate, the language and the settings shared by everything.
/// Added first, and can't be left out.
/// </summary>
public sealed class CoreChip : NotchoChip
{
    public const string ChipId = "core";

    public override string Id => ChipId;

    public override void Configure(ChipBuilder chip)
    {
        chip.Settings<AppSettings>();
        // Before anything reads what the closed notch shows, and before Settings sync can bring a value in.
        chip.Services.AddSingleton<PeekItemsStart>();
        chip.Lifecycle<PeekItemsStart>(StartPhase.Early);

        // Settings sync, over Notcho pairing: a switch per computer (off at first), the channel settings arrive on, and
        // the chips' list in Settings ▸ Computers. Registered by hand, so the class and its interface are one instance.
        chip.Services.AddSingleton<SettingsSync>();
        chip.Services.AddSingleton<ISettingsSync>(sp => sp.GetRequiredService<SettingsSync>());
        chip.NotchoFeature<SyncFeature>();
        chip.NotchoChannel<SyncChannel>();
        chip.Lifecycle<SettingsSync>(StartPhase.Late);
        chip.Services.AddSingleton<MenuKeyWatch>();
        chip.Lifecycle<MenuKeyWatch>(StartPhase.Late);
        // Any tab, and the plate's readings, for the side notches: only Notcho knows the tabs and the items.
        chip.SideShelves<CoreSideShelves>();
        chip.Item<MuteItem>();
        chip.Item<BatteryItem>();
        chip.Item<ClockItem>();
        chip.Item<LaunchersItem>();
        chip.Item<QuickToolsItem>();

        // Get started: what to do with Notcho, goal by goal, each step ticked when it's seen done. First on a new
        // install's strip, and opened by itself the first time Notcho runs (in place of the old first-run tour, now its
        // first step's Show me).
        chip.Tab<GuideTab>(t =>
        {
            t.Id = GuideService.TabId;
            t.Symbol = "checklist";
            t.Name = sp => sp.GetRequiredService<GuideTabLocalized>().GetStarted;
            t.Keywords = sp => sp.GetRequiredService<GuideTabLocalized>().GetStartedKeywords;
            t.About = sp => sp.GetRequiredService<GuideTabLocalized>().GetStartedAbout;
            t.Group = TabGroup.Now;
            t.GroupOrder = 0;
            t.StripByDefault = -1;
            t.CanBeWidget = false;
            t.RebuildOn<GuideService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
            t.RefreshWhileShown<GuideService>();
        });
        chip.Services.AddSingleton<GuideStart>();
        chip.Lifecycle<GuideStart>(StartPhase.Late);
        chip.GuideStep(GuideService.OpenStep, GuideGoals.Basics, s => s
            .Order(0)
            .Title<GuideTabLocalized>(l => l.OpenTitle)
            .Detail<GuideTabLocalized>(l => l.OpenDetail)
            .ShowMe("first-run"));
        chip.GuideStep(GuideService.StripStep, GuideGoals.Basics, s => s
            .Order(1)
            .Title<GuideTabLocalized>(l => l.StripTitle)
            .Detail<GuideTabLocalized>(l => l.StripDetail));

        // Tours: the walkthrough, the panel held open while one runs, and Notcho's own tour of the notch.
        chip.Notch<TourNotch>();
        chip.Services.AddSingleton<TourStart>();
        chip.Lifecycle<TourStart>(StartPhase.Late);
        chip.Tour("first-run", 1, t =>
        {
            t.Named<CoreToursLocalized>(l => l.FirstRunName);
            t.Step(null, s => s.Title<CoreToursLocalized>(l => l.WelcomeTitle).Text<CoreToursLocalized>(l => l.WelcomeText));
            t.Step("notch.closed", s => s
                .Title<CoreToursLocalized>(l => l.NotchTitle)
                .Text<CoreToursLocalized>(l => l.NotchText)
                .Placement(TooltipPlacement.Bottom)
                .Interactive()
                .Prepare((tour, ct) => tour.ClosePanelAsync(ct))
                .AdvanceWhen((tour, ct) => tour.WaitForAsync(() => tour.IsPanelOpen, ct)));
            t.Step("panel.tabs", s => s
                .Title<CoreToursLocalized>(l => l.TabsTitle)
                .Text<CoreToursLocalized>(l => l.TabsText)
                .Otherwise("panel.list")
                .Placement(TooltipPlacement.Right)
                .Prepare(OpenPanel));
            t.Step("panel.pin", s => s
                .Text<CoreToursLocalized>(l => l.PinText)
                .Highlight(WalkthroughHighlight.Circle)
                .Prepare(OpenPanel));
            t.Step("panel.settings", s => s
                .Title<CoreToursLocalized>(l => l.SettingsTitle)
                .Text<CoreToursLocalized>(l => l.SettingsText)
                .Highlight(WalkthroughHighlight.Circle)
                .Prepare(OpenPanel));
            t.Step(null, s => s.Title<CoreToursLocalized>(l => l.DoneTitle).Text<CoreToursLocalized>(l => l.DoneText));
        });
    }

    /// <summary>The panel open (on the tab it was last on) for a step that points into it.</summary>
    static Task OpenPanel(ITourContext tour, CancellationToken ct)
        => tour.IsPanelOpen ? Task.CompletedTask : tour.OpenPanelAsync(tour.Services.GetRequiredService<AppSettings>().LastTab, ct);
}

/// <summary>The strings of Notcho's own tours (CoreTours.resx).</summary>
sealed class CoreTours;

/// <summary>Watches the shortcut that opens All tabs from any app (<see cref="AppSettings.NotchMenuKey"/>), none to start with.</summary>
sealed class MenuKeyWatch(AppSettings settings, IServiceProvider services, IEnumerable<IGlobalKey> keys) : IChipLifecycle
{
    /// <summary>Whose key it is, among the keys watched (<see cref="IGlobalKey"/>).</summary>
    const string KeyOwner = "Notch.Menu";

    readonly IGlobalKey? key = keys.FirstOrDefault();

    public Task StartAsync(CancellationToken ct)
    {
        if (this.key != null)
            this.key.Changed += this.OnKey;
        settings.Changed += (_, name) =>
        {
            if (name == nameof(AppSettings.NotchMenuKey))
                this.Watch();
        };
        this.Watch();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        this.key?.Stop(KeyOwner);
        return Task.CompletedTask;
    }

    void Watch()
    {
        if (this.key is not { CanWatchShortcuts: true } global)
            return;
        if (KeyShortcuts.Normalise(settings.NotchMenuKey) is { } shortcut)
            global.Watch(KeyOwner, shortcut);
        else
            global.Stop(KeyOwner);
    }

    /// <summary>The notches are asked for only now: they're made after the chips.</summary>
    void OnKey(object? sender, GlobalKeyEventArgs e)
    {
        if (e.Owner == KeyOwner && e.Event == GlobalKeyEvent.Down)
        {
            Usage.Action("notch.menu", ("from", "key"));
            services.GetRequiredService<Notches>().ToggleMenu();
        }
    }
}

/// <summary>Keeps an earlier install's closed notch as it was when the default changed (see <see cref="AppSettings.SettlePeekItems"/>).</summary>
sealed class PeekItemsStart(AppSettings settings) : IChipLifecycle
{
    public Task StartAsync(CancellationToken ct)
    {
        settings.SettlePeekItems();
        return Task.CompletedTask;
    }
}

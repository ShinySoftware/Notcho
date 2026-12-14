using Shiny.Maui.Controls;
using Notcho.Services;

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
        chip.Item<MuteItem>();
        chip.Item<BatteryItem>();
        chip.Item<ClockItem>();
        chip.Item<LaunchersItem>();

        // Tours: the walkthrough, the panel held open while one runs, and Notcho's own first-run tour.
        chip.Notch<TourNotch>();
        chip.Services.AddSingleton<TourStart>();
        chip.Lifecycle<TourStart>(StartPhase.Late);
        chip.Tour("first-run", 1, t =>
        {
            t.Trigger = TourTrigger.FirstRun;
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

/// <summary>Keeps an earlier install's closed notch as it was when the default changed (see <see cref="AppSettings.SettlePeekItems"/>).</summary>
sealed class PeekItemsStart(AppSettings settings) : IChipLifecycle
{
    public Task StartAsync(CancellationToken ct)
    {
        settings.SettlePeekItems();
        return Task.CompletedTask;
    }
}

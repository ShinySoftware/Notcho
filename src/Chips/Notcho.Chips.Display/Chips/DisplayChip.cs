using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// Display: each monitor's brightness, contrast and resolution (tried for a few seconds before it's kept), and virtual
/// displays. In presentation mode, the resolutions a talk wants.
/// </summary>
public sealed class DisplayChip : NotchoChip
{
    public override string Id => "display";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddDisplayChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<DisplaySettings>();
        chip.Tab<DisplayTab>(t =>
        {
            t.Id = "Display";
            t.Symbol = "display";
            t.Name = sp => sp.GetRequiredService<DisplayChipLocalized>().Display;
            t.Keywords = sp => sp.GetRequiredService<DisplayChipLocalized>().DisplayKeywords;
            t.Group = TabGroup.System;
            t.GroupOrder = 4;
            t.RebuildOn<VirtualDisplayService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
        });
        chip.Notch<DisplayNotch>();
        chip.PresentationStep<DisplayPresentationStep>();
        chip.Services.AddSingleton<VirtualDisplaysStart>();
        chip.Lifecycle<VirtualDisplaysStart>();
        chip.Lifecycle<MonitorBrightness>();
    }
}

/// <summary>The virtual displays made again, as Notcho starts, when Settings has that on.</summary>
sealed class VirtualDisplaysStart(VirtualDisplayService displays) : IChipLifecycle
{
    public Task StartAsync(CancellationToken ct)
    {
        displays.Start();
        return Task.CompletedTask;
    }
}

/// <summary>
/// A resolution on trial holds the panel open until it's kept or put back; then it closes as it would have. A new
/// resolution's countdown, and the built-in panel's brightness following the keys, move every second on the tab.
/// </summary>
sealed class DisplayNotch(DisplayService display) : NotchBehaviour
{
    bool trial;

    public override void Attach(INotch notch) => this.On(h => display.Changed += h, h => display.Changed -= h, () =>
    {
        notch.Rebuild("Display");
        var trying = display.Pending != null;
        if (this.trial && !trying && notch.IsOpen && !notch.IsPointerOver)
            notch.CloseSoon();
        this.trial = trying;
    });

    public override bool HoldsOpen(INotch notch) => display.Pending != null;

    public override bool NeedsSeconds(INotch notch) => notch.IsShowing("Display");
}

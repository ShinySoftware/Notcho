using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>Processes: what's using the computer, sampled every second while the tab shows.</summary>
public sealed class ProcessesChip : NotchoChip
{
    public override string Id => "processes";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddProcessesChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Tab<ProcessesTab>(t =>
        {
            t.Id = "Processes";
            t.Symbol = "list.bullet.rectangle";
            t.Name = sp => sp.GetRequiredService<ProcessesChipLocalized>().Processes;
            t.Keywords = sp => sp.GetRequiredService<ProcessesChipLocalized>().ProcessesKeywords;
            t.About = sp => sp.GetRequiredService<ProcessesChipLocalized>().ProcessesAbout;
            t.Group = TabGroup.System;
            t.GroupOrder = 1;
            t.Cousin = "Stats";
        });
        chip.Notch<ProcessesNotch>();
    }
}

sealed class ProcessesNotch : NotchBehaviour
{
    public override void Attach(INotch notch) { }

    public override bool NeedsSeconds(INotch notch) => notch.IsShowing("Processes");
}

using Notcho.Platform;
using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// Ports: what's listening on this computer (on localhost or every interface), with each process and the project it was
/// started in; a server opened in the browser, its project shown in the file manager, or stopped. Read through the
/// head's <see cref="IListeningPorts"/> every few seconds while the tab shows; a head without one has no tab.
/// </summary>
public sealed class PortsChip : NotchoChip
{
    public const string TabId = "Ports";

    public override string Id => "ports";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddPortsChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Tab<PortsTab>(t =>
        {
            t.Id = TabId;
            // A part of Processes's tab, under its switch, rather than a row of its own.
            t.PartOf = "Processes";
            t.Symbol = "server.rack";
            t.Name = sp => sp.GetRequiredService<PortsChipLocalized>().Ports;
            t.Keywords = sp => sp.GetRequiredService<PortsChipLocalized>().PortsKeywords;
            t.About = sp => sp.GetRequiredService<PortsChipLocalized>().PortsAbout;
            t.Group = TabGroup.System;
            t.GroupOrder = 9;
            t.IsAvailable = sp => sp.GetRequiredService<PortsService>().IsSupported;
            t.OnOpen = sp => sp.GetRequiredService<PortsService>().Opened();
            t.RebuildOn<PortsService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
        });
        chip.Notch<PortsNotch>();
        // The Assistant lists what's listening, and with writing allowed stops a server through the tab's own stop.
        chip.AiTools<PortsAiTools>();
    }
}

/// <summary>The tab counts seconds while it shows, to read the list again every few.</summary>
sealed class PortsNotch : NotchBehaviour
{
    public override void Attach(INotch notch) { }

    public override bool NeedsSeconds(INotch notch) => notch.IsShowing(PortsChip.TabId);
}

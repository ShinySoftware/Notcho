using Notcho.Pages;
using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// Hosts: the system's hosts file, its entries turned on and off on the tab and added, edited and removed in Settings,
/// checked before anything is written, and saved with an administrator's rights through the head's
/// <see cref="Platform.IHostsWriter"/>, the file before kept as a backup beside it. Read on every head; saved where the
/// head has a writer.
/// </summary>
public sealed class HostsChip : NotchoChip
{
    public override string Id => "hosts";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddHostsChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<HostsSettings>();
        chip.Tab<HostsTab>(t =>
        {
            t.Id = HostsService.TabId;
            t.Symbol = "network";
            t.Name = sp => sp.GetRequiredService<HostsChipLocalized>().Hosts;
            t.Keywords = sp => sp.GetRequiredService<HostsChipLocalized>().HostsKeywords;
            t.About = sp => sp.GetRequiredService<HostsChipLocalized>().HostsAbout;
            t.Group = TabGroup.System;
            t.GroupOrder = 8;
            t.OnOpen = sp => sp.GetRequiredService<HostsService>().Refresh();
            t.RebuildOn<HostsService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
        });
        chip.SettingsPage<HostsPage>();
    }
}

using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// The disk map: what takes up the space in the home folder, a disk or a folder picked, measured only when Scan is
/// pressed, by the space each file really takes, and shown as a list to go down through (with a treemap of the folder
/// shown) and a filter by kind. A row can be shown in the file manager, or moved to the Trash after a confirmation where the
/// head can and the place isn't protected. Its tab is a part of the Clean tab, beside the disk space; plain file work, so
/// on every head. Nothing is stored.
/// </summary>
public sealed class DiskMapChip : NotchoChip
{
    public override string Id => "diskmap";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddDiskMapChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Tab<DiskMapTab>(t =>
        {
            t.Id = DiskMapService.TabId;
            // A part of the Clean tab (Tidy's, by id): Disk space, then this, then Keyboard and screen.
            t.PartOf = "Tidy";
            t.Symbol = "chart.pie.fill";
            t.Name = sp => sp.GetRequiredService<DiskMapChipLocalized>().DiskMap;
            t.Keywords = sp => sp.GetRequiredService<DiskMapChipLocalized>().DiskMapKeywords;
            t.About = sp => sp.GetRequiredService<DiskMapChipLocalized>().DiskMapAbout;
            t.Group = TabGroup.System;
            t.GroupOrder = 5;
            t.CanBeWidget = false;
            t.OnOpen = sp => sp.GetRequiredService<DiskMapService>().Opened();
            t.RebuildOn<DiskMapService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
        });
    }
}

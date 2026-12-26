using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// In Use: which programs have a file, a folder or a disk open, with the way to quit them and eject the disk. On Windows
/// that's what stops a file being deleted; on macOS and Linux, what stops a disk being ejected. Its tab lists the disks
/// that can be ejected, and anything dragged over the notch can be dropped on it to look at.
/// </summary>
public sealed class InUseChip : NotchoChip
{
    public override string Id => "inuse";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddInUseChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Tab<InUseTab>(t =>
        {
            t.Id = InUseService.TabId;
            // A part of Processes's tab, under its switch, rather than a row of its own.
            t.PartOf = "Processes";
            t.Symbol = "lock.open.fill";
            t.Name = sp => sp.GetRequiredService<InUseChipLocalized>().InUse;
            t.Keywords = sp => sp.GetRequiredService<InUseChipLocalized>().InUseKeywords;
            t.About = sp => sp.GetRequiredService<InUseChipLocalized>().InUseAbout;
            t.Group = TabGroup.System;
            t.GroupOrder = 8;
            t.Cousin = "Processes";
            t.IsAvailable = sp => sp.GetRequiredService<InUseService>().IsSupported;
            t.OnOpen = sp => sp.GetRequiredService<InUseService>().RefreshDisks();
            t.RebuildOn<InUseService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
        });
        chip.DropTarget<InUseDropTarget>();
    }
}

/// <summary>Files, folders or a disk dragged over the notch: dropped here, In Use shows what has them open.</summary>
sealed class InUseDropTarget(InUseService inUse, InUseChipLocalized l) : IFileDropTarget
{
    public string Id => "inuse";
    public int Order => 40;
    public string Symbol => "lock.open.fill";
    public Color Tint => Ui.Orange;
    public string Title => l.WhoHasIt;
    public string Detail => l.WhoHasItDetail;
    public bool Offers(IReadOnlyList<string> paths) => inUse.IsSupported && paths.Count > 0;

    public void Drop(IReadOnlyList<string> paths, INotch notch)
    {
        inUse.Look(paths);
        notch.Open(InUseService.TabId);
    }
}

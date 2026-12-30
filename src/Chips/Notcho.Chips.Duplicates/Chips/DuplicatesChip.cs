using Notcho.Pages;
using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// Duplicates: the same file found in more than one place in the folders the person picks, grouped with what each group
/// would free, the copies to go selected (one of each group always kept) and moved to the Trash only after a confirmation.
/// It scans only when asked. Its tab is a part of the Clean tab, beside the disk space; plain file work, so on every head,
/// with each head's <c>IFileIdentities</c> telling hard links (and, on a Mac, clones) from copies.
/// </summary>
public sealed class DuplicatesChip : NotchoChip
{
    public override string Id => "duplicates";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddDuplicatesChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<DuplicatesSettings>();
        chip.GuideStep(DuplicatesGuide.Scanned, GuideGoals.Tidy, s => s
            .New("8.3")
            .Order(2)
            .Title<DuplicatesChipLocalized>(l => l.GuideScan)
            .Detail<DuplicatesChipLocalized>(l => l.GuideScanDetail)
            .DoItOpens<DuplicatesChipLocalized>(l => l.GuideOpen, DuplicatesService.TabId));
        chip.Tab<DuplicatesTab>(t =>
        {
            t.Id = DuplicatesService.TabId;
            // A part of the Clean tab (Tidy's, by id), after the disk space, under its switch.
            t.PartOf = "Tidy";
            t.Symbol = "doc.on.doc";
            t.Name = sp => sp.GetRequiredService<DuplicatesChipLocalized>().Duplicates;
            t.Keywords = sp => sp.GetRequiredService<DuplicatesChipLocalized>().DuplicatesKeywords;
            t.About = sp => sp.GetRequiredService<DuplicatesChipLocalized>().DuplicatesAbout;
            t.Group = TabGroup.System;
            t.GroupOrder = 8;
            t.CanBeWidget = false;
            t.RebuildOn<DuplicatesService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
            t.RebuildOnSettings<DuplicatesSettings>(nameof(DuplicatesSettings.DuplicatesFolders), nameof(DuplicatesSettings.DuplicatesKeep), nameof(DuplicatesSettings.DuplicatesMinimumMegabytes));
        });
        chip.SettingsPage<DuplicatesPage>();
    }
}

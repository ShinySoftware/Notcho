using Notcho.Pages;
using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// Tidy: disk space back from what can be made again: projects' build output, Xcode's leftovers, developer caches, and
/// the system's temp files, Trash, crash reports and old caches, each ticked to clean and confirmed every time, measured
/// only when Scan is clicked. Automatic cleans set up in Settings run by themselves when due and the computer is idle. Its
/// tab, its page and the automatic cleans' lifecycle; plain file work, so on every head.
/// </summary>
public sealed class TidyChip : NotchoChip
{
    public override string Id => "tidy";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddTidyChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<TidySettings>();
        chip.GuideStep(TidyGuide.Scanned, GuideGoals.Tidy, s => s
            .Order(0)
            .Title<TidyChipLocalized>(l => l.GuideScan)
            .Detail<TidyChipLocalized>(l => l.GuideScanDetail)
            .DoItOpens<TidyChipLocalized>(l => l.GuideOpenTidy, TidyService.TabId));
        chip.GuideStep(TidyGuide.Automatic, GuideGoals.Tidy, s => s
            .New("7.0")
            .Order(1)
            .Title<TidyChipLocalized>(l => l.GuideAuto)
            .Detail<TidyChipLocalized>(l => l.GuideAutoDetail)
            .DoneWhen(sp => sp.GetRequiredService<TidySettings>().TidyJobs.Count > 0)
            .DoItSettings<TidyChipLocalized>(l => l.GuideSetUp, TidyService.TabId));
        chip.Tab<TidyTab>(t =>
        {
            t.Id = TidyService.TabId;
            t.Symbol = "externaldrive.fill";
            // Clean in the list, for both kinds of cleaning: this part is the disk space, Keyboard and screen beside it.
            t.Name = sp => sp.GetRequiredService<TidyChipLocalized>().CleanTab;
            t.PartName = sp => sp.GetRequiredService<TidyChipLocalized>().DiskSpace;
            t.Keywords = sp => sp.GetRequiredService<TidyChipLocalized>().TidyKeywords;
            t.About = sp => sp.GetRequiredService<TidyChipLocalized>().TidyAbout;
            t.Group = TabGroup.System;
            t.GroupOrder = 7;
            t.OnOpen = sp => sp.GetRequiredService<TidyService>().ShowHistory(false);
            t.RebuildOn<TidyService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
            t.RebuildOnSettings<TidySettings>(nameof(TidySettings.TidyFolders), nameof(TidySettings.TidyIgnored), nameof(TidySettings.TidyKeepDays), nameof(TidySettings.TidyChosen));
        });
        chip.SettingsPage<TidyPage>();
        chip.Lifecycle<TidyAutoClean>();
    }
}

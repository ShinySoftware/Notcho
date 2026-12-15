using Notcho.Pages;
using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// Tidy: disk space back from what can be made again: projects' build output, Xcode's leftovers, developer caches, and
/// the system's temp files, Trash, crash reports and old caches, each ticked to clean and confirmed every time. Its tab
/// and its page; plain file work, so on every head.
/// </summary>
public sealed class TidyChip : NotchoChip
{
    public override string Id => "tidy";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddTidyChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<TidySettings>();
        chip.Tab<TidyTab>(t =>
        {
            t.Id = TidyService.TabId;
            t.Symbol = "externaldrive.fill";
            t.Name = sp => sp.GetRequiredService<TidyChipLocalized>().Tidy;
            t.Keywords = sp => sp.GetRequiredService<TidyChipLocalized>().TidyKeywords;
            t.Group = TabGroup.System;
            t.GroupOrder = 7;
            t.OnOpen = sp => sp.GetRequiredService<TidyService>().ScanIfStale();
            t.RebuildOn<TidyService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
            t.RebuildOnSettings<TidySettings>(nameof(TidySettings.TidyFolders), nameof(TidySettings.TidyIgnored), nameof(TidySettings.TidyKeepDays), nameof(TidySettings.TidyChosen));
        });
        chip.SettingsPage<TidyPage>();
    }
}

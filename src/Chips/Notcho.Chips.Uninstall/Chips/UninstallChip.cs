using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// Apps: an uninstaller, as a part of the Clean tab beside the disk space. The installed apps with their sizes and when
/// they were last opened; one picked shows what it left in the Library (or Windows' app data), ticked by how sure that
/// is, and goes to the Trash with them, or only they go (Reset). The leftovers of apps already gone, on a Mac. Read through
/// the head's <see cref="Platform.IInstalledApps"/>: macOS and Windows, none on Linux, where package managers own it.
/// </summary>
public sealed class UninstallChip : NotchoChip
{
    public override string Id => "uninstall";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddUninstallChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Tab<UninstallTab>(t =>
        {
            t.Id = UninstallService.TabId;
            // A part of the Clean tab (Tidy's, by id), beside the disk space and the keyboard and screen, under its switch.
            t.PartOf = "Tidy";
            t.Symbol = "xmark.app";
            t.Name = sp => sp.GetRequiredService<UninstallChipLocalized>().Apps;
            t.Keywords = sp => sp.GetRequiredService<UninstallChipLocalized>().AppsKeywords;
            t.About = sp => sp.GetRequiredService<UninstallChipLocalized>().AppsAbout;
            t.Group = TabGroup.System;
            t.GroupOrder = 7;
            t.CanBeWidget = false;
            t.IsAvailable = sp => sp.GetRequiredService<UninstallService>().IsSupported;
            t.OnOpen = sp => sp.GetRequiredService<UninstallService>().Opened();
            t.RebuildOn<UninstallService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
        });
    }
}

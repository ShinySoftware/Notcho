using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>Units: converting between them, the last conversion kept.</summary>
public sealed class UnitsChip : NotchoChip
{
    public override string Id => "units";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddUnitsChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<UnitsSettings>();
        chip.Tab<UnitsTab>(t =>
        {
            t.Id = "Units";
            // A part of Calculator's tab, under its switch, rather than a row of its own.
            t.PartOf = "Calculator";
            t.Symbol = "ruler";
            t.Name = sp => sp.GetRequiredService<UnitsChipLocalized>().Units;
            t.Keywords = sp => sp.GetRequiredService<UnitsChipLocalized>().UnitsKeywords;
            t.About = sp => sp.GetRequiredService<UnitsChipLocalized>().UnitsAbout;
            t.Group = TabGroup.Tools;
            t.GroupOrder = 1;
            t.RebuildOn<UnitsService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
        });
        // Told when a backup is restored, so the tab shows (and keeps) the restored conversion.
        chip.Lifecycle<UnitsService>();
    }
}

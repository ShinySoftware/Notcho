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
            t.Symbol = "ruler";
            t.Name = sp => sp.GetRequiredService<UnitsChipLocalized>().Units;
            t.Group = TabGroup.Tools;
            t.GroupOrder = 1;
            t.RebuildOn<UnitsService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
        });
    }
}

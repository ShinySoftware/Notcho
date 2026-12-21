using Notcho.Pages;
using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>The calculator: its tab, its tape and its settings.</summary>
public sealed class CalculatorChip : NotchoChip
{
    public override string Id => "calculator";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddCalculatorChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<CalculatorSettings>();

        chip.Tab<CalculatorTab>(t =>
        {
            t.Id = "Calculator";
            t.Symbol = "plus.forwardslash.minus";
            t.Name = sp => sp.GetRequiredService<CalculatorPageLocalized>().Calculator;
            t.Keywords = sp => sp.GetRequiredService<CalculatorPageLocalized>().CalculatorKeywords;
            t.About = sp => sp.GetRequiredService<CalculatorPageLocalized>().CalculatorAbout;
            t.Group = TabGroup.Tools;
            t.GroupOrder = 0;
            t.StripByDefault = 6;
            t.RebuildOn<CalculatorService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
            t.RebuildOnSettings<CalculatorSettings>(nameof(CalculatorSettings.CalculatorGroupDigits), nameof(CalculatorSettings.CalculatorShowTape));
        });
        chip.SettingsPage<CalculatorPage>();
    }
}

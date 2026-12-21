using Notcho.Chips;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>Settings ▸ Calculator.</summary>
sealed class CalculatorPage(CalculatorSettings settings, CalculatorService calculator, Notcho.Pages.CalculatorPageLocalized l) : ChipSettingsPage
{
    readonly CalculatorPageLocalized l = l;

    public override string Id => "Calculator";
    public override string Title => this.l.Calculator;
    public override string Keywords => this.l.SettingsKeywords;
    public override string? Description => this.l.Description;
    public override SettingsGroup Group => SettingsGroup.Tools;
    public override int Order => 30;
    public override bool ShowsInPanel => true;

    public override void Build(IList<TableSection> sections, SettingsPageHost page) => sections.Add(this.CalculatorSection(settings, calculator));

    TableSection CalculatorSection(CalculatorSettings settings, CalculatorService calculator)
    {
        var section = Section(this.l.Calculator, this.l.CalculatorFooter);
        section.Cells.Add(Switch(this.l.GroupThousands, "textformat.123", Ui.Orange, settings.CalculatorGroupDigits, v => settings.CalculatorGroupDigits = v));
        section.Cells.Add(Switch(this.l.ShowHistory, "clock.arrow.circlepath", Ui.Teal, settings.CalculatorShowTape, v => settings.CalculatorShowTape = v));
        section.Cells.Add(Switch(this.l.CopyOnEquals, "doc.on.doc", Ui.Blue, settings.CalculatorCopyOnEquals, v => settings.CalculatorCopyOnEquals = v));
        section.Cells.Add(Button(this.l.ClearHistory, calculator.ClearTape));
        return section;
    }
}

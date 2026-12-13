using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using ButtonCell = Shiny.Maui.Controls.Cells.ButtonCell;
using CellBase = Shiny.Maui.Controls.Cells.CellBase;
using CustomCell = Shiny.Maui.Controls.Cells.CustomCell;
using EntryCell = Shiny.Maui.Controls.Cells.EntryCell;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using SwitchCell = Shiny.Maui.Controls.Cells.SwitchCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;
using Slider = Shiny.Maui.Controls.Slider;

namespace Notcho.Pages;

sealed class AwakePage : ChipSettingsPage
{
    readonly AwakeSettings settings;
    readonly AwakePageLocalized l;
    SettingsPageHost page = null!;

    public AwakePage(AwakeSettings settings, Notcho.Pages.AwakePageLocalized l)
    {
        this.settings = settings;
        this.l = l;
    }

    public override string Id => "KeepAwake";
    public override string Title => this.l.Awake;
    public override string Keywords => this.l.Keywords;
    public override string? Description => this.l.Description;
    public override SettingsGroup Group => SettingsGroup.Glance;
    public override int Order => 40;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.page = page;
        sections.Add(this.KeepAwakeSection(this.settings));
    }

    TableSection KeepAwakeSection(AwakeSettings settings)
    {
        var section = Section(this.l.Awake, this.l.KeepAwakeFooter);
        section.Cells.Add(Switch(this.l.KeepScreenOn, "display", Ui.Yellow, settings.AwakeKeepDisplayOn, v => settings.AwakeKeepDisplayOn = v));
        section.Cells.Add(Switch(this.l.AwakeOnLaunch, "power", Ui.Green, settings.AwakeOnLaunch, v => settings.AwakeOnLaunch = v));
        section.Cells.Add(Switch(this.l.AwakeCup, "cup.and.saucer.fill", Ui.Yellow, settings.AwakeShowInPeek, v => settings.AwakeShowInPeek = v));
        return section;
    }
}

using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>On air's page: what the lower third and the be-right-back card say (saved by Save), their look and shortcuts.</summary>
sealed class OnAirPage(OnAirSettings settings, Notcho.Services.Deck.IPressBindings presses, Notcho.Pages.OnAirPageLocalized l) : ChipSettingsPage
{
    /// <summary>What's typed and not saved yet, kept as the page is built again.</summary>
    static readonly SettingsForm form = new();

    SettingsPageHost page = null!;

    public override string Id => OnAirChip.TabId;
    public override string Title => l.OnAir;
    public override string Keywords => l.Keywords;
    public override string? Description => l.Description;
    public override SettingsGroup Group => SettingsGroup.Presenting;
    public override int Order => 40;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.page = page;
        form.Begin();
        sections.Add(this.LowerThirdSection());
        sections.Add(this.BrbSection());
        sections.Add(this.LookSection());
        if (presses.HasShortcuts)
            sections.Add(this.KeysSection());
    }

    TableSection LowerThirdSection()
    {
        var section = Section(l.LowerThird, l.LowerThirdFooter);
        section.Cells.Add(form.Entry("name", l.Name, settings.OnAirName, l.NamePlaceholder, v => settings.OnAirName = v));
        section.Cells.Add(form.Entry("title", l.SecondLine, settings.OnAirTitle, l.SecondLinePlaceholder, v => settings.OnAirTitle = v));
        form.AddSaveRow(section, this.page.RebuildPage);
        section.Cells.Add(ChoiceCell(l.Side, "arrow.left.and.right", Ui.Teal, [(OnAirSide.Left, l.Left), (OnAirSide.Right, l.Right)], settings.OnAirSide, v => settings.OnAirSide = v));
        return section;
    }

    TableSection BrbSection()
    {
        var section = Section(l.BeRightBack, l.BrbFooter);
        section.Cells.Add(form.Entry("message", l.Message, settings.OnAirBrbMessage, l.MessagePlaceholder, v => settings.OnAirBrbMessage = v));
        form.AddSaveRow(section, this.page.RebuildPage);
        var choices = OnAirSettings.BrbMinuteChoices.Select(m => (m, m == 0 ? l.NoCountdown : l.MinutesFormat(m))).ToList();
        section.Cells.Add(ChoiceCell(l.Countdown, "timer", Ui.Orange, choices, choices.Any(c => c.m == settings.OnAirBrbMinutes) ? settings.OnAirBrbMinutes : 5, v => settings.OnAirBrbMinutes = v));
        return section;
    }

    TableSection LookSection()
    {
        var section = Section(l.Look, null);
        List<(string, string)> colours = [(OnAirSettings.Colours[0], l.Pink), (OnAirSettings.Colours[1], l.Blue), (OnAirSettings.Colours[2], l.Orange), (OnAirSettings.Colours[3], l.Green), (OnAirSettings.Colours[4], l.Purple)];
        section.Cells.Add(ChoiceCell(l.Colour, "paintpalette.fill", Ui.Pink, colours, settings.OnAirColour, v => settings.OnAirColour = v));
        return section;
    }

    /// <summary>A shortcut for each card from any app, none to start with, never one another feature has.</summary>
    TableSection KeysSection()
    {
        var section = Section(l.Keys, l.KeysFooter);
        section.Cells.Add(KeysRow.Picker(presses, l.LowerThird, OnAirService.LowerThirdId, this.page.RebuildPage, held: false, shortcuts: OnAirSettings.LowerThirdKeyChoices, tint: Ui.Purple));
        section.Cells.Add(KeysRow.Picker(presses, l.BeRightBack, OnAirService.BrbId, this.page.RebuildPage, held: false, shortcuts: OnAirSettings.BrbKeyChoices, tint: Ui.Purple));
        return section;
    }
}

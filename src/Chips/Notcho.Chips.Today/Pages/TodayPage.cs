using System.Globalization;
using Notcho.Chips;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// Settings ▸ Today: when the end of the day's wrap-up is offered, or never. Its own page rather than a card on the tab,
/// which has no room to spare: the day fills it.
/// </summary>
sealed class TodayPage(TodaySettings settings, Notcho.Pages.TodayPageLocalized l) : ChipSettingsPage
{
    public override string Id => TodayService.TabId;
    public override string Title => l.Today;
    public override string Keywords => l.Keywords;
    public override string? Description => l.Description;
    public override SettingsGroup Group => SettingsGroup.Glance;
    public override int Order => 5;

    /// <summary>No text boxes: it shows in the panel wherever the panel is.</summary>
    public override bool ShowsInPanel => true;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        var culture = CultureInfo.CurrentCulture;
        var choices = DayWrapUp.Hours
            .Select(h => (h, new DateTime(2000, 1, 1, h, 0, 0).ToString(culture.DateTimeFormat.ShortTimePattern, culture)))
            .Prepend((DayWrapUp.Never, l.Never))
            .ToList();
        var section = Section(l.WrapUp, l.WrapUpFooter);
        section.Cells.Add(ChoiceCell(l.WrapUpFrom, "moon.stars.fill", Ui.Purple, choices, (int)Math.Round(settings.TodayWrapUpHour), h => settings.TodayWrapUpHour = h));
        sections.Add(section);
    }
}

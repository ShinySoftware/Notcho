using Notcho.Chips;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// Settings ▸ Presentation: what presentation mode does when it starts, each piece put back when it stops: a row (or a
/// section) from every chip with a step. It's started and stopped from the Deck tab's Present button, the Teleprompter's
/// and Keep Awake's, and the deck's Presentation mode key.
/// </summary>
sealed class PresentationPage(PresentationService presentation, Notcho.Pages.PresentationPageLocalized l) : ChipSettingsPage
{
    public const string PageId = "Presentation";

    public override string Id => PageId;
    public override string Title => l.CategoryPresentation;
    public override int Order => 150;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        sections.Add(this.ModeSection(page));
        var whenItStarts = Section(l.PresentWhenItStarts, presentation.IsOn ? l.PresentNextTime : null);
        sections.Add(whenItStarts);
        var settings = new PresentationSettings(PresentationService.Profile, presentation.IsOn, whenItStarts, sections, page);
        foreach (var step in presentation.Steps.OrderBy(s => s.SettingsOrder))
            step.BuildSettings(settings);
    }

    TableSection ModeSection(SettingsPageHost page)
    {
        var p = presentation;
        var section = Section(l.PresentModeTitle, l.PresentModeFooter);
        section.Cells.Add(Switch(p.IsOn ? l.PresentPresenting : l.PresentModeSwitch, "play.rectangle.fill", Ui.Orange, p.IsOn, on =>
        {
            if (on != p.IsOn)
                p.Toggle();
            page.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(400), page.RebuildPage);
        }));
        if (p.IsOn && p.Done.Count > 0)
            section.Cells.Add(new LabelCell { Title = l.PresentDone, ValueText = String.Join(" · ", p.Done), IsSelectable = false });
        foreach (var problem in p.IsOn ? p.Problems : [])
            section.Cells.Add(new LabelCell { Title = l.PresentCouldnt, ValueText = problem, IsSelectable = false });
        return section;
    }
}

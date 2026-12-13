using Notcho.Chips;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// Settings ▸ Presentation: the presentation modes, and what the one picked does when it starts, every chip's step (light
/// or dark, the desktop's icons and the Dock, Focus, the edge light, the lights, keeping awake, the displays' resolution),
/// as the Presentation tab has them.
/// The slide show's own settings are the Deck's (Settings ▸ Deck), with the phones that drive it.
/// </summary>
sealed class PresentationPage(PresentationService presentation, PresentationTabLocalized tab, Notcho.Pages.PresentationPageLocalized l, InviteScreens invite) : ChipSettingsPage
{
    public override string Id => "Presentation";
    public override string Title => l.Presentation;
    public override string Keywords => l.Keywords;
    public override string? Description => l.Description;
    public override SettingsGroup Group => SettingsGroup.Presenting;
    public override int Order => 25;
    public override bool IsShown => presentation.Steps.Count > 0;

    public override void Appearing(SettingsPageHost page) => presentation.Changed += this.OnChanged;

    public override void Disappearing() => presentation.Changed -= this.OnChanged;

    SettingsPageHost? page;

    // Turned on or off while the page is open: "applies next time" comes and goes.
    void OnChanged(object? sender, EventArgs e) => this.page?.Dispatcher.Dispatch(() => this.page.RebuildPage());

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.page = page;
        var on = presentation.IsOn;
        sections.Add(PresentModesSection.Build(presentation, tab, page.RebuildPage));
        var whenItStarts = Section(tab.PresentWhenItStarts, on ? tab.PresentNextTime : l.Footer);
        sections.Add(whenItStarts);
        var settings = new PresentationSettings(presentation.Running ?? presentation.Selected, on, whenItStarts, sections, page.RebuildPage, page.Dispatcher);
        foreach (var step in presentation.Steps.OrderBy(s => s.SettingsOrder))
            step.BuildSettings(settings);
        // The audience view's invite screen, for a lobby screen or the projector before the talk.
        if (invite.IsAvailable)
            sections.Add(InviteRow.Section(invite, () => page.Dispatcher.Dispatch(page.RebuildPage)));
    }
}

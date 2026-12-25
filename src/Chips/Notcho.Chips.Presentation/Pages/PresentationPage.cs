using Notcho.Chips;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// Settings ▸ Presentation: the presentation modes, and what the one picked does when it starts, every chip's step (light
/// or dark, the desktop's icons and the Dock, Focus, the edge light, the lights, keeping awake, the displays' resolution),
/// as the Presentation tab has them, the invite screen, the polls written before a talk (<see cref="PollsSections"/>), and live captions (<see cref="CaptionsSections"/>).
/// The slide show's own settings are the Deck's (Settings ▸ Deck), with the phones that drive it.
/// </summary>
sealed class PresentationPage(PresentationService presentation, PresentationTabLocalized tab, Notcho.Pages.PresentationPageLocalized l, InviteScreens invite, PollsSections polls, CaptionsSections captions) : ChipSettingsPage
{
    /// <summary>The page's id, which Settings is opened on (live captions' look and place too): never renamed.</summary>
    public const string PageId = "Presentation";

    public override string Id => PageId;
    public override string Title => l.Presentation;
    public override string Keywords => polls.IsShown ? l.Keywords + ", " + polls.Keywords : l.Keywords;
    public override string? Description => l.Description;
    public override SettingsGroup Group => SettingsGroup.Presenting;
    // The polls are typed in the poll editor, not here (see PollEditor); a mode's name is as it always was, in the panel.
    public override bool ShowsInPanel => true;
    public override int Order => 25;
    public override bool IsShown => presentation.Steps.Count > 0 || polls.IsShown;

    public override void Appearing(SettingsPageHost page)
    {
        presentation.Changed += this.OnChanged;
        if (captions.IsShown)
            captions.Appearing(page);
    }

    public override void Disappearing()
    {
        presentation.Changed -= this.OnChanged;
        captions.Disappearing();
    }

    SettingsPageHost? page;

    // Turned on or off while the page is open: "applies next time" comes and goes.
    void OnChanged(object? sender, EventArgs e) => this.page?.Dispatcher.Dispatch(() => this.page.RebuildPage());

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.page = page;
        // First, as they're only here: the modes and their steps are on the tab too.
        if (polls.IsShown)
            polls.Build(sections);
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
        // Live captions, for anyone in the room who can't hear: on with a slide show or by themselves.
        if (captions.IsShown)
            captions.Build(sections, page);
    }
}

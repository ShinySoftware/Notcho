using Notcho.Pages;
using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// Presentation mode: one switch over every chip's step (see <see cref="IPresentationStep"/>), its tab in the notch, its
/// keys, and the desktop's own steps (the appearance, the icons and the Dock, Focus, the edge light). What a Notcho that quit too soon left
/// changed is put back by the host, at launch, before any chip starts. Live captions are Presentation's too
/// (<see cref="CaptionsService"/>): what the presenter says written over the screen, for anyone in the room who can't
/// hear it, from the computer's microphone or a paired phone's, where the head has an overlay for them (macOS and Windows).
/// </summary>
public sealed class PresentationChip : NotchoChip
{
    public const string ChipId = "presentation";

    public override string Id => ChipId;

    public override void Configure(ChipBuilder chip)
    {
        chip.Requires(SpeechChip.ChipId);
        chip.Services.AddPresentationChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<DesktopSettings>();
        chip.GuideStep(PresentationGuide.Presented, GuideGoals.Present, s => s
            .Order(20)
            .Title<PresentationChipLocalized>(l => l.GuidePresent)
            .Detail<PresentationChipLocalized>(l => l.GuidePresentDetail)
            .DoItOpens<PresentationChipLocalized>(l => l.GuideOpenPresentation, "Presentation"));
        chip.GuideStep(CaptionsService.ShownStep, GuideGoals.Present, s => s
            .New("8.0")
            .Order(40)
            .Title<PresentationChipLocalized>(l => l.GuideCaptions)
            .Detail<PresentationChipLocalized>(l => l.GuideCaptionsDetail)
            .AvailableWhen(sp => sp.GetRequiredService<CaptionsService>().IsSupported)
            .DoItSettings<PresentationChipLocalized>(l => l.GuideOpenCaptions, PresentationPage.PageId));
        chip.Services.AddSingleton<IPresentationMode>(sp => sp.GetRequiredService<PresentationService>());
        chip.Services.AddSingleton<ISlideShows>(sp => sp.GetRequiredService<PresenterShowService>());
        chip.Tab((sp, host) => new PresentationTab(sp.GetRequiredService<PresentationService>(), sp.GetRequiredService<PresenterShowService>(), sp.GetRequiredService<IDispatcher>(), host.Rebuild,
            sp.GetRequiredService<PresentationTabLocalized>(), sp.GetRequiredService<SlideShowCardLocalized>(),
            sp.GetRequiredService<AudienceService>(), sp.GetRequiredService<PollEntry>(), sp.GetRequiredService<PollLibrary>(),
            () => sp.GetRequiredService<INotches>().OpenSettings(PollsPage.PageId), sp.GetRequiredService<AudienceCardLocalized>(),
            sp.GetRequiredService<CaptionsService>(), sp.GetRequiredService<DesktopSettings>(), () => sp.GetRequiredService<INotches>().OpenSettings(PresentationPage.PageId),
            sp.GetRequiredService<CaptionsCardLocalized>(), sp.GetRequiredService<InviteScreens>()), t =>
        {
            t.Id = "Presentation";
            t.Symbol = "play.rectangle.fill";
            t.Name = sp => sp.GetRequiredService<PresentationTabLocalized>().CategoryPresentation;
            t.Keywords = sp => sp.GetRequiredService<PresentationTabLocalized>().PresentationKeywords;
            t.About = sp => sp.GetRequiredService<PresentationTabLocalized>().PresentationAbout;
            t.Group = TabGroup.Now;
            t.GroupOrder = 7;
            // Its rows are Settings' rows, sized for the Settings window.
            t.Width = _ => SettingsKit.WindowWidth;
            t.CanBeWidget = false;
            t.RebuildOn<IPresentationMode>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
            // The deck card: opened, closed, started, ended. Not every slide: the card says only that a show runs.
            t.RebuildOn<PresenterShowService>((s, h) => s.DeckChanged += h, (s, h) => s.DeckChanged -= h);
            // The audience card: on or off, the public link, questions and votes (a few times a second at most).
            t.RebuildOn<AudienceService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
            // The saved polls on the audience card: written in Settings, or kept from the new poll form.
            t.RebuildOn<PollLibrary>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
            // The invite screen: up or away, its displays.
            t.RebuildOn<InviteScreens>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
            // Live captions' card: on or off, and what they're doing (never a word they hear).
            t.RebuildOn<CaptionsService>((s, h) => s.StatusChanged += h, (s, h) => s.StatusChanged -= h);
        });
        // Presentation mode's steps in the Settings window too, where people look for them; the slide show's display and
        // what paired phones may do with it go in Settings ▸ Deck, with the phone pages.
        chip.SettingsPage<PresentationPage>();
        // The audience view's polls, written before the talk: a page of their own, as each is a section.
        chip.SettingsPage<PollsPage>();
        chip.Services.AddSingleton<IAudienceSwitch>(sp => sp.GetRequiredService<AudienceService>());
        chip.Services.AddSingleton<IDeckSettingsSource, SlideShowDeckSettings>();
        chip.PresentationStep<AppearancePresentationStep>();
        chip.PresentationStep<HidePresentationStep>();
        chip.PresentationStep<FocusPresentationStep>();
        chip.PresentationStep<EdgeLightPresentationStep>();
        chip.PresentationStep<SlideShowPresentationStep>();
        chip.DropTarget<PresentDropTarget>();
        chip.Lifecycle<SlideShowLifecycle>();
        chip.Lifecycle<EdgeLightLifecycle>();
        chip.Lifecycle<AudienceLifecycle>();
        chip.UpdateBlocker<PresentationUpdateBlocker>();
        chip.DeckActions<PresentationDeckActions>();
        chip.DeckActions<PollDeckActions>();
        chip.DeckActions<InviteDeckActions>();
        // The phone's Prompter page, Slides mode: the show's notes and slides on the phone, its controls, and decks loaded
        // from the phone. The notch opens to the deck card when a phone loads one.
        chip.DeckPage<PresenterModule>();
        chip.Notch<PresentationNotch>();

        // Live captions: their ears, their Settings sections on Presentation's page, the closed notch's words while
        // they're up, and following Settings, the slide show and their shortcut from launch.
        chip.Services.AddSingleton<ICaptionsHearing, CaptionsHearing>();
        chip.Services.AddTransient<CaptionsSections>();
        chip.Item<CaptionsItem>();
        chip.Notch<CaptionsNotch>();
        chip.Services.AddSingleton<CaptionsLifecycle>();
        chip.Lifecycle<CaptionsLifecycle>();
    }
}

/// <summary>A phone loaded a deck: the notch opens on its card, as it does for a deck dropped on it.</summary>
sealed class PresentationNotch(PresenterShowService shows) : NotchBehaviour
{
    public override void Attach(INotch notch)
        => this.On(h => shows.OpenedFromPhone += h, h => shows.OpenedFromPhone -= h, () => notch.Open("Presentation"));
}

/// <summary>
/// A slide show running at quit ends with its windows, before the windows go. At start, decks a phone uploaded that
/// aren't recent any more (a Notcho that quit mid-way) are deleted.
/// </summary>
sealed class SlideShowLifecycle(PresenterShowService shows) : IChipLifecycle
{
    public Task StartAsync(CancellationToken ct)
    {
        shows.PrunePhoneDecks();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        shows.End();
        return Task.CompletedTask;
    }
}

/// <summary>The edge light goes out at quit, whatever turned it on.</summary>
sealed class EdgeLightLifecycle(EdgeLightService light) : IChipLifecycle
{
    public Task StartAsync(CancellationToken ct) => Task.CompletedTask;

    public Task StopAsync(CancellationToken ct)
    {
        light.Set(false);
        return Task.CompletedTask;
    }
}

/// <summary>
/// The audience view is never on at launch (nobody is let in until it's asked for), and goes off at quit with its public
/// link. A restored backup's choice of taking questions applies at once.
/// </summary>
sealed class AudienceLifecycle(AudienceService audience) : IChipLifecycle
{
    public Task StartAsync(CancellationToken ct) => Task.CompletedTask;

    public Task StopAsync(CancellationToken ct) => audience.StopAsync();

    public Task OnSettingsChangedAsync(SettingsChange change)
    {
        audience.ApplySettings();
        return Task.CompletedTask;
    }
}

/// <summary>Settings ▸ Deck: the slide show's screens, and notes and decks on paired phones.</summary>
sealed class SlideShowDeckSettings(PresenterShowService shows, SlideShowCardLocalized l) : IDeckSettingsSource
{
    public int Order => 10;

    // Only a head that can show slides has these settings (macOS for now).
    public bool IsShown => shows.CanPresent;

    public void Build(IList<Shiny.Maui.Controls.Sections.TableSection> sections, SettingsPageHost page)
    {
        foreach (var section in SlideShowCard.Settings(shows, l, () => page.Dispatcher.Dispatch(page.RebuildPage)))
            sections.Add(section);
    }
}

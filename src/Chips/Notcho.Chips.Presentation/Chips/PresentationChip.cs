using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// Presentation mode: one switch over every chip's step (see <see cref="IPresentationStep"/>), its tab in the notch, its
/// keys, and the desktop's own steps (the appearance, the icons and the Dock, Focus, the edge light). What a Notcho that quit too soon left
/// changed is put back by the host, at launch, before any chip starts.
/// </summary>
public sealed class PresentationChip : NotchoChip
{
    public const string ChipId = "presentation";

    public override string Id => ChipId;

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddPresentationChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<DesktopSettings>();
        chip.Services.AddSingleton<IPresentationMode>(sp => sp.GetRequiredService<PresentationService>());
        chip.Services.AddSingleton<ISlideShows>(sp => sp.GetRequiredService<PresenterShowService>());
        chip.Tab((sp, host) => new PresentationTab(sp.GetRequiredService<PresentationService>(), sp.GetRequiredService<PresenterShowService>(), sp.GetRequiredService<IDispatcher>(), host.Rebuild,
            sp.GetRequiredService<PresentationTabLocalized>(), sp.GetRequiredService<SlideShowCardLocalized>()), t =>
        {
            t.Id = "Presentation";
            t.Symbol = "play.rectangle.fill";
            t.Name = sp => sp.GetRequiredService<PresentationTabLocalized>().CategoryPresentation;
            t.Keywords = sp => sp.GetRequiredService<PresentationTabLocalized>().PresentationKeywords;
            t.Group = TabGroup.Now;
            t.GroupOrder = 7;
            // Its rows are Settings' rows, sized for the Settings window.
            t.Width = _ => SettingsKit.WindowWidth;
            t.CanBeWidget = false;
            t.RebuildOn<IPresentationMode>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
            // The deck card: opened, closed, started, ended. Not every slide: the card says only that a show runs.
            t.RebuildOn<PresenterShowService>((s, h) => s.DeckChanged += h, (s, h) => s.DeckChanged -= h);
        });
        chip.PresentationStep<AppearancePresentationStep>();
        chip.PresentationStep<HidePresentationStep>();
        chip.PresentationStep<FocusPresentationStep>();
        chip.PresentationStep<EdgeLightPresentationStep>();
        chip.PresentationStep<SlideShowPresentationStep>();
        chip.DropTarget<PresentDropTarget>();
        chip.Lifecycle<SlideShowLifecycle>();
        chip.Lifecycle<EdgeLightLifecycle>();
        chip.DeckActions<PresentationDeckActions>();
        // The phone's Prompter page, Slides mode: the show's notes and slides on the phone, its controls, and decks loaded
        // from the phone. The notch opens to the deck card when a phone loads one.
        chip.DeckPage<PresenterModule>();
        chip.Notch<PresentationNotch>();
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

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
        chip.Tab((sp, host) => new PresentationTab(sp.GetRequiredService<PresentationService>(), sp.GetRequiredService<IDispatcher>(), host.Rebuild, sp.GetRequiredService<PresentationTabLocalized>()), t =>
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
        });
        chip.PresentationStep<AppearancePresentationStep>();
        chip.PresentationStep<HidePresentationStep>();
        chip.PresentationStep<FocusPresentationStep>();
        chip.PresentationStep<EdgeLightPresentationStep>();
        chip.Lifecycle<EdgeLightLifecycle>();
        chip.DeckActions<PresentationDeckActions>();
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

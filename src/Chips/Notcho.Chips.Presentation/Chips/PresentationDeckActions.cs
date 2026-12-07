using Notcho.Services;
using Notcho.Services.Deck;
using static Notcho.Services.Deck.DeckKit;

namespace Notcho.Chips;

/// <summary>
/// Presentation mode's switch, the icons and the Dock on their own, and the brightness of Notcho's own edge light (keys
/// and a dial; only presentation mode turns it on). Ids are saved in deck layouts: never renamed. "edgelight.toggle" is
/// gone with the light's own switch, and a key saved with it shows as missing.
/// </summary>
sealed class PresentationDeckActions : IDeckActionSource
{
    readonly IReadOnlyList<DeckAction> actions;
    readonly IReadOnlyList<DeckDialAction> dials;

    public PresentationDeckActions(PresentationService presentation, PresentationDesktop desktop, EdgeLightService light, DesktopSettings settings, PresentationDeckActionsLocalized l)
    {
        presentation.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
        desktop.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
        light.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
        this.actions =
        [
            new DeckAction
            {
                Id = "present.mode", Name = l.PresentMode, Group = l.GroupPresent, Look = Look("window", "window", Orange, stateful: true),
                Run = (_, _) => Done(presentation.Toggle),
                State = _ => new DeckActionState(presentation.IsOn),
                Describe = _ => l.Present
            },
            new DeckAction
            {
                Id = "present.icons", Name = l.HideIcons, Group = l.GroupPresent, Look = Look("folder", "eye", Orange, stateful: true),
                Available = () => desktop.CanHideIcons,
                Run = (_, _) => Done(desktop.ToggleIcons),
                State = _ => new DeckActionState(desktop.IconsHidden),
                Describe = _ => l.Icons
            },
            new DeckAction
            {
                Id = "present.dock", Name = desktop.HideDockTitle, Group = l.GroupPresent, Look = Look("collapse", "expand", Orange, stateful: true),
                Available = () => desktop.CanHideDock,
                Run = (_, _) => Done(desktop.ToggleDock),
                State = _ => new DeckActionState(desktop.DockHidden),
                Describe = _ => desktop.DockLabel
            },
            new DeckAction
            {
                Id = "edgelight.brighter", Name = l.EdgeLightBrighter, Group = l.GroupPresent, Look = Look("sun", accent: Yellow),
                Available = () => light.IsAvailable,
                Run = (_, _) => Done(() => light.Nudge(EdgeLightService.Step)),
                Describe = _ => l.Brighter
            },
            new DeckAction
            {
                Id = "edgelight.dimmer", Name = l.EdgeLightDimmer, Group = l.GroupPresent, Look = Look("sun", accent: Yellow),
                Available = () => light.IsAvailable,
                Run = (_, _) => Done(() => light.Nudge(-EdgeLightService.Step)),
                Describe = _ => l.Dimmer
            }
        ];
        // Brightness in percent, of Notcho's own light; a press does nothing, as only presentation mode turns it on.
        this.dials =
        [
            new DeckDialAction
            {
                Id = "dial.edgelight", Name = l.EdgeLightBrightness, Look = Look("lightbulb", "lightbulb", Yellow, stateful: true),
                Available = () => light.IsAvailable,
                Minimum = () => Platform.EdgeLightLook.MinBrightness * 100, Maximum = () => 100, DefaultStep = 5,
                Value = () => Math.Round(settings.EdgeLightBrightness * 100),
                Format = v => $"{v:0}%",
                Set = v => Done(() => settings.EdgeLightBrightness = v / 100),
                IsActive = () => light.IsOn
            }
        ];
    }

    public IEnumerable<DeckDialAction> Dials => this.dials;

    public int Order => 85;

    public event EventHandler? Changed;

    public IEnumerable<DeckAction> Actions => this.actions;
}

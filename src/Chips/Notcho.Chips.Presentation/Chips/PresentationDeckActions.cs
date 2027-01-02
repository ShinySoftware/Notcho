using Notcho.Services;
using Notcho.Services.Deck;
using Notcho.Views;
using static Notcho.Services.Deck.DeckKit;

namespace Notcho.Chips;

/// <summary>
/// Presentation mode's switch, the icons and the Dock on their own, and the brightness of Notcho's own edge light (keys
/// and a dial; only presentation mode turns it on), the audience view with its code on the slides, and live captions, lit
/// while they're up. Ids are saved in
/// deck layouts: never renamed. "edgelight.toggle" is
/// gone with the light's own switch, and a key saved with it shows as missing.
/// </summary>
sealed class PresentationDeckActions : IDeckActionSource
{
    /// <summary>Live captions on and off, saved in deck layouts and bindings as its key and button were: never renamed.</summary>
    public const string CaptionsId = "presentation.captions";

    /// <summary>Live captions on and off, saying while they're up whether a phone is talking to them; a button lit while they're up.</summary>
    public static DeckAction Captions(CaptionsService captions, PresentationDeckActionsLocalized l) => new()
    {
        Id = CaptionsId, Name = l.LiveCaptions, Group = l.GroupPresent, Look = Look("message", "message", Yellow, stateful: true),
        Available = () => captions.IsSupported,
        Run = (_, _) => captions.ToggleAsync(),
        State = _ => captions.IsOn ? new DeckActionState(true, captions.FromPhone ? l.CaptionsFromPhone : l.CaptionsOn) : DeckActionState.Off,
        Button = _ => new ActionButton("captions.bubble", Ui.Yellow),
        Describe = _ => l.Captions
    };

    readonly IReadOnlyList<DeckAction> actions;
    readonly IReadOnlyList<DeckDialAction> dials;

    public PresentationDeckActions(PresentationService presentation, PresentationDesktop desktop, EdgeLightService light, DesktopSettings settings, AudienceService audience, CaptionsService captions, PresentationDeckActionsLocalized l)
    {
        presentation.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
        audience.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
        desktop.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
        light.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
        captions.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
        this.actions =
        [
            // Which mode it starts: the first ("default") for a key saved before there were modes. While another mode runs,
            // a press stops that one (everything put back); the next starts this key's.
            new DeckAction
            {
                Id = "present.mode", Name = l.PresentMode, Group = l.GroupPresent, Look = Look("rocket", "rocket", Orange, stateful: true),
                Parameters =
                [
                    new DeckParameter(ModeParameter, l.Mode, DeckParameterKind.Choice, PresentationProfiles.Default)
                    {
                        Choices = () => presentation.Modes.Select(m => new DeckChoice(m.Id, m.Name)).ToList()
                    }
                ],
                Run = (k, _) => Done(() => presentation.Toggle(ModeOf(k))),
                State = k => new DeckActionState(presentation.IsOn && presentation.Running == ModeOf(k)),
                Describe = k => ModeOf(k) == PresentationProfiles.Default ? l.Present : presentation.NameOf(ModeOf(k))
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
            },
            // The audience view: on or off, and its code over the slides (turning it on first if it's off).
            new DeckAction
            {
                Id = "presentation.audience", Name = l.AudienceView, Group = l.GroupPresent, Look = Look("user", "user", Green, stateful: true),
                Available = () => audience.IsAvailable,
                Run = (_, _) => audience.ToggleAsync(),
                State = _ => new DeckActionState(audience.IsRunning),
                Describe = _ => l.Audience
            },
            new DeckAction
            {
                Id = "presentation.audienceqr", Name = l.AudienceCode, Group = l.GroupPresent, Look = Look("share", "share", Yellow, stateful: true),
                Available = () => audience.IsAvailable,
                Run = (_, _) => audience.ToggleCodeAsync(),
                State = _ => new DeckActionState(audience.Room.Screen == AudienceScreen.Code),
                Describe = _ => l.Code
            },
            Captions(captions, l)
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

    /// <summary>The mode key's parameter, saved in deck layouts: never renamed.</summary>
    public const string ModeParameter = "profile";

    /// <summary>The mode a key starts: its own, or the first for a key saved before there were modes.</summary>
    public static string ModeOf(Deck.DeckKey key) => key.Parameter(ModeParameter) is { Length: > 0 } mode ? mode : PresentationProfiles.Default;

    public IEnumerable<DeckDialAction> Dials => this.dials;

    public int Order => 85;

    public event EventHandler? Changed;

    public IEnumerable<DeckAction> Actions => this.actions;
}

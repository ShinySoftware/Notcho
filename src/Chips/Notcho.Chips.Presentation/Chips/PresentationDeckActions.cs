using Notcho.Services;
using Notcho.Services.Deck;
using static Notcho.Services.Deck.DeckKit;

namespace Notcho.Chips;

/// <summary>Presentation mode's switch, and the icons and the Dock on their own. Ids are saved in deck layouts: never renamed.</summary>
sealed class PresentationDeckActions : IDeckActionSource
{
    readonly IReadOnlyList<DeckAction> actions;

    public PresentationDeckActions(PresentationService presentation, PresentationDesktop desktop, PresentationDeckActionsLocalized l)
    {
        presentation.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
        desktop.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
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
            }
        ];
    }

    public int Order => 85;

    public event EventHandler? Changed;

    public IEnumerable<DeckAction> Actions => this.actions;
}

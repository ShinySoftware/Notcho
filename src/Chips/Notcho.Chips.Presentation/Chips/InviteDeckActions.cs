using Notcho.Services;
using Notcho.Services.Deck;
using static Notcho.Services.Deck.DeckKit;

namespace Notcho.Chips;

/// <summary>
/// The invite screen on a deck key: up on its displays (turning the audience view on first when it's off), or away. Its
/// id is saved in deck layouts: never renamed.
/// </summary>
sealed class InviteDeckActions : IDeckActionSource
{
    readonly IReadOnlyList<DeckAction> actions;

    public InviteDeckActions(InviteScreens invite, PresentationDeckActionsLocalized group, InviteDeckActionsLocalized l)
    {
        invite.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
        this.actions =
        [
            new DeckAction
            {
                Id = "presentation.invite", Name = l.ShowInvite, Group = group.GroupPresent, Look = Look("share", "share", Yellow, stateful: true),
                Available = () => invite.IsAvailable,
                Run = (_, _) => invite.ToggleAsync(),
                State = _ => new DeckActionState(invite.IsOn),
                Describe = _ => l.Invite
            }
        ];
    }

    public int Order => 87;

    public event EventHandler? Changed;

    public IEnumerable<DeckAction> Actions => this.actions;
}

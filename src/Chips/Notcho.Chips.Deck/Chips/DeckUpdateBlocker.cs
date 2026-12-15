using Notcho.Services.Deck;

namespace Notcho.Chips;

/// <summary>An automatic update waits while a phone is connected to the Deck: restarting would drop it mid-use.</summary>
sealed class DeckUpdateBlocker(DeckRemote remote, DeckUpdateBlockerLocalized l) : IUpdateBlocker
{
    public string? Blocking => remote.ConnectedCount > 0 ? l.PhoneConnected : null;
}

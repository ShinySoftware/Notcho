namespace Notcho.Deck.Web;

/// <summary>
/// A page's view of the deck's stream of changes, registered by its library as a scoped service. The session creates
/// every one when it starts, so a page that isn't showing still keeps up and is current when it opens again.
/// </summary>
public interface IDeckEvents
{
    /// <summary>A fresh deck was fetched (connecting, reconnecting, or a layout change): anything kept from before is stale.</summary>
    void OnDeck(DeckView deck);

    /// <summary>An event the session doesn't handle itself (pairing, layout and pages are its own).</summary>
    /// <returns>Whether something changed that the page shows.</returns>
    bool OnEvent(string name, string data);
}

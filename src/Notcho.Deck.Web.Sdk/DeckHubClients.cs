using Shiny.UniversalHubs;

namespace Notcho.Deck.Web;

public static class DeckHubClients
{
    /// <summary>
    /// A page's hub client as every page has it: over HTTP by address only (the computer the page came from; a browser has
    /// no mDNS), the WebSocket first, and the hub's event stream with POSTs when the WebSocket won't open. iOS loads the page
    /// from a computer whose certificate was only accepted ("visit this website"), and its fetches and event streams, but
    /// refuses a WebSocket to it; the fallback keeps the page working until the certificate is trusted.
    /// </summary>
    public static UniversalHubClientOptions UseDeckHttp(this UniversalHubClientOptions options)
        => options.UseHttp(configure: h => h.FallbackToServerSentEvents = true);
}

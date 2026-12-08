using Notcho.Deck.Web.Services;

namespace Notcho.Deck.Web;

/// <summary>
/// What a page knows of the session, handed to it as a cascading value (<c>[CascadingParameter] DeckPageContext</c>).
/// A page that takes it is drawn again whenever the session changes; one that doesn't is left alone.
/// </summary>
public sealed class DeckPageContext(DeckSession session, DeckPageInfo page)
{
    public DeckPageInfo Page => page;

    public bool IsConnected => session.IsConnected;

    /// <summary>The deck as last fetched; the app only shows a page once there is one.</summary>
    public DeckView? Deck => session.Deck;

    public string? ComputerName => session.Deck?.ComputerName;

    public string? DeviceId => session.Client.DeviceId;

    /// <summary>The device client, already carrying this phone's token.</summary>
    public DeckClient Client => session.Client;

    /// <summary>Whether the computer shows one of the page's modules (all of them until it says).</summary>
    public bool IsShown(string module) => session.ShownModules == null || session.ShownModules.Contains(module);
}

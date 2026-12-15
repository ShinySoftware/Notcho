using Notcho.Deck.Web.Services;

namespace Notcho.Deck.Web;

/// <summary>
/// What a page knows of the session, handed to it as a cascading value (<c>[CascadingParameter] DeckPageContext</c>).
/// A page that takes it is drawn again whenever the session changes; one that doesn't is left alone.
/// </summary>
public sealed class DeckPageContext(DeckSession session, DeckPageInfo page, bool isSecond = false)
{
    /// <summary>The second pane's own title, over it in split view, as <see cref="DeckBar.TitleSection"/> is the bar's.</summary>
    public const string SecondTitleSection = "notcho-deck-second-title";

    public DeckPageInfo Page => page;

    /// <summary>
    /// Whether the page is in split view's second pane, beside the one the bar picks. A page is never in both at once.
    /// </summary>
    public bool IsSecond => isSecond;

    /// <summary>
    /// Where the page puts a title of its own (Keys: a folder's name and the way back), with a <c>SectionContent</c> of
    /// this name: the bar's title, or the second pane's in split view, so the two pages never write over each other.
    /// </summary>
    public string TitleSection => isSecond ? SecondTitleSection : DeckBar.TitleSection;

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

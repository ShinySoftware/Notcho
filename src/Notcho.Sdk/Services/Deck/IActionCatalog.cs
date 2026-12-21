namespace Notcho.Services.Deck;

/// <summary>
/// Every action the Deck knows, its own (sound, brightness, the slide keys) and every chip's: what the notch's menu
/// finds and does without a key for it. The Deck chip's; a Notcho without it finds the chips' own actions only.
/// </summary>
public interface IActionCatalog
{
    IReadOnlyCollection<DeckAction> Actions { get; }
}

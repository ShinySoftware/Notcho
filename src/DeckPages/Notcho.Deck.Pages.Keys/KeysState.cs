using System.Text.Json;
using Notcho.Deck.Web;

namespace Notcho.Deck.Pages.Keys;

/// <summary>
/// What the Deck page keeps while another page shows: the folder it's in, and the keys' and dials' live states since the
/// deck was last fetched. Created with the session, so a state that changes while the Remote shows is there on the way back.
/// </summary>
sealed class KeysState : IDeckEvents
{
    public string? FolderId { get; set; }

    public Dictionary<string, StateEvent> States { get; } = new();

    public Dictionary<string, DialEvent> DialValues { get; } = new();

    public void OnDeck(DeckView deck)
    {
        this.States.Clear();
        this.DialValues.Clear();
        if (deck.Folders.All(f => f.Id != this.FolderId))
            this.FolderId = deck.RootId;
    }

    public bool OnEvent(string name, string data)
    {
        switch (name)
        {
            case DeckEvents.State when JsonSerializer.Deserialize(data, DeckJson.Default.StateEvent) is { } state:
                this.States[state.Id] = state;
                return true;
            case DeckEvents.Dial when JsonSerializer.Deserialize(data, DeckJson.Default.DialEvent) is { } dial:
                this.DialValues[dial.Id] = dial;
                return true;
            default:
                return false;
        }
    }
}

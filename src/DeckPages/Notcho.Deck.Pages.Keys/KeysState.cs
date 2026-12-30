namespace Notcho.Deck.Pages.Keys;

/// <summary>
/// What the Deck page keeps while another page shows: the deck as the keys module last gave it, the folder it's in, and
/// the keys' and dials' live states since. Created with the session, so the deck is there at once on the way back, while
/// the page's line joins again for where it stands now.
/// </summary>
sealed class KeysState
{
    public DeckView? Deck { get; private set; }

    public string? FolderId { get; set; }

    public Dictionary<string, StateEvent> States { get; } = new();

    public Dictionary<string, DialEvent> DialValues { get; } = new();

    /// <summary>The whole deck: on joining and when its layout changes. The states it carries are the newest.</summary>
    public void OnDeck(DeckView deck)
    {
        this.Deck = deck;
        this.States.Clear();
        this.DialValues.Clear();
        if (deck.Folders.All(f => f.Id != this.FolderId))
            this.FolderId = deck.RootId;
    }

    public void OnState(StateEvent state) => this.States[state.Id] = state;

    public void OnDial(DialEvent dial) => this.DialValues[dial.Id] = dial;
}

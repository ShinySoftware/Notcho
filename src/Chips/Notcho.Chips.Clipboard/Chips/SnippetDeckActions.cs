using Notcho.Services;
using Notcho.Services.Deck;
using static Notcho.Services.Deck.DeckKit;

namespace Notcho.Chips;

/// <summary>
/// Clipboard's key: pastes one of the snippets into the app in front, chosen by its name or abbreviation typed into the
/// key (the deck's parameters are text; a snippet's id is kept out of sight). Ids are saved in deck layouts: never renamed.
/// </summary>
sealed class SnippetDeckActions : IDeckActionSource
{
    /// <summary>The key's parameter: the snippet's name or abbreviation.</summary>
    const string SnippetParameter = "snippet";

    readonly SnippetService snippets;
    readonly SnippetDeckActionsLocalized l;
    readonly IReadOnlyList<DeckAction> actions;

    public SnippetDeckActions(SnippetService snippets, SnippetDeckActionsLocalized l)
    {
        this.snippets = snippets;
        this.l = l;
        this.actions = this.Build().ToList();
        snippets.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public int Order => 62;

    public event EventHandler? Changed;

    public IEnumerable<DeckAction> Actions => this.actions;

    IEnumerable<DeckAction> Build()
    {
        yield return new DeckAction
        {
            Id = "clipboard.pastesnippet", Name = this.l.PasteSnippet, Group = this.l.GroupClipboard, Look = Look(Icon("clipboard-paste", "file-text")),
            Parameters = [new DeckParameter(SnippetParameter, this.l.SnippetName, DeckParameterKind.Text, this.snippets.Snippets.FirstOrDefault()?.Title ?? "")],
            Available = () => this.snippets.CanPaste,
            Run = (key, _) => this.snippets.FindForKey(key.Parameter(SnippetParameter)) is { } snippet ? this.snippets.PasteAsync(snippet) : Task.CompletedTask,
            Describe = key => this.snippets.FindForKey(key.Parameter(SnippetParameter))?.Title ?? this.l.Snippet
        };
    }
}

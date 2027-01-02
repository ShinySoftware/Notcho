using Notcho.Services;
using Notcho.Services.Deck;
using static Notcho.Services.Deck.DeckKit;

namespace Notcho.Chips;

/// <summary>
/// Rewriting the text picked in the app in front, concise or professional, with the Assistant's service. One action with
/// the style picked in the editor; its id and the styles' names are saved in deck layouts and key bindings: never renamed.
/// </summary>
sealed class RewriteDeckActions(RewriteService rewrite, RewriteDeckActionsLocalized l) : IDeckActionSource
{
    public const string RewriteId = "translation.rewrite";
    public const string StyleParameter = "style";

    public int Order => 48;

    public event EventHandler? Changed
    {
        add { }
        remove { }
    }

    public IEnumerable<DeckAction> Actions =>
    [
        new DeckAction
        {
            Id = RewriteId, Name = l.Rewrite, Group = l.Group, Look = Look("edit", null, Yellow),
            Parameters =
            [
                new DeckParameter(StyleParameter, l.Style, DeckParameterKind.Choice, nameof(RewriteStyle.Concise))
                {
                    Choices = () => [new DeckChoice(nameof(RewriteStyle.Concise), l.Concise), new DeckChoice(nameof(RewriteStyle.Professional), l.Professional)]
                }
            ],
            Available = () => rewrite.IsAvailable,
            Run = (k, ct) => rewrite.RewriteAsync(RewriteRules.StyleOf(k.Parameter(StyleParameter)), ct),
            Describe = k => RewriteRules.StyleOf(k.Parameter(StyleParameter)) == RewriteStyle.Professional ? $"{l.Rewrite}: {l.Professional}" : $"{l.Rewrite}: {l.Concise}"
        }
    ];

    public IEnumerable<DeckDialAction> Dials => [];
}

using Notcho.Services;
using Notcho.Services.Deck;
using static Notcho.Services.Deck.DeckKit;

namespace Notcho.Chips;

/// <summary>
/// Dictation's keys: a deck key can't be held, so it starts hands-free listening, and a second press types what was said.
/// Ids are saved in deck layouts: never renamed.
/// </summary>
sealed class DictationDeckActions : IDeckActionSource
{
    readonly VoiceTypingService dictation;
    readonly DictationDeckActionsLocalized l;
    readonly IReadOnlyList<DeckAction> actions;

    public DictationDeckActions(VoiceTypingService dictation, DictationDeckActionsLocalized l)
    {
        this.dictation = dictation;
        this.l = l;
        this.actions = this.Build().ToList();
        dictation.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public int Order => 60;

    public event EventHandler? Changed;

    public IEnumerable<DeckAction> Actions => this.actions;

    IEnumerable<DeckAction> Build()
    {
        yield return new DeckAction
        {
            Id = "dictation.toggle", Name = this.l.DictationToggle, Group = this.l.GroupDictation, Look = Look("microphone", "microphone", Red, stateful: true),
            Available = () => this.dictation.IsSupported,
            Run = (_, _) => this.dictation.ToggleHandsFreeAsync(),
            State = _ => new DeckActionState(this.dictation.State == VoiceTypingState.Listening),
            Describe = _ => this.l.Dictate
        };
        yield return new DeckAction
        {
            Id = "dictation.pastelast", Name = this.l.DictationPasteLast, Group = this.l.GroupDictation, Look = Look("file-text"),
            Available = () => this.dictation.IsSupported,
            Run = (_, _) => this.dictation.PasteLastAsync(),
            Describe = _ => this.l.PasteLast
        };

    }
}

using Notcho.Services;
using Notcho.Services.Deck;
using static Notcho.Services.Deck.DeckKit;

namespace Notcho.Chips;

/// <summary>
/// Dictation's keys: <c>dictation.talk</c>, held to talk as Dictation's own key is (a tap of it as that key's tap), and
/// <c>dictation.toggle</c>, for a deck key that can't be held, which starts hands-free listening, a second press typing
/// what was said. Ids are saved in deck layouts: never renamed.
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
            Id = "dictation.talk", Name = this.l.DictationTalk, Group = this.l.GroupDictation, Look = Look("microphone", "microphone", Red, stateful: true),
            Available = () => this.dictation.IsSupported,
            PressStyle = _ => DeckPressStyle.Hold,
            Hold = (_, ct) => this.dictation.HoldAsync(ct),
            Run = (_, _) => this.dictation.TapAsync(),
            Escape = _ => Done(this.dictation.Cancel),
            State = _ => new DeckActionState(this.dictation.State == VoiceTypingState.Listening),
            Describe = _ => this.l.Dictate
        };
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

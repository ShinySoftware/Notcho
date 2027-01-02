using Notcho.Services;
using Notcho.Services.Deck;
using Notcho.Views;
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
            Id = VoiceTypingService.TalkId, Name = this.l.DictationTalk, Group = this.l.GroupDictation, Look = Look("microphone", "microphone", Red, stateful: true),
            Available = () => this.dictation.IsSupported,
            // Its keys are watched only while Dictation is on, as its key always was.
            Pressable = _ => this.dictation.IsOn,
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
            // Its button folds the panel away as it starts listening, so the words go to the app in front.
            Button = _ => new ActionButton("mic.fill", Ui.Red),
            FoldsPanel = true,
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

/// <summary>
/// Dictation's key (<see cref="DictationSettings.VoiceTypingKey"/>, the head's default when none was picked, as it was
/// watched) as a binding of <c>dictation.talk</c>.
/// </summary>
sealed class DictationPressMigration(DictationSettings settings) : IPressMigration
{
    public string ChipId => "dictation";

    /// <summary>First: the Assistant's key starts as the same one, and the key is Dictation's where both had it.</summary>
    public int Order => 0;

    public IReadOnlyList<string> Settings => [nameof(DictationSettings.VoiceTypingKey)];

    public IEnumerable<MovedBinding> Move(PressKeysHere here)
    {
        var stored = settings.VoiceTypingKey;
        var key = here.Keys.Count > 0 ? KeyBinding.Resolve(stored, here.Keys).Name : KeyBinding.Find(stored)?.Name;
        return key == null ? [] : [MovedBinding.ForKey(key, VoiceTypingService.TalkId)];
    }
}

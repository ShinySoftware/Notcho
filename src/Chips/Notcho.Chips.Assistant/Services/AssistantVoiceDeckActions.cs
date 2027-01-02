using Notcho.Services.Deck;
using static Notcho.Services.Deck.DeckKit;

namespace Notcho.Services;

/// <summary>
/// <c>assistant.talk</c>: push to talk on the conversation the tab has open, held (talking while down, the phrase ended on
/// the way up) or tapped (talking until a pause, as the Assistant's key does). It takes its turn through
/// <see cref="VoiceInputs"/> whatever pressed it. Its id is saved in deck layouts: never renamed.
/// </summary>
sealed class AssistantVoiceDeckActions : IDeckActionSource
{
    public const string TalkId = "assistant.talk";

    readonly IReadOnlyList<DeckAction> actions;

    public AssistantVoiceDeckActions(AssistantVoice voice, AssistantSettings settings, AssistantVoiceDeckActionsLocalized l)
    {
        this.actions =
        [
            new DeckAction
            {
                Id = TalkId,
                Name = l.Talk,
                Group = l.Group,
                Look = Look("microphone", "microphone", Blue, stateful: true),
                // Talking needs no key of this computer's: only the voice turned on in Settings.
                Available = () => settings.AssistantVoiceOn,
                PressStyle = _ => DeckPressStyle.Hold,
                Hold = (_, ct) => voice.HoldAsync(ct),
                Run = (_, _) => voice.TapAsync(),
                Escape = _ => voice.EscapeAsync(),
                State = _ => new DeckActionState(voice.State is Shiny.AiConversation.Voice.VoiceState.Listening),
                Describe = _ => l.TalkLabel
            }
        ];
        voice.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public int Order => 94;

    public IEnumerable<DeckAction> Actions => this.actions;

    public event EventHandler? Changed;
}

/// <summary>
/// The Assistant's key (<see cref="AssistantSettings.AssistantVoiceKey"/>, the head's default when none was picked, as it
/// was watched) as a binding of <c>assistant.talk</c> that taps on the way down, as the key always did.
/// </summary>
sealed class AssistantPressMigration(AssistantSettings settings) : IPressMigration
{
    public string ChipId => "assistant";

    public IReadOnlyList<string> Settings => [nameof(AssistantSettings.AssistantVoiceKey)];

    public IEnumerable<MovedBinding> Move(PressKeysHere here)
    {
        var stored = settings.AssistantVoiceKey;
        settings.AssistantVoiceKey = "";
        // Its default is the head's first key, which Dictation has too: the key it was watched on, only while it was on.
        var key = here.Keys.Count > 0 ? KeyBinding.Resolve(stored, here.Keys).Name : KeyBinding.Find(stored)?.Name;
        if (stored.Length == 0 && !settings.AssistantVoiceOn)
            key = null;
        return key == null ? [] : [MovedBinding.ForKey(key, AssistantVoiceDeckActions.TalkId, new Dictionary<string, string> { [PressRules.StyleParameter] = nameof(DeckPressStyle.Tap) })];
    }
}

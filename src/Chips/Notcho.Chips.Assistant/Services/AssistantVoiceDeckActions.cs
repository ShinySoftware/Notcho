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

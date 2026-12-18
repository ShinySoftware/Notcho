using Shiny;

namespace Notcho.Chips;

/// <summary>
/// A feature that listens when something starts it: its own key (Dictation, the Assistant's voice), or a paired phone
/// that's the microphone (<see cref="CanStartRemotely"/>: Dictation, the Assistant's voice, live captions). Hearing itself
/// is shared: any number of features listen at once through speech to text's one listening, each hearing every word.
/// Only the push-to-talk ones take turns, as what's said is for one of them: the key pressed last has it
/// (<see cref="VoiceInputs.TakeAsync"/>), and the one that had it lets go first (<see cref="LetGoAsync"/>).
/// </summary>
public interface IVoiceInput
{
    /// <summary>Lower case, unique, never renamed: sent to the phone's Microphone page, and in the logs.</summary>
    string Id { get; }

    /// <summary>
    /// Listening for what started it now (the key's words, a reply the microphone hears, or the phone that started it):
    /// one that isn't is never asked to let go, and a phone it was started from is let go of.
    /// </summary>
    bool IsListening { get; }

    /// <summary>
    /// Another push-to-talk feature's key was pressed: stop listening without losing anything (Dictation types what it
    /// has, the Assistant stops reading its reply and closes the microphone until its key is pressed again). Only ever
    /// asked of an input that took its turn through <see cref="VoiceInputs.TakeAsync"/>; nothing for one that doesn't.
    /// </summary>
    Task LetGoAsync() => Task.CompletedTask;

    /// <summary>
    /// What the phone's Microphone page calls it, in Notcho's language. Only read for an input that
    /// <see cref="CanStartRemotely"/>.
    /// </summary>
    string Name => this.Id;

    /// <summary>
    /// It can be started without its key, from a paired phone that's the microphone (the Deck's Microphone page): false
    /// for an input that only ever listens on its own key, which is every one that doesn't say otherwise.
    /// </summary>
    bool CanStartRemotely => false;

    /// <summary>
    /// Where the phone's Microphone page lists it among the inputs that <see cref="CanStartRemotely"/>: lower first, and
    /// inputs that say the same in the order their chips were added. Push-to-talk inputs keep the default, so an input that
    /// only follows along (live captions) says a higher one to come after them wherever its chip is added.
    /// </summary>
    int RemoteOrder => 0;

    /// <summary>
    /// Why it can't be started from a phone right now (turned off, not allowed to type), as a sentence for the phone to
    /// show; null when it can. Asked every few seconds while a phone has the page open, so it's cheap.
    /// </summary>
    string? RemoteProblem => null;

    /// <summary>
    /// Starts listening as its key would, but for as long as the phone talks rather than while a key is held. A
    /// push-to-talk input still takes its turn through <see cref="VoiceInputs.TakeAsync"/>, so Dictation and the
    /// Assistant's voice never both take the same words.
    /// </summary>
    Task StartRemotelyAsync() => Task.CompletedTask;

    /// <summary>
    /// The phone stopped talking (let go, or went away mid-word): whatever was heard is used, as letting go of the key does
    /// (Dictation types it). The phone's audio has already ended when this is called.
    /// </summary>
    Task StopRemotelyAsync() => Task.CompletedTask;
}

/// <summary>
/// Which push-to-talk input has the words (Dictation or the Assistant's voice), so features that listen on keys of their
/// own take turns without knowing one another: each calls <see cref="TakeAsync"/> when its key is pressed, before it
/// starts listening. Features that only hear (live captions, the Teleprompter, voice notes, Translation) never take a
/// turn: they join the shared listening and go on hearing whatever else listens.
/// </summary>
[Singleton]
public sealed class VoiceInputs
{
    readonly SemaphoreSlim gate = new(1, 1);
    IVoiceInput? holder;

    /// <summary>The input that took its turn last, listening or not.</summary>
    public IVoiceInput? Holder => this.holder;

    /// <summary>
    /// <paramref name="input"/>'s key was pressed: the input that had the turn lets go of it if it's still listening, and
    /// <paramref name="input"/> has it. Returns the input that let go, or null.
    /// </summary>
    public async Task<IVoiceInput?> TakeAsync(IVoiceInput input)
    {
        await this.gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var previous = this.holder;
            this.holder = input;
            if (previous == null || ReferenceEquals(previous, input) || !previous.IsListening)
                return null;
            await previous.LetGoAsync().ConfigureAwait(false);
            return previous;
        }
        finally
        {
            this.gate.Release();
        }
    }
}

using Shiny;

namespace Notcho.Chips;

/// <summary>
/// A feature that listens through the microphone when its own key is pressed: Dictation, the Assistant's voice. Several
/// can be on at once, each on its key, but only one listens at a time: the one whose key was pressed last takes the
/// microphone (<see cref="VoiceInputs.TakeAsync"/>), and the one listening lets go of it first. One that
/// <see cref="CanStartRemotely"/> can also be started and stopped from a paired phone, whose microphone it then hears.
/// </summary>
public interface IVoiceInput
{
    /// <summary>Lower case, unique, never renamed: for the logs.</summary>
    string Id { get; }

    /// <summary>Using the microphone now (listening, or reading a reply the microphone hears).</summary>
    bool IsListening { get; }

    /// <summary>
    /// Another feature wants the microphone: stop listening without losing anything (Dictation types what it has, the
    /// Assistant stops reading its reply and closes the microphone until its key is pressed again).
    /// </summary>
    Task LetGoAsync();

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
    /// Why it can't be started from a phone right now (turned off, not allowed to type), as a sentence for the phone to
    /// show; null when it can. Asked every few seconds while a phone has the page open, so it's cheap.
    /// </summary>
    string? RemoteProblem => null;

    /// <summary>
    /// Starts listening as its key would, but for as long as the phone talks rather than while a key is held. It still
    /// takes the microphone through <see cref="VoiceInputs.TakeAsync"/>, so one listener at a time holds.
    /// </summary>
    Task StartRemotelyAsync() => Task.CompletedTask;

    /// <summary>
    /// The phone stopped talking (let go, or went away mid-word): whatever was heard is used, as letting go of the key does
    /// (Dictation types it). The phone's audio has already ended when this is called.
    /// </summary>
    Task StopRemotelyAsync() => Task.CompletedTask;
}

/// <summary>
/// Which voice input has the microphone, so features that listen on keys of their own take turns without knowing one
/// another: each calls <see cref="TakeAsync"/> when its key is pressed, before it starts listening.
/// </summary>
[Singleton]
public sealed class VoiceInputs
{
    readonly SemaphoreSlim gate = new(1, 1);
    IVoiceInput? holder;

    /// <summary>The input that took the microphone last, listening or not.</summary>
    public IVoiceInput? Holder => this.holder;

    /// <summary>
    /// <paramref name="input"/>'s key was pressed: the input that had the microphone lets go of it if it's still
    /// listening, and <paramref name="input"/> has it. Returns the input that let go, or null.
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

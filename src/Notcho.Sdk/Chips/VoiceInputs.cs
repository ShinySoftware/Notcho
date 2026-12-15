using Shiny;

namespace Notcho.Chips;

/// <summary>
/// A feature that listens through the microphone when its own key is pressed: Dictation, the Assistant's voice. Several
/// can be on at once, each on its key, but only one listens at a time: the one whose key was pressed last takes the
/// microphone (<see cref="VoiceInputs.TakeAsync"/>), and the one listening lets go of it first.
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

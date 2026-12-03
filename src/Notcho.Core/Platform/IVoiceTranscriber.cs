namespace Notcho.Platform;

/// <summary>
/// Turns a recorded voice note into text, from the file once it's recorded: the speech-to-text Shiny.Speech
/// offers listens to the microphone live, and can't be handed a file. One per head.
/// </summary>
public interface IVoiceTranscriber
{
    /// <summary>This head can transcribe at all.</summary>
    bool IsAvailable { get; }

    /// <summary>
    /// The words in a WAV file, in the computer's own language; empty when nothing was heard. Throws, with a
    /// sentence to show, when it can't (permission refused, no recognizer for the language).
    /// </summary>
    Task<string> TranscribeAsync(string path, CancellationToken cancellationToken);
}

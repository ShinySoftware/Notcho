using Shiny;
using Notcho.Platform;

namespace Notcho.Windows;

/// <summary>
/// Windows' recognizer only listens to a microphone, so a recorded file isn't transcribed here: notes are
/// transcribed as they're recorded instead, through the speech-to-text the head registers.
/// </summary>
[Singleton]
sealed class WindowsVoiceTranscriber : IVoiceTranscriber
{
    public bool IsAvailable => false;

    public Task<string> TranscribeAsync(string path, CancellationToken cancellationToken)
        => throw new InvalidOperationException("A recorded voice note can't be transcribed on Windows.");
}

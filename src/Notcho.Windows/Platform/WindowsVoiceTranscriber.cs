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
    readonly WindowsVoiceTranscriberLocalized l;

    public WindowsVoiceTranscriber(Notcho.Windows.WindowsVoiceTranscriberLocalized l) => this.l = l;

    public bool IsAvailable => false;

    public Task<string> TranscribeAsync(string path, CancellationToken cancellationToken)
        => throw new InvalidOperationException(this.l.NotOnWindows);
}

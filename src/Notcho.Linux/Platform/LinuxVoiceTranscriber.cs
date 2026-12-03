using Shiny;
using Notcho.Platform;

namespace Notcho.Linux;

/// <summary>Linux has no speech recognizer of its own to read a file with: notes aren't transcribed here.</summary>
[Singleton]
sealed class LinuxVoiceTranscriber : IVoiceTranscriber
{
    readonly LinuxVoiceTranscriberLocalized l;

    public LinuxVoiceTranscriber(Notcho.Linux.LinuxVoiceTranscriberLocalized l) => this.l = l;

    public bool IsAvailable => false;

    public Task<string> TranscribeAsync(string path, CancellationToken cancellationToken)
        => throw new InvalidOperationException(this.l.NotOnLinux);
}

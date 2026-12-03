using Shiny;
using Notcho.Platform;

namespace Notcho.Windows;

/// <summary>
/// Not yet on Windows: the microphone's level is the capture endpoint's IAudioEndpointVolume, which wants the
/// same COM plumbing as the output's (see <see cref="WindowsAudioControl"/>) and a Windows machine to test it
/// on. The Notes tab shows no slider here.
/// </summary>
[Singleton]
sealed class WindowsInputVolume : IInputVolume
{
    public float? Volume => null;

    public void SetVolume(float value)
    {
    }
}

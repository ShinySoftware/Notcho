using Shiny;
using Notcho.Native;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>The default microphone's level, through CoreAudio: the same slider as System Settings ▸ Sound ▸ Input.</summary>
[Singleton]
sealed class MacInputVolume : IInputVolume
{
    public float? Volume => CoreAudioInput.GetVolume();

    public void SetVolume(float value) => CoreAudioInput.SetVolume(value);
}

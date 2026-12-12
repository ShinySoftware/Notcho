using Shiny;
using Notcho.Native;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// Every sound device through CoreAudio (see <see cref="CoreAudioDevices"/>): the devices System Settings ▸ Sound lists,
/// their levels and mutes, and the defaults. Listened to only while something listens here.
/// </summary>
[Singleton]
sealed class MacSoundDevices : ISoundDevices
{
    readonly Lock gate = new();
    EventHandler? changed;

    public bool IsSupported => true;

    public IReadOnlyList<SoundDeviceInfo> Devices() => CoreAudioDevices.List();

    public void SetDefault(string id, AudioDirection direction) => CoreAudioDevices.SetDefault(id, direction);

    public void SetVolume(string id, AudioDirection direction, float volume) => CoreAudioDevices.SetVolume(id, direction, volume);

    public void SetMuted(string id, AudioDirection direction, bool muted) => CoreAudioDevices.SetMuted(id, direction, muted);

    public event EventHandler? Changed
    {
        add
        {
            lock (this.gate)
            {
                var first = this.changed == null;
                this.changed += value;
                if (first && this.changed != null)
                    CoreAudioDevices.Observe(() => this.changed?.Invoke(this, EventArgs.Empty));
            }
        }
        remove
        {
            lock (this.gate)
            {
                this.changed -= value;
                if (this.changed == null)
                    CoreAudioDevices.StopObserving();
            }
        }
    }
}

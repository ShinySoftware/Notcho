using AppKit;
using Shiny;
using Notcho.Native;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// The default microphone's mute through CoreAudio (see <see cref="CoreAudioMicrophone"/>): every app hears silence, the
/// default device followed as it changes.
/// </summary>
[Singleton]
sealed class MacMicrophoneMute : IMicrophoneMute
{
    EventHandler? changed;

    public bool? IsMuted => CoreAudioMicrophone.IsMuted();

    public void SetMuted(bool muted) => CoreAudioMicrophone.SetMuted(muted);

    public event EventHandler? Changed
    {
        add
        {
            this.changed += value;
            // CoreAudio calls from its own thread: the device is followed on the main one, then listeners hear of it.
            CoreAudioMicrophone.Observe(() => NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
            {
                CoreAudioMicrophone.Follow();
                this.changed?.Invoke(this, EventArgs.Empty);
            }));
        }
        remove => this.changed -= value;
    }

    /// <summary>Dictation's two sounds: down for muted, up for back on.</summary>
    public void PlayCue(bool muted) => NSSound.FromName(muted ? "Pop" : "Tink")?.Play();
}

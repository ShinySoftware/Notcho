namespace Notcho.Platform;

/// <summary>Which way sound goes through a device: out to speakers and headphones, or in from a microphone.</summary>
public enum AudioDirection
{
    Output,
    Input
}

/// <summary>One sound device as the system reports it, for listing and for picking the default.</summary>
/// <param name="Id">
/// The system's own id for it, stable while it's plugged in: a CoreAudio device UID, a Windows endpoint id, a PulseAudio
/// sink or source name. A device that does both ways (a headset) is two devices, one per direction, which may share an id.
/// </param>
/// <param name="Name">What the system calls it in its own sound settings ("MacBook Pro Speakers", "AirPods").</param>
/// <param name="IsDefault">It's the system's default for its direction: what apps play to or record from.</param>
/// <param name="Volume">0..1, or null when the device has no level of its own to set (HDMI, some interfaces).</param>
/// <param name="CanMute">The device has a mute of its own; without one, muting it is turning it down to nothing.</param>
/// <param name="IsMuted">Its own mute is on. Always false for a device that can't be muted.</param>
public sealed record SoundDeviceInfo(string Id, string Name, AudioDirection Direction, bool IsDefault, float? Volume, bool CanMute, bool IsMuted);

/// <summary>
/// Every sound device the computer has, in and out, with their levels and mutes, and the defaults: the phone's Sound page.
/// One per head that can list them; a head without one registers none, and the page isn't offered. Unlike
/// <see cref="IAudioControl"/>, which follows the default output only, this names every device, so it's slower to read
/// and is read off the main thread: every member may be called from any thread.
/// </summary>
public interface ISoundDevices
{
    /// <summary>Whether this computer can list its devices at all (Linux needs <c>pactl</c>). Read once; doesn't change.</summary>
    bool IsSupported { get; }

    /// <summary>Every device now, outputs and inputs, in the system's order. Empty when none can be read.</summary>
    IReadOnlyList<SoundDeviceInfo> Devices();

    /// <summary>Makes the device the default for its direction: what every app plays to, or records from, from now on.</summary>
    void SetDefault(string id, AudioDirection direction);

    /// <summary>Sets the device's level, 0..1. Does nothing for a device with no level of its own.</summary>
    void SetVolume(string id, AudioDirection direction, float volume);

    /// <summary>Turns the device's own mute on or off. Does nothing for a device without one (see <see cref="SoundDeviceInfo.CanMute"/>).</summary>
    void SetMuted(string id, AudioDirection direction, bool muted);

    /// <summary>
    /// A device came or went, the default moved, or a level or mute changed, here or anywhere else on the computer. Raised
    /// on any thread, often several times for one change; readers coalesce. Listening starts with the first handler.
    /// </summary>
    event EventHandler? Changed;
}

namespace Notcho.Platform;

/// <summary>
/// The default microphone's mute, system-wide: muted here, every app (a meeting, a recording, dictation) hears silence,
/// as it would with the microphone's own mute. One per head that can; a head without one hides the meeting mute key.
/// </summary>
public interface IMicrophoneMute
{
    /// <summary>The default microphone is muted now; null when there's no microphone to mute.</summary>
    bool? IsMuted { get; }

    /// <summary>
    /// Mutes or unmutes the default microphone. A microphone with no mute of its own is turned down to nothing and back
    /// up to where it was, so it's muted all the same.
    /// </summary>
    void SetMuted(bool muted);

    /// <summary>
    /// The mute changed, from here or anywhere else (the system's settings, a headset's button), or the default
    /// microphone did. Watched only while something listens, and raised on any thread.
    /// </summary>
    event EventHandler? Changed;

    /// <summary>A short sound saying the microphone was just muted, or unmuted, so it's heard without looking.</summary>
    void PlayCue(bool muted) { }
}

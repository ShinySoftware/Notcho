namespace Notcho.Platform;

/// <summary>
/// The default microphone's input level, as the system's sound settings set it: what voice notes, dictation
/// and every other app hear it at. One per head.
/// </summary>
public interface IInputVolume
{
    /// <summary>0..1, or null when the microphone has no level of its own to set.</summary>
    float? Volume { get; }

    void SetVolume(float value);
}

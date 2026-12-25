namespace Notcho.Platform;

/// <summary>
/// What the computer is playing, as it plays: the sound every app sends to the speakers, never the microphone. A head
/// that can hear it registers one (macOS through ScreenCaptureKit, Windows through WASAPI loopback, Linux through the
/// sound server's monitor of the default output). Features never use it directly: they join <c>ComputerSound</c>, which
/// opens one capture for all of them and analyses it once.
/// </summary>
public interface IComputerSound
{
    /// <summary>Whether this computer can hear what it plays at all (the system is new enough, the sound server is there).</summary>
    bool IsSupported { get; }

    /// <summary>Whether it's allowed to now: on a Mac, Screen Recording; elsewhere always, once supported.</summary>
    bool CanHear { get; }

    /// <summary>It was asked and refused: only the system's settings can change it now.</summary>
    bool Denied { get; }

    /// <summary>Asks for what <see cref="CanHear"/> needs (the system's prompt, or its settings once refused).</summary>
    Task RequestAsync();

    /// <summary>
    /// Starts hearing. <paramref name="samples"/> is given mono samples from -1 to 1, a block at a time, on a thread of the
    /// capture's own, and must copy what it keeps: the span is reused. Throws when it can't start.
    /// </summary>
    Task<IComputerSoundCapture> StartAsync(SoundSamples samples, CancellationToken ct);
}

/// <summary>A block of mono samples from -1 to 1 and how many there are a second; the span is the capture's, reused.</summary>
public delegate void SoundSamples(ReadOnlySpan<float> samples, int sampleRate);

/// <summary>A capture of what the computer plays, under way until disposed.</summary>
public interface IComputerSoundCapture : IAsyncDisposable
{
    /// <summary>It stopped by itself (permission taken away, the device gone), with why when there's a reason to say.</summary>
    event EventHandler<string?>? Ended;
}

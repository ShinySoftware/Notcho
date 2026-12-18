namespace Notcho.Platform;

/// <summary>A microphone a meeting can be recorded from.</summary>
/// <param name="Id">The system's id for it (on a Mac, the capture device's unique id), kept in Settings.</param>
public sealed record MeetingMicrophone(string Id, string Name);

/// <summary>What a meeting recording takes in.</summary>
/// <param name="ComputerSound">What the computer plays (the other side of a call) is recorded with the microphone.</param>
/// <param name="MicrophoneId">The microphone picked (<see cref="MeetingMicrophone.Id"/>); null for the system's default.</param>
public sealed record MeetingRecorderSettings(bool ComputerSound, string? MicrophoneId);

/// <summary>A meeting being recorded, writing to its file as it goes.</summary>
public interface IMeetingRecording
{
    /// <summary>How long it has been recording.</summary>
    TimeSpan Elapsed { get; }

    /// <summary>How loud it is now, 0 to 1 (the louder of the microphone and the computer's sound, lately), for a meter.</summary>
    double Level { get; }

    /// <summary>Stops and finishes the file. Safe to call again, and after it ended on its own.</summary>
    Task StopAsync();

    /// <summary>
    /// It ended without being asked to (the system's own stop control, a device going away), with why when it's worth
    /// saying. Raised on any thread, once the file is finished.
    /// </summary>
    event EventHandler<string?>? Ended;
}

/// <summary>
/// Records a meeting: the microphone and what the computer plays, together in one audio file, so both sides of a call are
/// heard. One per head that can (macOS: ScreenCaptureKit's audio and microphone); a head without one has no Meeting
/// minutes. Only ever started by the person's own press: nothing records on its own.
/// </summary>
public interface IMeetingRecorder
{
    /// <summary>This computer can record a meeting at all; when it can't, <see cref="Unsupported"/> says why.</summary>
    bool IsSupported { get; }

    /// <summary>Why it can't, in a sentence (a system too old); null when it can.</summary>
    string? Unsupported { get; }

    /// <summary>The recording's file extension, dot included (".mov").</summary>
    string Extension { get; }

    /// <summary>The microphones connected now, the system's default first.</summary>
    IReadOnlyList<MeetingMicrophone> Microphones { get; }

    /// <summary>The system lets Notcho hear what the computer plays (Screen Recording, on a Mac).</summary>
    bool CanHearComputer { get; }

    /// <summary>The system has said no to <see cref="CanHearComputer"/>: only its settings can change that now.</summary>
    bool ComputerDenied { get; }

    /// <summary>Asks the system to let Notcho hear what the computer plays (once; after that, only its settings can change it).</summary>
    Task RequestComputerAsync();

    /// <summary>The system lets Notcho hear the microphone.</summary>
    bool CanHearMicrophone { get; }

    /// <summary>The system has said no to the microphone.</summary>
    bool MicrophoneDenied { get; }

    /// <summary>Asks the system for the microphone.</summary>
    Task RequestMicrophoneAsync();

    /// <summary>Starts recording into <paramref name="path"/> (its extension is <see cref="Extension"/>); returns once it's recording.</summary>
    Task<IMeetingRecording> StartAsync(MeetingRecorderSettings settings, string path, CancellationToken cancellationToken);
}

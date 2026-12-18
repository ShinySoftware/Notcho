using Microsoft.Extensions.Logging;
using Shiny;
using Shiny.Audio;
using Shiny.Speech;
using Notcho.Platform;

namespace Notcho.Services;

/// <param name="Path">The WAV file. Its name is the moment it was recorded.</param>
public sealed record VoiceNote(string Path, DateTime Recorded, TimeSpan Duration)
{
    /// <summary>Where its transcript is kept: beside it, with the same name, as plain text.</summary>
    public string TranscriptPath => System.IO.Path.ChangeExtension(this.Path, ".txt");
}

/// <summary>
/// Voice notes: recorded from the chosen microphone to WAV files in the app's own folder, listed newest
/// first, played back one at a time.
/// </summary>
/// <remarks>
/// <para>
/// The folder is the list - nothing else is stored - so a note deleted or added in the file manager is
/// simply there or not the next time the tab opens.
/// </para>
/// <para>
/// Each note is transcribed as it's recorded: the speech recognizer Settings picks (the computer's own, or
/// Whisper) listens alongside the recorder,
/// and what it heard is written when recording stops, to a text file of the same name beside the note. It
/// goes wherever the note goes, and opens in any editor. An empty file is a note in which nothing was heard,
/// so it isn't tried again.
/// </para>
/// <para>
/// The listening is shared with every other feature (<see cref="SpeechToText.ListenAsync"/>), and it hears the
/// microphones Settings ▸ Speech picks, so a note joins it only when that's the microphone the note records from: else
/// the words wouldn't be the note's. Where it didn't listen (another microphone, a phone attached, or it heard
/// nothing), the recorded file is transcribed instead: by Whisper when it's picked, on any head, else by the head's own
/// (<see cref="IVoiceTranscriber"/>, macOS only). So are notes from before.
/// </para>
/// </remarks>
[Singleton]
public sealed class VoiceNotesService
{
    /// <summary>Shiny.Audio records 16 kHz, 16-bit mono: the bytes per second of a note, for its length.</summary>
    const int BytesPerSecond = 16000 * 2;
    const int WavHeader = 44;
    const string FileFormat = "yyyy-MM-dd HH.mm.ss";

    readonly IAudioRecorder recorder;
    readonly IAudioPlayer player;
    readonly IAudioDevices? devices;
    readonly SpeechSettings settings;
    readonly IDispatcher dispatcher;
    readonly TimeProvider time;
    readonly IInputVolume inputVolume;
    readonly SpeechToText speech;
    /// <summary>This recording's share of the listening, while it has one.</summary>
    SpeechListening? listening;
    /// <summary>Reading what the listening hears, until it leaves.</summary>
    Task? reading;
    /// <summary>What it has heard so far: each finished phrase, and the one being said.</summary>
    readonly List<string> heard = [];
    string hearing = "";
    readonly ILogger<VoiceNotesService> logger;
    readonly VoiceNotesServiceLocalized l;
    /// <summary>The notes being transcribed now, by path.</summary>
    readonly HashSet<string> transcribing = [];
    /// <summary>Why a note couldn't be transcribed, by path, until it's tried again.</summary>
    readonly Dictionary<string, string> failures = [];
    IAudioPlayback? playback;
    /// <summary>The file being recorded, kept out of the list until it is finished.</summary>
    string? recording;

    public VoiceNotesService(IAudioRecorder recorder, IAudioPlayer player, IEnumerable<IAudioDevices> devices, SpeechSettings settings, IDispatcher dispatcher, TimeProvider time, SpeechToText speech, IInputVolume inputVolume, ILogger<VoiceNotesService> logger, Notcho.Services.VoiceNotesServiceLocalized l)
    {
        this.l = l;
        this.inputVolume = inputVolume;
        this.logger = logger;
        // One listening for the app, shared with every other feature that hears: a note joins it while it records.
        this.speech = speech;
        // Another engine, or Whisper's model arriving: the tab says whether notes can be transcribed.
        this.speech.Changed += (_, _) => dispatcher.Dispatch(() => this.Changed?.Invoke(this, EventArgs.Empty));
        this.recorder = recorder;
        this.player = player;
        // Not every platform can list microphones; without it, notes record from the default one.
        this.devices = devices.FirstOrDefault();
        this.settings = settings;
        this.dispatcher = dispatcher;
        this.time = time;

        this.Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Notcho", "Voice Notes");
        this.recorder.InputLevelChanged += (_, level) => this.dispatcher.Dispatch(() =>
        {
            this.Level = level;
            this.LevelChanged?.Invoke(this, EventArgs.Empty);
        });
        if (this.devices != null)
            this.devices.Changed += (_, _) => this.dispatcher.Dispatch(() => this.Changed?.Invoke(this, EventArgs.Empty));
    }

    public string Folder { get; }

    public bool IsRecording => this.recorder.IsRecording;

    public TimeSpan Elapsed => this.recorder.Elapsed;

    /// <summary>The microphone level while recording, 0..1.</summary>
    public double Level { get; private set; }

    /// <summary>The note playing now, or null.</summary>
    public string? Playing { get; private set; }

    /// <summary>The microphone was turned off for the app in the system's privacy settings.</summary>
    public bool IsDenied { get; private set; }

    /// <summary>Recording started or stopped, a note was added, deleted or finished playing, or the microphones changed.</summary>
    public event EventHandler? Changed;

    /// <summary>The level moved. Only redraws the meter, so it doesn't rebuild the tab.</summary>
    public event EventHandler? LevelChanged;

    /// <summary>More of the note being recorded was heard: <see cref="LiveTranscript"/> changed. Often, so drawn in place.</summary>
    public event EventHandler? HeardChanged;

    /// <summary>Microphones to choose from, or none when the platform can't say (then the default is used).</summary>
    public IReadOnlyList<AudioDevice> Inputs => this.devices?.GetInputs() ?? [];

    /// <summary>
    /// The default microphone's level, 0 to 1, as the system's sound settings have it; null where it has none
    /// to set. It's the system's own, so it changes what every app hears.
    /// </summary>
    public float? MicVolume => this.inputVolume.Volume;

    public void SetMicVolume(float value) => this.inputVolume.SetVolume(value);

    /// <summary>The microphone notes record from: the one chosen, while it is still there, else the default.</summary>
    public AudioDevice? Input
    {
        get
        {
            var inputs = this.Inputs;
            return inputs.FirstOrDefault(d => d.Id == this.settings.VoiceNoteInput) ?? inputs.FirstOrDefault(d => d.IsCurrent);
        }
    }

    /// <summary>Moves to the next microphone. Takes effect from the next recording.</summary>
    public void NextInput()
    {
        var inputs = this.Inputs;
        if (inputs.Count < 2)
            return;

        var i = inputs.ToList().FindIndex(d => d.Id == this.Input?.Id);
        this.settings.VoiceNoteInput = inputs[(i + 1) % inputs.Count].Id;
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public IReadOnlyList<VoiceNote> Notes
    {
        get
        {
            if (!Directory.Exists(this.Folder))
                return [];

            return new DirectoryInfo(this.Folder)
                .EnumerateFiles("*.wav")
                .Where(f => f.FullName != this.recording)
                .Select(f => new VoiceNote(
                    f.FullName,
                    f.CreationTime,
                    TimeSpan.FromSeconds(Math.Max(0, f.Length - WavHeader) / (double)BytesPerSecond)
                ))
                .OrderByDescending(n => n.Recorded)
                .ToList();
        }
    }

    /// <summary>Starts a note, or stops (and keeps) the one being recorded.</summary>
    public async Task ToggleRecordingAsync()
    {
        if (this.recorder.IsRecording)
        {
            await this.StopRecordingAsync().ConfigureAwait(true);
            return;
        }

        var access = await this.recorder.RequestAccess().ConfigureAwait(true);
        this.IsDenied = access is AccessState.Denied or AccessState.Restricted;
        if (access != AccessState.Available)
        {
            this.Changed?.Invoke(this, EventArgs.Empty);
            return;
        }

        await this.StopPlayingAsync().ConfigureAwait(true);
        Directory.CreateDirectory(this.Folder);
        this.recording = Path.Combine(this.Folder, this.time.GetLocalNow().ToString(FileFormat) + ".wav");
        this.Level = 0;
        try
        {
            await this.recorder.StartAsync(new AudioRecordingOptions
            {
                Path = this.recording,
                InputDevices = this.Input is { } input ? [input] : null,
                // Notes are for listening back, so the system's voice processing is worth having - but not on
                // macOS, where Apple's voice processing unit recorded nothing but silence (every sample zero,
                // measured with the built-in microphone), whatever the microphone heard.
                Processing = OperatingSystem.IsMacOS() ? null : new AudioProcessingOptions { NoiseSuppression = true, AutomaticGainControl = true }
            }).ConfigureAwait(true);
        }
        catch
        {
            this.recording = null;
        }
        if (this.recording != null)
            await this.StartListeningAsync().ConfigureAwait(true);
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    async Task StopRecordingAsync()
    {
        try
        {
            var result = await this.recorder.StopAsync().ConfigureAwait(true);
            var words = await this.StopListeningAsync().ConfigureAwait(true);
            // Nothing heard (stopped straight away): no empty note.
            if (result == null || result.Duration < TimeSpan.FromSeconds(0.5))
                TryDelete(result?.Path ?? this.recording);
            // Whisper and Parakeet read the whole note better than the phrases they heard live: they keep the context across it.
            else if (this.TranscribesNew && !this.speech.IsPlatform && this.speech.CanTranscribeFile)
                _ = this.TranscribeAsync(result.Path);
            else if (words.Length > 0)
                await this.SaveTranscriptAsync(result.Path, words).ConfigureAwait(true);
            else if (this.TranscribesNew && this.speech.CanTranscribeFile)
                _ = this.TranscribeAsync(result.Path);
        }
        finally
        {
            // The recorder failed to stop: the recognizer still lets go of the microphone (nothing if it already has).
            await this.StopListeningAsync().ConfigureAwait(true);
            this.recording = null;
            this.Level = 0;
            this.Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Plays a note, or stops it if it is the one playing.</summary>
    public async Task TogglePlayAsync(VoiceNote note)
    {
        var wasPlaying = this.Playing == note.Path;
        await this.StopPlayingAsync().ConfigureAwait(true);
        if (wasPlaying)
            return;

        try
        {
            var playback = await this.player.StartAsync(note.Path).ConfigureAwait(true);
            this.playback = playback;
            this.Playing = note.Path;
            this.Changed?.Invoke(this, EventArgs.Empty);

            await playback.Completion.ConfigureAwait(true);
        }
        catch
        {
            // An unreadable note just doesn't play.
        }

        if (this.Playing == note.Path)
        {
            this.Playing = null;
            this.playback = null;
            this.Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public async Task StopPlayingAsync()
    {
        if (this.playback is not { } playback)
            return;

        this.playback = null;
        this.Playing = null;
        await playback.StopAsync().ConfigureAwait(true);
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The note waiting for its delete to be confirmed: the list asks before anything is lost.</summary>
    public string? ConfirmingDelete { get; private set; }

    /// <summary>Asks to delete a note, or stops asking (null).</summary>
    public void AskToDelete(VoiceNote? note)
    {
        this.ConfirmingDelete = note?.Path;
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task DeleteAsync(VoiceNote note)
    {
        this.ConfirmingDelete = null;
        if (this.Playing == note.Path)
            await this.StopPlayingAsync().ConfigureAwait(true);
        TryDelete(note.Path);
        TryDelete(note.TranscriptPath);
        this.failures.Remove(note.Path);
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    // ---------------------------------------------------------------------------------------------
    // Transcripts
    // ---------------------------------------------------------------------------------------------

    /// <summary>The recognizer every speech-to-text part of Notcho shares, for the notes it shows when it can't listen.</summary>
    public SpeechToText Speech => this.speech;

    /// <summary>This computer can turn notes into text: as they're recorded, or from the file.</summary>
    public bool CanTranscribe => this.speech.IsSupported || this.speech.TranscribesFiles;

    /// <summary>A note already recorded can be turned into text now: for notes from before, or to try again.</summary>
    public bool CanTranscribeFile => this.speech.CanTranscribeFile;

    /// <summary>What's been heard of the note being recorded, so far; empty when nothing (yet), or not listening.</summary>
    public string LiveTranscript => String.Join(" ", this.heard.Append(this.hearing).Where(t => t.Length > 0));

    /// <summary>The recognizer is listening to the note being recorded.</summary>
    public bool IsListening => this.listening?.IsListening == true;

    /// <summary>Why the recognizer stopped listening to the note being recorded; null while it's fine.</summary>
    public string? ListenProblem { get; private set; }

    /// <summary>New notes are transcribed as soon as they're recorded.</summary>
    public bool TranscribesNew => this.CanTranscribe && this.settings.VoiceNotesTranscribe;

    /// <summary>Turns transcribing new notes on or off.</summary>
    public void ToggleTranscribing()
    {
        this.settings.VoiceNotesTranscribe = !this.settings.VoiceNotesTranscribe;
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public bool IsTranscribing(VoiceNote note) => this.transcribing.Contains(note.Path);

    /// <summary>Why the note's last transcription failed; null when it didn't, or hasn't been tried.</summary>
    public string? TranscriptionError(VoiceNote note) => this.failures.GetValueOrDefault(note.Path);

    /// <summary>The note's words; empty when nothing was heard in it, null when it hasn't been transcribed.</summary>
    public string? Transcript(VoiceNote note)
    {
        try
        {
            return File.Exists(note.TranscriptPath) ? File.ReadAllText(note.TranscriptPath).Trim() : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>Transcribes a note now, again if it was before: for one recorded before transcribing was on, or that failed.</summary>
    public Task TranscribeAsync(VoiceNote note) => this.TranscribeAsync(note.Path);

    async Task TranscribeAsync(string path)
    {
        if (!this.speech.CanTranscribeFile || !this.transcribing.Add(path))
            return;
        this.failures.Remove(path);
        this.Changed?.Invoke(this, EventArgs.Empty);
        try
        {
            var text = await this.speech.TranscribeFileAsync(path, CancellationToken.None).ConfigureAwait(true);
            // Only for a note that's still there: deleted while it was being heard, it stays deleted.
            if (File.Exists(path))
                await this.SaveTranscriptAsync(path, text).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Couldn't transcribe {Note}", Path.GetFileName(path));
            if (this.speech.IsPlatform)
                Views.Dictation.Report(ex.Message);
            this.failures[path] = ex is InvalidOperationException ? VoiceNotesText.Explain(ex.Message) : this.l.CouldntTranscribe;
        }
        finally
        {
            this.transcribing.Remove(path);
            this.Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    Task SaveTranscriptAsync(string path, string text)
    {
        this.failures.Remove(path);
        return File.WriteAllTextAsync(Path.ChangeExtension(path, ".txt"), text.Trim());
    }

    /// <summary>
    /// The listening joined alongside the recorder, when transcribing is on and it hears the note's own microphone.
    /// Without the system's voice processing where it can be: the recorder already has it, and two of it on one
    /// microphone fight.
    /// </summary>
    async Task StartListeningAsync()
    {
        this.heard.Clear();
        this.hearing = "";
        this.ListenProblem = null;
        // Whisper without its model yet: the note is transcribed from the file once there is one.
        if (!this.settings.VoiceNotesTranscribe || !this.speech.IsSupported || !this.speech.IsReady || !this.HearsTheNote)
            return;
        try
        {
            var listening = await this.speech.ListenAsync(new SpeechListenOptions
            {
                // On the device where it can be: no network round trip, and no cap on a session's length.
                PreferOnDevice = true,
                // A pause to think shouldn't end a phrase early; the recognizer starts the next one by itself.
                SilenceTimeout = TimeSpan.FromSeconds(4),
                Unprocessed = true
            }).ConfigureAwait(true);
            this.listening = listening;
            this.reading = this.ReadAsync(listening);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Couldn't listen to the voice note as it was recorded");
        }
    }

    /// <summary>
    /// The shared listening hears the microphone the note records from: not a phone, and Settings' microphone is the
    /// note's (or both are the system's default). Otherwise the note is transcribed from its file.
    /// </summary>
    bool HearsTheNote
    {
        get
        {
            if (this.speech.FromPhone)
                return false;
            var note = this.Input;
            if (this.speech.InputFollowsDefault || !this.speech.CanPickInput)
                return note == null || note.IsCurrent;
            var heard = this.speech.Input ?? this.Inputs.FirstOrDefault(d => d.IsCurrent);
            return note?.Id == heard?.Id;
        }
    }

    /// <summary>What the listening hears, for this recording, until it leaves.</summary>
    async Task ReadAsync(SpeechListening listening)
    {
        try
        {
            await foreach (var heard in listening)
                this.dispatcher.Dispatch(() => this.OnHeard(listening, heard));
        }
        catch (Exception ex)
        {
            this.logger.LogDebug(ex, "Listening to the voice note");
        }
    }

    /// <summary>Leaves the listening once the phrase being said is heard, and returns what was heard.</summary>
    async Task<string> StopListeningAsync()
    {
        if (this.listening is not { } listening)
            return "";
        this.listening = null;
        var reading = this.reading;
        this.reading = null;
        try
        {
            await listening.StopAsync().ConfigureAwait(true);
            // Read to its end, so its last phrase is in what was heard.
            if (reading != null)
                await reading.ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Couldn't stop listening to the voice note");
        }
        var words = this.LiveTranscript;
        this.heard.Clear();
        this.hearing = "";
        return words;
    }

    void OnHeard(SpeechListening listening, SpeechHeard result)
    {
        if (result.Error is { } error)
        {
            this.OnProblem(listening, result, error);
            return;
        }
        // Words heard after this recording stopped listening (its last phrase, as it left) still count: they're the note's.
        if (!ReferenceEquals(listening, this.listening) && this.listening != null)
            return;
        Views.Dictation.Heard();
        // A phrase grows as it's said, then is final; the next one starts over.
        if (result.IsFinal)
        {
            this.heard.Add(result.Text.Trim());
            this.hearing = "";
        }
        else
        {
            this.hearing = result.Text.Trim();
        }
        this.HeardChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// The recognizer had a problem: a passing one it gets over by itself; a fatal one ended this recording's listening,
    /// which is said (the note is still transcribed from its file).
    /// </summary>
    void OnProblem(SpeechListening listening, SpeechHeard result, SpeechRecognitionError error)
    {
        if (this.speech.IsPlatform)
            Views.Dictation.Report(error.Message);
        if (!result.IsFatal || !ReferenceEquals(listening, this.listening))
            return;
        this.listening = null;
        this.reading = null;
        this.ListenProblem = VoiceNotesText.Explain(error.Message);
        this.HeardChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The note's name as the list shows it: when it was recorded.</summary>
    public string Describe(VoiceNote note)
    {
        var today = this.time.GetLocalNow().Date;
        var day = note.Recorded.Date == today ? this.l.Today
            : note.Recorded.Date == today.AddDays(-1) ? this.l.Yesterday
            : note.Recorded.ToString("ddd d MMM");
        return this.l.WhenFormat(day, note.Recorded.ToString("t"));
    }

    public static string Format(TimeSpan t) => $"{(int)t.TotalMinutes}:{t.Seconds:00}";

    static void TryDelete(string? path)
    {
        try
        {
            if (path != null && File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Left behind is no worse than not recorded.
        }
    }
}

/// <summary>What the speech recognizer's errors mean for someone recording a note, and what to do about them.</summary>
public static class VoiceNotesText
{
    static readonly VoiceNotesServiceLocalized L = new(Strings.For<VoiceNotesService>());

    public static string Explain(string? message)
    {
        var text = message ?? "";
        // macOS's recognizer, on the Mac or Apple's servers, only runs while Dictation is on.
        if (text.Contains("Dictation", StringComparison.OrdinalIgnoreCase) || text.Contains("Siri", StringComparison.OrdinalIgnoreCase))
            return OperatingSystem.IsMacOS()
                ? L.TurnOnDictationMac
                : L.TurnOnRecognition;
        return text.Length > 0 ? text : L.CouldntTranscribe;
    }
}

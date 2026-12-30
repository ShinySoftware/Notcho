using Microsoft.Extensions.Logging;
using Shiny;
using Shiny.Audio;
using Shiny.Speech;
using Shiny.Speech.Cloud;
using Shiny.Speech.Parakeet;
using Shiny.Speech.Whisper;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// The app's one speech recognizer, shared by everything in Notcho that listens (Dictation, the Assistant's voice, live
/// captions, the Teleprompter, Translation's Speak, voice notes): the computer's own (Apple's on macOS, Windows' on
/// Windows), or Parakeet or Whisper on this computer, as Settings picks, and switched without a restart. Each feature
/// joins the listening (<see cref="ListenAsync"/>) and hears everything said from then on, alongside the others.
/// </summary>
/// <remarks>
/// <para>
/// The listening itself is <see cref="SpeechListeners"/>: the first feature in asks for access and starts the
/// microphone, every feature in hears every phrase, and the last out stops it. Underneath, it's started again for
/// everyone, without anyone's listening ending, when another engine is picked, another microphone is picked or plugged
/// in, or a phone is attached or let go.
/// </para>
/// <para>
/// Whisper and Parakeet hear through Shiny.Audio's <see cref="IAudioSource"/>, which the listening reads once and hands
/// to the recognizer and to any feature that wants the audio itself (Dictation works a whole dictation out at once,
/// which reads better than phrase by phrase). They hear in bursts: a phrase at a time, once you pause, and finish the
/// phrase being said as they stop. The computer's own recognizer opens its microphone itself.
/// </para>
/// <para>
/// A recorded note is transcribed from its file the same way: by Whisper when it's picked, else by the head's
/// <see cref="IVoiceTranscriber"/> (only macOS has one).
/// </para>
/// <para>
/// Every engine listens to the microphones picked in Settings (<see cref="InputDevices"/>, the first connected of
/// <see cref="SpeechSettings.SpeechInputs"/>, chosen by Shiny.Speech), the system's default when none is; except Windows' own recognizer, which
/// always listens to the default (<see cref="InputFollowsDefault"/>).
/// </para>
/// <para>
/// While a paired phone is the microphone (<see cref="FromPhone"/>, the Deck's Microphone page), the listening hears the
/// phone instead, by Parakeet or Whisper (<see cref="PhoneEngine"/>): the computer's own recognizer opens its own
/// microphone and can't be given another, so with it picked, whichever model is on this computer hears the phone.
/// Settings' choices are never changed for it.
/// </para>
/// </remarks>
[Singleton]
public sealed class SpeechToText
{
    readonly SpeechSettings settings;
    readonly ISpeechToTextService? platform;
    /// <summary>Whisper and Parakeet, reading what the listening hands them: the computer's microphone, or a phone's.</summary>
    readonly ISpeechToTextService whisper;
    readonly ISpeechToTextService parakeet;
    readonly SpeechFeed feed = new();
    readonly PhoneMicrophone phone;
    readonly IVoiceTranscriber platformFiles;
    readonly IWhisperTranscriber whisperFiles;
    readonly IParakeetTranscriber parakeetFiles;
    /// <summary>The computer's microphones, where the head can list them; without, listening is always to the default.</summary>
    readonly IAudioDevices? devices;
    readonly ILogger logger;
    readonly SpeechListeners listeners;
    SpeechEngine shownEngine;
    /// <summary>The microphone the listening hears now (its id, null for the default), so one plugged in or out that changes it starts it again.</summary>
    string? heardInput;

    public SpeechToText(
        SpeechSettings settings,
        SpeechModels models,
        IEnumerable<ISpeechToTextService> platform,
        WhisperSpeechToTextProvider whisperProvider,
        ParakeetSpeechToTextProvider parakeetProvider,
        ParakeetDownloads parakeetModels,
        IAudioSource audio,
        PhoneMicrophone phone,
        IVoiceTranscriber platformFiles,
        IWhisperTranscriber whisperFiles,
        IParakeetTranscriber parakeetFiles,
        IEnumerable<IAudioDevices> devices,
        TimeProvider time,
        ILoggerFactory logging)
    {
        this.devices = devices.FirstOrDefault();
        this.settings = settings;
        this.Models = models;
        this.ParakeetModels = parakeetModels;
        // Linux registers none: there's no recognizer of its own, so Whisper is all there is.
        this.platform = OperatingSystem.IsLinux() ? null : platform.FirstOrDefault();
        this.whisper = new CloudSpeechToText(whisperProvider, this.feed, logging.CreateLogger<CloudSpeechToText>());
        this.parakeet = new CloudSpeechToText(parakeetProvider, this.feed, logging.CreateLogger<CloudSpeechToText>());
        this.phone = phone;
        this.Audio = audio;
        this.platformFiles = platformFiles;
        // Counted, so Whisper's model is never let go (idle, or for another model) while a file is being transcribed.
        this.whisperFiles = new CountedWhisperTranscriber(whisperFiles, models);
        this.parakeetFiles = parakeetFiles;
        this.logger = logging.CreateLogger<SpeechToText>();
        this.shownEngine = this.Engine;
        this.listeners = new SpeechListeners(new Ears(this), time, logging.CreateLogger<SpeechListeners>());
        this.listeners.ListeningChanged += (_, _) => this.ListeningChanged?.Invoke(this, EventArgs.Empty);
        this.listeners.LevelChanged += (_, level) => this.LevelChanged?.Invoke(this, level);

        settings.Changed += (_, key) =>
        {
            if (key == nameof(SpeechSettings.SpeechEngine))
                this.OnEngineChanged();
            // Other microphones picked: heard from now on, by everyone listening.
            else if (key == nameof(SpeechSettings.SpeechInputs) && this.IsListening && !this.FromPhone)
                _ = this.listeners.RestartAsync();
        };
        // A phone attached is heard instead of the computer's microphone, and the computer's again once it's let go.
        phone.Changed += (_, _) =>
        {
            if (this.IsListening)
                _ = this.listeners.RestartAsync();
        };
        if (this.devices != null)
            this.devices.Changed += (_, _) => this.OnDevicesChanged();
        models.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
        parakeetModels.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Whisper's models, and their downloads.</summary>
    public SpeechModels Models { get; }

    /// <summary>Parakeet's models, and their downloads.</summary>
    public ParakeetDownloads ParakeetModels { get; }

    /// <summary>The computer's own microphone, as the head gives it.</summary>
    public IAudioSource Audio { get; }

    /// <summary>A paired phone's microphone, which is listened to instead of the computer's while it's attached.</summary>
    public PhoneMicrophone Phone => this.phone;

    /// <summary>A phone is the microphone now: the listening hears it.</summary>
    public bool FromPhone => this.phone.IsAttached;

    /// <summary>The engine that hears a phone: Parakeet or Whisper as <see cref="ForPhone"/> picks; null when neither has a model here.</summary>
    public SpeechEngine? PhoneEngine => ForPhone(this.settings.SpeechEngine, this.ParakeetModels.IsSelectedReady, this.Models.IsSelectedReady);

    /// <summary>
    /// The engine that hears a phone. A phone can only be heard by a model on this computer (the computer's own recognizer
    /// opens its own microphone): the one picked when it's Parakeet or Whisper and downloaded, else whichever of the two
    /// is downloaded, Parakeet first, as it's the quicker; null when neither is.
    /// </summary>
    public static SpeechEngine? ForPhone(SpeechEngine picked, bool parakeetReady, bool whisperReady)
    {
        if (picked == SpeechEngine.Parakeet && parakeetReady)
            return SpeechEngine.Parakeet;
        if (picked == SpeechEngine.Whisper && whisperReady)
            return SpeechEngine.Whisper;
        if (parakeetReady)
            return SpeechEngine.Parakeet;
        return whisperReady ? SpeechEngine.Whisper : null;
    }

    /// <summary>The engine listening would use now: the phone's while one is attached, else <see cref="Engine"/>; null when the phone has none.</summary>
    public SpeechEngine? Hearing => this.FromPhone ? this.PhoneEngine : this.Engine;

    /// <summary>The Parakeet transcriber, for Dictation's push to talk (the audio kept while the key is held).</summary>
    public IParakeetTranscriber Parakeet => this.parakeetFiles;

    /// <summary>The Whisper transcriber, for Dictation's push to talk.</summary>
    public IWhisperTranscriber Whisper => this.whisperFiles;

    /// <summary>The engine changed, or Whisper's model became ready or stopped being: what shows should be built again.</summary>
    public event EventHandler? Changed;

    /// <summary><see cref="IsListening"/> changed: the first feature joined, or the last left. Raised on any thread.</summary>
    public event EventHandler? ListeningChanged;

    /// <summary>The microphone's level, 0 to 1, while listening, where the engine gives one. Raised on any thread, often.</summary>
    public event EventHandler<double>? LevelChanged;

    /// <summary>The computer has a recognizer of its own to choose: never on Linux.</summary>
    public bool HasPlatform => this.platform != null;

    /// <summary>What the computer's own recognizer is called in Settings.</summary>
    public static string PlatformName => OperatingSystem.IsMacOS() ? "Apple" : OperatingSystem.IsWindows() ? "Windows" : SpeechText.SystemEngine;

    /// <summary>The engine in use: Settings' choice, or Whisper where there's nothing else.</summary>
    public SpeechEngine Engine => Choose(this.platform != null, this.settings.SpeechEngine);

    /// <summary>The engine to use: the one picked, unless it's the computer's own and there isn't one (Linux), when it's Whisper.</summary>
    public static SpeechEngine Choose(bool hasPlatform, SpeechEngine picked) => hasPlatform || picked != SpeechEngine.Platform ? picked : SpeechEngine.Whisper;

    public bool IsWhisper => this.Engine == SpeechEngine.Whisper;

    public bool IsParakeet => this.Engine == SpeechEngine.Parakeet;

    /// <summary>The computer's own recognizer is in use (which needs Dictation on, on a Mac), not one on this computer.</summary>
    public bool IsPlatform => this.Engine == SpeechEngine.Platform;

    /// <summary>The head can list the computer's microphones, so one can be picked to listen to.</summary>
    public bool CanPickInput => this.devices != null;

    /// <summary>The microphones connected now, in the system's order; none where the head can't list them.</summary>
    public IReadOnlyList<AudioDevice> Inputs => this.devices?.GetInputs() ?? [];

    /// <summary>The microphones picked in Settings, in order of preference.</summary>
    public IReadOnlyList<PickedDevice> PickedInputs
    {
        get => AudioDeviceChoice.Read(this.settings.SpeechInputs);
        set => this.settings.SpeechInputs = AudioDeviceChoice.Write(value);
    }

    /// <summary>
    /// The picked microphones as Shiny.Audio and Shiny.Speech take them (<c>InputDevices</c>), in order, connected or
    /// not: they listen to the first one connected when they start, the system's default when none is. Read at each
    /// start, so a microphone plugged in or picked counts from the next time the listening starts (which a change that
    /// moves it to another microphone does at once).
    /// </summary>
    public IReadOnlyList<AudioDevice> InputDevices => AudioDeviceChoice.ToDevices(this.PickedInputs, AudioDeviceIo.Input);

    /// <summary>The microphone listening would use now, by the library's rule: for Settings to show. Null for the default.</summary>
    public AudioDevice? Input => this.devices == null ? null : AudioDeviceChoice.Pick(this.PickedInputs, this.Inputs);

    /// <summary>
    /// The engine in use always listens to the system's default microphone, whatever's picked: Windows' own recognizer
    /// opens the microphone itself and can't be pointed at another.
    /// </summary>
    public bool InputFollowsDefault => this.IsPlatform && OperatingSystem.IsWindows();

    /// <summary>A microphone came or went, or the default moved. Raised on any thread; only Settings listens, while it shows.</summary>
    public event EventHandler? InputsChanged
    {
        add
        {
            if (this.devices != null)
                this.devices.Changed += value;
        }
        remove
        {
            if (this.devices != null)
                this.devices.Changed -= value;
        }
    }

    /// <summary>Uses an engine from now on. Choosing Whisper downloads nothing: Settings does that, when asked.</summary>
    public void Use(SpeechEngine engine) => this.settings.SpeechEngine = engine;

    /// <summary>The engine can listen now: the computer's own always can try; Whisper and Parakeet once their model is downloaded.</summary>
    public bool IsReady => !this.NeedsModel;

    /// <summary>Whisper or Parakeet is picked but its model isn't on this computer yet (or is still coming down).</summary>
    public bool NeedsModel => this.Engine switch
    {
        SpeechEngine.Whisper => !this.Models.IsSelectedReady,
        SpeechEngine.Parakeet => !this.ParakeetModels.IsSelectedReady,
        _ => false
    };

    /// <summary>There's a recognizer to listen with at all.</summary>
    public bool IsSupported => this.Current?.IsSupported == true;

    /// <summary>Anyone is listening: the microphone is on for them.</summary>
    public bool IsListening => this.listeners.IsListening;

    /// <summary>
    /// Joins the listening every feature shares, and hears everything said from now until it leaves (the enumeration ending,
    /// or <see cref="SpeechListening.StopAsync"/> for the end of the phrase being said). The first in asks for access and
    /// starts the microphone; the last out stops it. Throws <see cref="SpeechUnavailableException"/> when it can't (not
    /// allowed, no model for the engine, nothing to hear a phone with), its message a sentence to show.
    /// </summary>
    public Task<SpeechListening> ListenAsync(SpeechListenOptions? options = null, CancellationToken cancellationToken = default)
        => this.listeners.ListenAsync(options, cancellationToken);

    ISpeechToTextService? Current => this.Engine switch
    {
        SpeechEngine.Whisper => this.whisper,
        SpeechEngine.Parakeet => this.parakeet,
        _ => this.platform
    };

    /// <summary>
    /// Asks for what the engine in use needs: the microphone for Parakeet and Whisper (which hear through the listening's
    /// feed, so it's asked of the microphone itself), the microphone and speech recognition for the computer's own.
    /// </summary>
    public Task<AccessState> RequestAccess() => this.Engine switch
    {
        SpeechEngine.Whisper or SpeechEngine.Parakeet => this.Audio.RequestAccess(),
        _ => this.platform is { } own ? own.RequestAccess() : Task.FromResult(AccessState.NotSupported)
    };

    /// <summary>A recorded note can be transcribed from its file with the engine in use, once it's ready.</summary>
    public bool CanTranscribeFile => this.IsPlatform ? this.platformFiles.IsAvailable : this.IsReady;

    /// <summary>The engine in use can transcribe files at all, ready or not (Whisper and Parakeet can, once they have a model).</summary>
    public bool TranscribesFiles => !this.IsPlatform || this.platformFiles.IsAvailable;

    /// <summary>The words in a WAV file; empty when nothing was heard. Throws, with a sentence to show, when it can't.</summary>
    public async Task<string> TranscribeFileAsync(string path, CancellationToken cancellationToken)
    {
        if (this.IsPlatform)
            return await this.platformFiles.TranscribeAsync(path, cancellationToken).ConfigureAwait(false);
        if (this.NeedsModel)
            throw new InvalidOperationException(SpeechText.NeedsModel);
        if (this.IsParakeet)
            return (await this.parakeetFiles.TranscribeFileAsync(path, cancellationToken).ConfigureAwait(false)).Text;
        var result = await this.whisperFiles.TranscribeFileAsync(path, new WhisperTranscriptionOptions(), cancellationToken).ConfigureAwait(false);
        return result.Text;
    }

    void OnEngineChanged()
    {
        var engine = this.Engine;
        if (engine == this.shownEngine)
            return;
        this.shownEngine = engine;
        this.logger.LogInformation("Speech to text is now {Engine}", engine);

        // Everyone listening hears with the new engine from now on (a phone is heard by a model either way).
        if (this.IsListening)
            _ = this.listeners.RestartAsync();
        // Whisper's cache keeps its model loaded until told: away from Whisper, let it go (once it's stopped listening).
        if (engine != SpeechEngine.Whisper)
            this.Models.Unload(whenFree: true);
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>A microphone came or went: when that moves the listening to another one, it's started again on it.</summary>
    void OnDevicesChanged()
    {
        if (!this.IsListening || this.FromPhone || this.InputFollowsDefault)
            return;
        if (this.Input?.Id != this.heardInput)
            _ = this.listeners.RestartAsync();
    }

    /// <summary>What the shared listening hears with: the engine Settings picks, or a model hearing a phone.</summary>
    sealed class Ears(SpeechToText speech) : ISpeechEars
    {
        /// <summary>Whisper is listening live: its model is counted as in use, so it isn't unloaded.</summary>
        bool listeningWithWhisper;

        public IReadOnlyList<AudioDevice> InputDevices => speech.FromPhone ? [] : speech.InputDevices;

        public Task<AccessState> RequestAccessAsync()
        {
            // A phone asks nothing of this computer: it was allowed when it was paired.
            if (speech.FromPhone)
                return Task.FromResult(AccessState.Available);
            return speech.RequestAccess();
        }

        public SpeechEar Pick()
        {
            if (speech.FromPhone)
            {
                return speech.PhoneEngine switch
                {
                    SpeechEngine.Parakeet => new SpeechEar(speech.parakeet, speech.phone, speech.feed),
                    SpeechEngine.Whisper => new SpeechEar(speech.whisper, speech.phone, speech.feed),
                    _ => throw new SpeechUnavailableException(SpeechText.NeedsModel)
                };
            }
            if (speech.NeedsModel)
                throw new SpeechUnavailableException(SpeechText.NeedsModel);
            speech.heardInput = speech.Input?.Id;
            return speech.Engine switch
            {
                SpeechEngine.Whisper => new SpeechEar(speech.whisper, speech.Audio, speech.feed),
                SpeechEngine.Parakeet => new SpeechEar(speech.parakeet, speech.Audio, speech.feed),
                _ => speech.platform is { } platform ? new SpeechEar(platform) : throw new SpeechUnavailableException(SpeechText.NoRecognition)
            };
        }

        public void Started(SpeechEar ear)
        {
            if (ReferenceEquals(ear.Recognizer, speech.whisper) && !this.listeningWithWhisper)
            {
                this.listeningWithWhisper = true;
                speech.Models.BeginUse();
            }
        }

        public void Stopped(SpeechEar ear)
        {
            if (ReferenceEquals(ear.Recognizer, speech.whisper) && this.listeningWithWhisper)
            {
                this.listeningWithWhisper = false;
                speech.Models.EndUse();
            }
        }
    }
}

/// <summary>
/// Whisper's transcriber, counting each transcription as a use of the loaded model (see <see cref="SpeechModels.BeginUse"/>),
/// so the idle unload, or one for another model, waits for it to finish.
/// </summary>
sealed class CountedWhisperTranscriber(IWhisperTranscriber inner, SpeechModels models) : IWhisperTranscriber
{
    public async Task<WhisperTranscription> TranscribeFileAsync(string filePath, WhisperTranscriptionOptions? options = null, CancellationToken cancellationToken = default)
    {
        models.BeginUse();
        try
        {
            return await inner.TranscribeFileAsync(filePath, options, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            models.EndUse();
        }
    }

    public async Task<WhisperTranscription> TranscribeAsync(Stream wavStream, WhisperTranscriptionOptions? options = null, CancellationToken cancellationToken = default)
    {
        models.BeginUse();
        try
        {
            return await inner.TranscribeAsync(wavStream, options, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            models.EndUse();
        }
    }

    public async Task<WhisperTranscription> TranscribeSamplesAsync(ReadOnlyMemory<float> samples, WhisperTranscriptionOptions? options = null, CancellationToken cancellationToken = default)
    {
        models.BeginUse();
        try
        {
            return await inner.TranscribeSamplesAsync(samples, options, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            models.EndUse();
        }
    }
}

/// <summary>What speech to text says when it can't listen.</summary>
public static class SpeechText
{
    static readonly SpeechToTextLocalized L = new(Strings.For<SpeechToText>());

    public static string NeedsModel => L.NeedsModel;

    /// <summary>Listening stopped by itself and couldn't be started again.</summary>
    public static string Stopped => L.Stopped;

    public static string NoRecognition => L.NoRecognition;

    /// <summary>Windows' own recognizer refused because Online speech recognition is off in its privacy settings.</summary>
    public static string WindowsSpeechOff => L.WindowsSpeechOff;

    internal static string SystemEngine => L.SystemEngine;
}

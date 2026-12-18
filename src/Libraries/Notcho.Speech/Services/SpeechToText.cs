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
/// The app's one speech recognizer, shared by voice notes, Translation's Speak, the Teleprompter and Dictation: the
/// computer's own (Apple's on macOS, Windows' on Windows), or Parakeet or Whisper on this computer, as Settings
/// picks, and switched without a restart. Each user acts only on what it started.
/// </summary>
/// <remarks>
/// <para>
/// Both are there all along. Whisper listens through its own microphone capture (Shiny.Audio's
/// <see cref="IAudioSource"/>) and hears in bursts: a phrase at a time, once you pause, since it's a model that
/// reads whole stretches of speech rather than following along word by word.
/// </para>
/// <para>
/// Results and errors come from the recognizer that was started; switching engines while one is listening stops
/// it, with an error saying why, so whoever started it knows it's no longer listening.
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
/// While a paired phone is the microphone (<see cref="FromPhone"/>, the Deck's Microphone page), listening is to the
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
    readonly ISpeechToTextService whisper;
    readonly ISpeechToTextService parakeet;
    /// <summary>Whisper and Parakeet hearing a paired phone instead of the computer's microphone.</summary>
    readonly ISpeechToTextService phoneWhisper;
    readonly ISpeechToTextService phoneParakeet;
    readonly PhoneMicrophone phone;
    readonly IVoiceTranscriber platformFiles;
    readonly IWhisperTranscriber whisperFiles;
    readonly IParakeetTranscriber parakeetFiles;
    /// <summary>The computer's microphones, where the head can list them; without, listening is always to the default.</summary>
    readonly IAudioDevices? devices;
    readonly ILogger logger;
    /// <summary>The recognizer last started, until it's stopped: the one results and errors are taken from.</summary>
    ISpeechToTextService? started;
    /// <summary>Whisper is listening live (from Start to its Stop): its model is counted as in use, so it isn't unloaded.</summary>
    bool listeningWithWhisper;
    SpeechEngine shownEngine;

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
        ILoggerFactory logging)
    {
        this.devices = devices.FirstOrDefault();
        this.settings = settings;
        this.Models = models;
        this.ParakeetModels = parakeetModels;
        // Linux registers none: there's no recognizer of its own, so Whisper is all there is.
        this.platform = OperatingSystem.IsLinux() ? null : platform.FirstOrDefault();
        this.whisper = new CloudSpeechToText(whisperProvider, audio, logging.CreateLogger<CloudSpeechToText>());
        this.parakeet = new CloudSpeechToText(parakeetProvider, audio, logging.CreateLogger<CloudSpeechToText>());
        this.phone = phone;
        this.Audio = audio;
        this.phoneWhisper = new CloudSpeechToText(whisperProvider, phone, logging.CreateLogger<CloudSpeechToText>());
        this.phoneParakeet = new CloudSpeechToText(parakeetProvider, phone, logging.CreateLogger<CloudSpeechToText>());
        this.platformFiles = platformFiles;
        // Counted, so Whisper's model is never let go (idle, or for another model) while a file is being transcribed.
        this.whisperFiles = new CountedWhisperTranscriber(whisperFiles, models);
        this.parakeetFiles = parakeetFiles;
        this.logger = logging.CreateLogger<SpeechToText>();
        this.shownEngine = this.Engine;

        foreach (var service in new[] { this.platform, this.whisper, this.parakeet, this.phoneWhisper, this.phoneParakeet }.OfType<ISpeechToTextService>())
        {
            var source = service;
            source.ResultReceived += (_, result) =>
            {
                if (ReferenceEquals(source, this.started))
                    this.ResultReceived?.Invoke(this, result);
            };
            source.Error += (_, error) =>
            {
                if (ReferenceEquals(source, this.started))
                    this.Error?.Invoke(this, error);
            };
        }

        settings.Changed += (_, key) =>
        {
            if (key == nameof(SpeechSettings.SpeechEngine))
                this.OnEngineChanged();
        };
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

    /// <summary>A phone is the microphone now: <see cref="Start"/> and <see cref="Microphone"/> hear it.</summary>
    public bool FromPhone => this.phone.IsAttached;

    /// <summary>What to capture from for audio of one's own (Dictation's): the phone while it's attached, else the computer's microphone.</summary>
    public IAudioSource Microphone => this.FromPhone ? this.phone : this.Audio;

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

    /// <summary>A phrase heard, growing as it's said and then final; Whisper's come final, a phrase at a time.</summary>
    public event EventHandler<SpeechRecognitionResult>? ResultReceived;

    public event EventHandler<SpeechRecognitionError>? Error;

    /// <summary>The engine changed, or Whisper's model became ready or stopped being: what shows should be built again.</summary>
    public event EventHandler? Changed;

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
    /// start, so a microphone plugged in or picked counts from the next time anything listens.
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

    /// <summary>A recognizer is listening (for whoever started it).</summary>
    public bool IsListening => this.started?.IsListening == true;

    ISpeechToTextService? Current => this.Engine switch
    {
        SpeechEngine.Whisper => this.whisper,
        SpeechEngine.Parakeet => this.parakeet,
        _ => this.platform
    };

    /// <summary>The recognizer <see cref="Start"/> uses now: the phone's while one is attached (null when it has no model), else <see cref="Current"/>.</summary>
    ISpeechToTextService? Listener => !this.FromPhone ? this.Current : this.PhoneEngine switch
    {
        SpeechEngine.Whisper => this.phoneWhisper,
        SpeechEngine.Parakeet => this.phoneParakeet,
        _ => null
    };

    /// <summary>The recognizer is Whisper, hearing the computer or a phone: its model is in use while it listens.</summary>
    bool IsWhisperService(ISpeechToTextService service) => ReferenceEquals(service, this.whisper) || ReferenceEquals(service, this.phoneWhisper);

    public Task<AccessState> RequestAccess()
        => this.Current is { } current ? current.RequestAccess() : Task.FromResult(AccessState.NotSupported);

    /// <summary>
    /// Starts listening with the engine in use, to the picked microphones (see <see cref="InputDevices"/>), or to the
    /// phone while one is attached (<see cref="FromPhone"/>). Throws, with a sentence to show, when there's no model yet.
    /// </summary>
    public async Task Start(SpeechRecognitionOptions? options = null)
    {
        var fromPhone = this.FromPhone;
        if (fromPhone && this.PhoneEngine == null)
            throw new InvalidOperationException(SpeechText.NeedsModel);
        var current = this.Listener ?? throw new InvalidOperationException(SpeechText.NoRecognition);
        if (!fromPhone && this.NeedsModel)
            throw new InvalidOperationException(SpeechText.NeedsModel);
        // The picked microphones, unless the caller named its own (a voice note hears what it records).
        options ??= new SpeechRecognitionOptions();
        if (options.InputDevices is not { Count: > 0 })
            options = options with { InputDevices = this.InputDevices };
        this.started = current;
        if (this.IsWhisperService(current) && !this.listeningWithWhisper)
        {
            this.listeningWithWhisper = true;
            this.Models.BeginUse();
        }
        try
        {
            await current.Start(options).ConfigureAwait(true);
        }
        catch
        {
            this.started = null;
            this.EndWhisperListening(current);
            throw;
        }
    }

    public async Task Stop()
    {
        if (this.started is not { } listening)
            return;
        try
        {
            // Whisper delivers the phrase being said as it stops, so it's still the one listened to until then.
            await listening.Stop().ConfigureAwait(true);
        }
        finally
        {
            if (ReferenceEquals(this.started, listening))
                this.started = null;
            this.EndWhisperListening(listening);
        }
    }

    /// <summary>Live listening with Whisper ended: its model can be let go again (when idle, or now if it was asked for).</summary>
    void EndWhisperListening(ISpeechToTextService stopped)
    {
        if (this.IsWhisperService(stopped) && this.listeningWithWhisper)
        {
            this.listeningWithWhisper = false;
            this.Models.EndUse();
        }
    }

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

        // Listening with the engine that was: it stops, and whoever started it hears why.
        if (this.started is { } listening && !ReferenceEquals(listening, this.Current) && !ReferenceEquals(listening, this.Listener))
        {
            this.started = null;
            _ = this.StopSwitchedAsync(listening);
        }
        // Whisper's cache keeps its model loaded until told: away from Whisper, let it go (once it's stopped listening).
        if (engine != SpeechEngine.Whisper)
            this.Models.Unload(whenFree: true);
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    async Task StopSwitchedAsync(ISpeechToTextService listening)
    {
        try
        {
            await listening.Stop().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            this.logger.LogDebug(ex, "Stopping the recognizer that was switched away from");
        }
        this.EndWhisperListening(listening);
        this.Error?.Invoke(this, new SpeechRecognitionError(SpeechText.Switched, null));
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

    public static string Switched => L.Switched;

    internal static string NoRecognition => L.NoRecognition;

    internal static string SystemEngine => L.SystemEngine;
}

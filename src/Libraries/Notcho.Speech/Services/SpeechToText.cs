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
/// </remarks>
[Singleton]
public sealed class SpeechToText
{
    readonly SpeechSettings settings;
    readonly ISpeechToTextService? platform;
    readonly ISpeechToTextService whisper;
    readonly ISpeechToTextService parakeet;
    readonly IVoiceTranscriber platformFiles;
    readonly IWhisperTranscriber whisperFiles;
    readonly IParakeetTranscriber parakeetFiles;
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
        IVoiceTranscriber platformFiles,
        IWhisperTranscriber whisperFiles,
        IParakeetTranscriber parakeetFiles,
        ILoggerFactory logging)
    {
        this.settings = settings;
        this.Models = models;
        this.ParakeetModels = parakeetModels;
        // Linux registers none: there's no recognizer of its own, so Whisper is all there is.
        this.platform = OperatingSystem.IsLinux() ? null : platform.FirstOrDefault();
        this.whisper = new CloudSpeechToText(whisperProvider, audio, logging.CreateLogger<CloudSpeechToText>());
        this.parakeet = new CloudSpeechToText(parakeetProvider, audio, logging.CreateLogger<CloudSpeechToText>());
        this.platformFiles = platformFiles;
        // Counted, so Whisper's model is never let go (idle, or for another model) while a file is being transcribed.
        this.whisperFiles = new CountedWhisperTranscriber(whisperFiles, models);
        this.parakeetFiles = parakeetFiles;
        this.logger = logging.CreateLogger<SpeechToText>();
        this.shownEngine = this.Engine;

        foreach (var service in new[] { this.platform, this.whisper, this.parakeet }.OfType<ISpeechToTextService>())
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

    public Task<AccessState> RequestAccess()
        => this.Current is { } current ? current.RequestAccess() : Task.FromResult(AccessState.NotSupported);

    /// <summary>Starts listening with the engine in use. Throws, with a sentence to show, when Whisper has no model yet.</summary>
    public async Task Start(SpeechRecognitionOptions? options = null)
    {
        var current = this.Current ?? throw new InvalidOperationException(SpeechText.NoRecognition);
        if (this.NeedsModel)
            throw new InvalidOperationException(SpeechText.NeedsModel);
        this.started = current;
        if (ReferenceEquals(current, this.whisper) && !this.listeningWithWhisper)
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
        if (ReferenceEquals(stopped, this.whisper) && this.listeningWithWhisper)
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
        if (this.started is { } listening && !ReferenceEquals(listening, this.Current))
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

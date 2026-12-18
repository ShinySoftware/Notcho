using Shiny;
using Shiny.Speech;

namespace Notcho.Services;

/// <summary>
/// Notcho's one listening (<see cref="SpeechToText.ListenAsync"/>, the engine Settings ▸ Speech picks) as the Assistant's
/// voice conversation hears through it: each <see cref="Start"/> joins it and each <see cref="Stop"/> leaves, so live
/// captions and the Teleprompter go on hearing alongside. Never registered as an <see cref="ISpeechToTextService"/>:
/// that list is the heads' own recognizers, which <see cref="SpeechToText"/> chooses among.
/// </summary>
sealed class AssistantSpeechToText(SpeechToText speech) : ISpeechToTextService
{
    SpeechListening? listening;
    Task? reading;

    public bool IsSupported => speech.IsSupported;
    public bool IsListening => this.listening?.IsListening == true;
    public bool IsInputAnalysisSupported => false;

    public event EventHandler<SpeechRecognitionResult>? ResultReceived;
    public event EventHandler<SpeechRecognitionError>? Error;

    // Neither is raised: the wake word is off (push to talk only), and the level isn't shown.
    public event EventHandler<string>? KeywordHeard
    {
        add { }
        remove { }
    }

    public event EventHandler<double>? InputLevelChanged
    {
        add { }
        remove { }
    }

    public Task<AccessState> RequestAccess() => speech.RequestAccess();

    /// <summary>
    /// Joins the listening with what the conversation asks: its language, its pause, and echo cancellation, so a reply
    /// read aloud isn't heard as the person talking.
    /// </summary>
    public async Task Start(SpeechRecognitionOptions? options = null)
    {
        // Ended under it (a fatal problem): it's let go of before listening again.
        if (this.listening is { IsListening: false } ended)
            await this.LeaveAsync(ended, graceful: false);
        if (this.listening != null)
            throw new InvalidOperationException("The Assistant is already listening.");
        var joined = await speech.ListenAsync(new SpeechListenOptions
        {
            Culture = options?.Culture,
            PreferOnDevice = options?.PreferOnDevice == true,
            SilenceTimeout = options?.SilenceTimeout,
            EchoCancellation = options?.AudioProcessing?.EchoCancellation == true
        });
        this.listening = joined;
        this.reading = Task.Run(() => this.ReadAsync(joined));
    }

    /// <summary>Leaves the listening once the phrase being said is heard: the conversation takes it as said.</summary>
    public Task Stop() => this.listening is { } joined ? this.LeaveAsync(joined, graceful: true) : Task.CompletedTask;

    async Task LeaveAsync(SpeechListening joined, bool graceful)
    {
        var reading = this.reading;
        if (ReferenceEquals(this.listening, joined))
        {
            this.listening = null;
            this.reading = null;
        }
        if (graceful)
            await joined.StopAsync();
        else
            await joined.DisposeAsync();
        if (reading != null)
            await reading;
    }

    /// <summary>Everything heard, passed on as the recognizer would: words, and problems (a fatal one after it has stopped listening).</summary>
    async Task ReadAsync(SpeechListening joined)
    {
        try
        {
            await foreach (var heard in joined)
            {
                if (heard.Error is { } error)
                    this.Error?.Invoke(this, error);
                else
                    this.ResultReceived?.Invoke(this, new SpeechRecognitionResult(heard.Text, heard.IsFinal));
            }
        }
        catch (Exception ex)
        {
            this.Error?.Invoke(this, new SpeechRecognitionError(ex.Message, ex));
        }
    }
}

/// <summary>
/// The computer's voice, as the Assistant reads replies aloud: silent when that's turned off in Settings, or where
/// the head has no voice (Linux), so the conversation still listens and the reply shows. It speaks through the speakers
/// picked in Settings (<see cref="SpeechOutput"/>).
/// </summary>
sealed class AssistantTextToSpeech(ITextToSpeechService? voice, AssistantSettings settings, SpeechOutput speakers) : ITextToSpeechService
{
    ITextToSpeechService? Speaking => settings.AssistantVoiceSpeaks && voice?.IsSupported == true ? voice : null;

    public bool IsSupported => true;
    public bool IsSpeaking => voice?.IsSpeaking == true;
    public bool CanSynthesizeToStream => this.Speaking?.CanSynthesizeToStream == true;
    public bool IsPlayerAnalysisSupported => false;

    public event EventHandler<double>? AudioLevelChanged
    {
        add { }
        remove { }
    }

    public Task<IReadOnlyList<VoiceInfo>> GetVoicesAsync(System.Globalization.CultureInfo? culture = null, CancellationToken cancellationToken = default)
        => voice?.GetVoicesAsync(culture, cancellationToken) ?? Task.FromResult<IReadOnlyList<VoiceInfo>>([]);

    public Task SpeakAsync(string text, TextToSpeechOptions? options = null, CancellationToken cancellationToken = default)
        => this.Speaking?.SpeakAsync(text, speakers.Apply(options), cancellationToken) ?? Task.CompletedTask;

    public Task StopAsync() => voice?.StopAsync() ?? Task.CompletedTask;

    public Task<Stream> SynthesizeToStreamAsync(string text, TextToSpeechOptions? options = null, CancellationToken cancellationToken = default)
        => this.Speaking is { } speaking
            ? speaking.SynthesizeToStreamAsync(text, options, cancellationToken)
            : throw new NotSupportedException();
}

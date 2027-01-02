using Shiny;
using Notcho.Screen;
using Shiny.Speech;

namespace Notcho.Services;

/// <summary>
/// Notcho's one listening (<see cref="SpeechToText.ListenAsync"/>, the engine Settings ▸ Speech picks) as the Assistant's
/// voice conversation hears through it: each <see cref="Start"/> joins it and each <see cref="Stop"/> leaves, so live
/// captions and the Teleprompter go on hearing alongside. Never registered as an <see cref="ISpeechToTextService"/>:
/// that list is the heads' own recognizers, which <see cref="SpeechToText"/> chooses among.
/// </summary>
/// <remarks>
/// With Screen on, a phrase is handed on at the person's first pause (<see cref="EarlyPhrase"/>, the Screen's
/// <c>AssistantScreenEarlyPause</c>), so a screen turn starts planning while they finish; what they say after it goes to
/// <see cref="ScreenTalk"/> for the running turn, never to the conversation as a phrase of its own.
/// </remarks>
sealed class AssistantSpeechToText(SpeechToText speech, ScreenTalk? talk = null, Func<TimeSpan?>? earlyPause = null, TimeProvider? time = null) : ISpeechToTextService
{
    SpeechListening? listening;
    EarlyPhrase? phrase;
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
        // A phrase handed on early and still being finished: what's left of it is the running turn's, and a new phrase
        // starts afresh.
        else if (this.listening is { } finishing && this.phrase is { EndedEarly: true })
            await this.LeaveAsync(finishing, graceful: false);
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
        var phrase = this.phrase = new EarlyPhrase((text, isFinal) => this.ResultReceived?.Invoke(this, new SpeechRecognitionResult(text, isFinal)), earlyPause?.Invoke(), talk, time);
        this.reading = Task.Run(() => this.ReadAsync(joined, phrase));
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
    async Task ReadAsync(SpeechListening joined, EarlyPhrase phrase)
    {
        try
        {
            await foreach (var heard in joined)
            {
                if (heard.Error is { } error)
                    this.Error?.Invoke(this, error);
                else
                    phrase.Heard(heard.Text, heard.IsFinal);
            }
        }
        catch (Exception ex)
        {
            this.Error?.Invoke(this, new SpeechRecognitionError(ex.Message, ex));
        }
        finally
        {
            phrase.Ended();
            phrase.Dispose();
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

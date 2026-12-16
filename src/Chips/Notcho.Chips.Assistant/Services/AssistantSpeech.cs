using Shiny;
using Shiny.Speech;

namespace Notcho.Services;

/// <summary>
/// Notcho's one speech recognizer (<see cref="SpeechToText"/>, the engine Settings ▸ Speech picks) as the Assistant's
/// voice conversation hears through it. Never registered as an <see cref="ISpeechToTextService"/>: that list is the
/// heads' own recognizers, which <see cref="SpeechToText"/> chooses among. Results are passed on only while the
/// Assistant is the one listening, as the recognizer is shared with Notes, Translation and the Teleprompter.
/// </summary>
sealed class AssistantSpeechToText : ISpeechToTextService
{
    readonly SpeechToText speech;
    bool listening;

    public AssistantSpeechToText(SpeechToText speech)
    {
        this.speech = speech;
        speech.ResultReceived += (_, result) =>
        {
            if (this.listening)
                this.ResultReceived?.Invoke(this, result);
        };
        speech.Error += (_, error) =>
        {
            if (this.listening)
                this.Error?.Invoke(this, error);
        };
    }

    public bool IsSupported => this.speech.IsSupported;
    public bool IsListening => this.listening && this.speech.IsListening;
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

    public Task<AccessState> RequestAccess() => this.speech.RequestAccess();

    public async Task Start(SpeechRecognitionOptions? options = null)
    {
        this.listening = true;
        try
        {
            await this.speech.Start(options);
        }
        catch
        {
            this.listening = false;
            throw;
        }
    }

    public async Task Stop()
    {
        if (!this.listening)
            return;
        try
        {
            await this.speech.Stop();
        }
        finally
        {
            this.listening = false;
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

using Shiny;
using Shiny.Speech;

namespace Notcho.Services;

/// <summary>
/// What live captions listen with, as they see it: Notcho's one recognizer (<see cref="SpeechToText"/>), which hears a
/// paired phone instead of the computer's microphone while one is attached. Its own interface so the captions' rules are
/// tested with a fake, never a microphone.
/// </summary>
interface ICaptionsHearing
{
    /// <summary>The recognizer is listening, for captions or anyone else.</summary>
    bool IsListening { get; }

    /// <summary>A paired phone is the microphone now: starting hears it.</summary>
    bool FromPhone { get; }

    /// <summary>Why listening can't start now (no model for the engine picked, or none to hear a phone), as a sentence; null when it can.</summary>
    string? Problem { get; }

    /// <summary>Asks for the microphone where it's this computer's: true when it may listen.</summary>
    Task<bool> RequestAccessAsync();

    /// <summary>Starts listening without end, phrase after phrase, until stopped. Throws with a sentence when it can't.</summary>
    Task StartAsync();

    Task StopAsync();

    /// <summary>Words heard: a phrase growing as it's said, then final. Raised on any thread.</summary>
    event EventHandler<(string Text, bool IsFinal)>? Heard;

    /// <summary>The recognizer had a problem, said in a sentence; it may have stopped. Raised on any thread.</summary>
    event EventHandler<string>? Failed;
}

/// <summary>Live captions' ears: <see cref="SpeechToText"/>, with the settings a long, unbroken listen wants.</summary>
sealed class CaptionsHearing : ICaptionsHearing
{
    /// <summary>
    /// A pause this long ends a phrase, committing its line: short, so a line is settled soon after it's said, but
    /// longer than a breath mid-sentence. The recognizer goes on listening for the next phrase.
    /// </summary>
    static readonly TimeSpan PhraseEnds = TimeSpan.FromSeconds(1.2);

    readonly SpeechToText speech;

    public CaptionsHearing(SpeechToText speech)
    {
        this.speech = speech;
        speech.ResultReceived += (_, result) => this.Heard?.Invoke(this, (result.Text ?? "", result.IsFinal));
        speech.Error += (_, error) => this.Failed?.Invoke(this, error.Message == SpeechText.Switched ? error.Message : VoiceNotesText.Explain(error.Message));
    }

    public bool IsListening => this.speech.IsListening;

    public bool FromPhone => this.speech.FromPhone;

    public string? Problem
    {
        get
        {
            // A phone is heard only by a model on this computer; the computer's microphone by the engine Settings picks.
            if (this.speech.Hearing == null || (!this.speech.FromPhone && this.speech.NeedsModel))
                return SpeechText.NeedsModel;
            return null;
        }
    }

    public async Task<bool> RequestAccessAsync()
    {
        if (this.speech.FromPhone)
            return true;
        return await this.speech.RequestAccess().ConfigureAwait(true) == AccessState.Available;
    }

    public Task StartAsync() => this.speech.Start(new SpeechRecognitionOptions
    {
        // On the device where it can be: no network round trip, and no cap on how long a talk may be.
        PreferOnDevice = true,
        SilenceTimeout = PhraseEnds
    });

    public Task StopAsync() => this.speech.Stop();

    public event EventHandler<(string Text, bool IsFinal)>? Heard;

    public event EventHandler<string>? Failed;
}

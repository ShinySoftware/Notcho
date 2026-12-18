namespace Notcho.Services;

/// <summary>
/// What live captions listen with, as they see it: Notcho's one listening (<see cref="SpeechToText.ListenAsync"/>), shared
/// with every other feature that hears, which hears a paired phone instead of the computer's microphone while one is
/// attached. Its own interface so the captions' rules are tested over a fake recognizer, never a microphone.
/// </summary>
interface ICaptionsHearing
{
    /// <summary>
    /// Joins the listening, phrase after phrase without end, until captions leave it. Throws
    /// <see cref="SpeechUnavailableException"/> when it can't (not allowed, or no model), with a sentence to show.
    /// </summary>
    Task<SpeechListening> ListenAsync();
}

/// <summary>Live captions' ears: <see cref="SpeechToText"/>, with what a long, unbroken listen wants.</summary>
sealed class CaptionsHearing(SpeechToText speech) : ICaptionsHearing
{
    /// <summary>
    /// A pause this long ends a phrase, committing its line: short, so a line is settled soon after it's said, but
    /// longer than a breath mid-sentence. The recognizer goes on listening for the next phrase.
    /// </summary>
    static readonly TimeSpan PhraseEnds = TimeSpan.FromSeconds(1.2);

    public Task<SpeechListening> ListenAsync() => speech.ListenAsync(new SpeechListenOptions
    {
        // On the device where it can be: no network round trip, and no cap on how long a talk may be.
        PreferOnDevice = true,
        SilenceTimeout = PhraseEnds
    });
}

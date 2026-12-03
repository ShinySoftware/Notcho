using Foundation;
using Shiny;
using Speech;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.MacOS;

/// <summary>
/// A recorded note's words, from Apple's speech recognizer reading the file: on the Mac itself where it can
/// (no network, and no limit on a note's length), else through Apple's servers, which take about a minute.
/// </summary>
[Singleton]
sealed class MacVoiceTranscriber : IVoiceTranscriber
{
    /// <summary>kAFAssistantErrorDomain's "no speech detected".</summary>
    const nint NoSpeech = 1110;

    readonly MacVoiceTranscriberLocalized l;

    public MacVoiceTranscriber(Notcho.MacOS.MacVoiceTranscriberLocalized l) => this.l = l;

    public bool IsAvailable => true;

    public async Task<string> TranscribeAsync(string path, CancellationToken cancellationToken)
    {
        var status = await Authorize().ConfigureAwait(false);
        if (status != SFSpeechRecognizerAuthorizationStatus.Authorized)
            throw new InvalidOperationException(this.l.AllowSpeech);

        using var recognizer = new SFSpeechRecognizer(NSLocale.CurrentLocale);
        if (!recognizer.Available)
            throw new InvalidOperationException(this.l.NotAvailable);

        using var url = NSUrl.FromFilename(path);
        using var request = new SFSpeechUrlRecognitionRequest(url)
        {
            ShouldReportPartialResults = false,
            RequiresOnDeviceRecognition = recognizer.SupportsOnDeviceRecognition,
            AddsPunctuation = true
        };

        var done = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var task = recognizer.GetRecognitionTask(request, (result, error) =>
        {
            if (result?.Final == true)
                done.TrySetResult(result.BestTranscription.FormattedString);
            else if (error?.Code == NoSpeech)
                // No speech in it at all comes back as an error; that's a note with no words, not a failure.
                done.TrySetResult("");
            else if (error != null)
                done.TrySetException(new InvalidOperationException(VoiceNotesText.Explain(error.LocalizedDescription)));
        });
        using var cancel = cancellationToken.Register(() => task.Cancel());
        return await done.Task.ConfigureAwait(false);
    }

    static Task<SFSpeechRecognizerAuthorizationStatus> Authorize()
    {
        var status = SFSpeechRecognizer.AuthorizationStatus;
        if (status != SFSpeechRecognizerAuthorizationStatus.NotDetermined)
            return Task.FromResult(status);
        var answer = new TaskCompletionSource<SFSpeechRecognizerAuthorizationStatus>(TaskCreationOptions.RunContinuationsAsynchronously);
        SFSpeechRecognizer.RequestAuthorization(s => answer.TrySetResult(s));
        return answer.Task;
    }
}

using Shiny;
using Shiny.Speech.Whisper;

namespace Notcho.Services;

/// <summary>
/// Whisper's turn: one recording transcribed at a time, whether it's Episode's queue or another chip asking through
/// <see cref="EpisodeTranscriber"/>, as two at once would only each go at half the speed and hold two models' memory.
/// </summary>
[Singleton]
public sealed class EpisodeWhisperTurn
{
    readonly SemaphoreSlim turn = new(1, 1);

    /// <summary>Waits for the turn; disposing what comes back gives it up.</summary>
    public async Task<IDisposable> TakeAsync(CancellationToken cancellationToken)
    {
        await this.turn.WaitAsync(cancellationToken).ConfigureAwait(false);
        return new Release(this.turn);
    }

    sealed class Release(SemaphoreSlim turn) : IDisposable
    {
        int released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref this.released, 1) == 0)
                turn.Release();
        }
    }
}

/// <summary>
/// Episode's transcription step for another chip (Meeting minutes): a recording's sound taken out by the system's
/// decoders, as Episode's own are, then transcribed by Whisper with the time of each phrase. Only the step, not the queue:
/// what another chip records is its own (a meeting is private, and it keeps it in its own list), so it never shows in
/// Episode's list or its exports. The WAV Whisper reads is deleted once it's done.
/// </summary>
[Singleton]
public sealed class EpisodeTranscriber : IRecordingTranscriber
{
    readonly SpeechToText speech;
    readonly EpisodeMedia media;
    readonly EpisodeWhisperTurn turn;
    readonly EpisodeServiceLocalized l;
    readonly string folder;

    public EpisodeTranscriber(SpeechToText speech, EpisodeMedia media, EpisodeWhisperTurn turn, Notcho.Services.EpisodeServiceLocalized l)
    {
        this.speech = speech;
        this.media = media;
        this.turn = turn;
        this.l = l;
        this.folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Notcho", "Episodes", "Transcribing");
        speech.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public bool CanTranscribe => this.speech.Models.IsSelectedReady && this.media.CanExtract;

    public string? WhyNot => !this.speech.Models.IsSelectedReady ? this.l.NeedsWhisperModel : !this.media.CanExtract ? this.l.NoDecoders : null;

    /// <summary>Settings ▸ Speech (its page id), where Whisper's model is downloaded.</summary>
    public string? SettingsPage => this.speech.Models.IsSelectedReady ? null : "Speech";

    public event EventHandler? Changed;

    public async Task<RecordingTranscript> TranscribeAsync(string path, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        if (!this.CanTranscribe)
            throw new InvalidOperationException(this.WhyNot);
        if (!File.Exists(path))
            throw new InvalidOperationException(this.l.FileGone);

        using var _ = await this.turn.TakeAsync(cancellationToken).ConfigureAwait(false);
        Directory.CreateDirectory(this.folder);
        var wav = Path.Combine(this.folder, Guid.NewGuid().ToString("N") + ".wav");
        try
        {
            // Taking the sound out is quick next to Whisper: a tenth of the bar, the rest Whisper's.
            await this.media.ExtractAudioAsync(path, wav, new Part(progress, 0, 0.1), cancellationToken).ConfigureAwait(false);
            using var timing = Usage.Time("episode.transcribe");
            var result = await this.speech.Whisper.TranscribeFileAsync(wav, new WhisperTranscriptionOptions { Progress = new Part(progress, 0.1, 0.9) }, cancellationToken).ConfigureAwait(false);
            if (!result.HasSpeech)
                throw new InvalidOperationException(this.l.NoSpeech);
            var lines = result.Segments
                .Where(s => !String.IsNullOrWhiteSpace(s.Text))
                .Select(s => new TranscriptLine(s.Start.TotalSeconds, s.End.TotalSeconds, s.Text.Trim()))
                .ToList();
            return new RecordingTranscript(lines, result.AudioDuration.TotalSeconds, result.Language);
        }
        catch (EpisodeCantReadException cant)
        {
            throw new InvalidOperationException(this.l.CantReadFormat(cant.Extension.TrimStart('.').ToUpperInvariant()), cant);
        }
        finally
        {
            try
            {
                File.Delete(wav);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>A step's progress as part of the whole: from <paramref name="from"/>, <paramref name="share"/> of it.</summary>
    sealed class Part(IProgress<double>? whole, double from, double share) : IProgress<double>
    {
        public void Report(double value) => whole?.Report(from + Math.Clamp(value, 0, 1) * share);
    }
}

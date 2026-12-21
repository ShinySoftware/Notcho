using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// Episode: recordings (audio or video) dropped or picked, and links typed or pasted (YouTube videos, playlists and
/// channels through YoutubeExplode, or straight to a recording), their sound read by the system's own decoders (nothing
/// to install), transcribed by Dictation's Whisper and written up by the Assistant's AI service
/// (titles, descriptions, YouTube chapters, tags), with subtitles from the transcript. A queue taken one at a time, for
/// backfilling a channel, and a list of those done to copy from, save as Markdown or SRT, or delete. Its transcription step
/// alone is another chip's too (<see cref="IRecordingTranscriber"/>, Meeting minutes'), one recording at a time with the queue.
/// </summary>
public sealed class EpisodeChip : NotchoChip
{
    public const string TabId = "Episode";

    public override string Id => "episode";

    public override void Configure(ChipBuilder chip)
    {
        chip.Requires(SpeechChip.ChipId);
        chip.Services.AddEpisodeChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Tab<EpisodeTab>(t =>
        {
            t.Id = TabId;
            t.Symbol = "captions.bubble";
            t.Name = sp => sp.GetRequiredService<EpisodeChipLocalized>().Episode;
            t.Keywords = sp => sp.GetRequiredService<EpisodeChipLocalized>().EpisodeKeywords;
            t.About = sp => sp.GetRequiredService<EpisodeChipLocalized>().EpisodeAbout;
            t.Group = TabGroup.Tools;
            t.GroupOrder = 6;
            // Files are dropped on the notch, and an episode is read in full: not a desktop widget.
            t.CanBeWidget = false;
            t.RebuildOn<EpisodeService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
        });
        chip.Notch<EpisodeNotch>();
        chip.DropTarget<EpisodeDropTarget>();
        chip.Services.AddSingleton<EpisodeStart>();
        chip.Lifecycle<EpisodeStart>();
    }
}

/// <summary>The one under way getting further moves the open tab's bar in place, rather than building it again.</summary>
sealed class EpisodeNotch(EpisodeService episodes) : NotchBehaviour
{
    public override void Attach(INotch notch) => this.On(h => episodes.ProgressChanged += h, h => episodes.ProgressChanged -= h, () =>
    {
        if (notch.IsShowing(EpisodeChip.TabId) && notch.Body is EpisodeTab open)
            open.ShowProgress();
    });
}

/// <summary>Into the Episode queue: offered while recordings are dragged over the notch, and every drop's while its tab shows.</summary>
sealed class EpisodeDropTarget(EpisodeService episodes, EpisodeChipLocalized l) : IFileDropTarget
{
    public string Id => "episode";
    public int Order => 40;
    public string Symbol => "captions.bubble";
    public Color Tint => Ui.Pink;
    public string Title => l.Transcribe;
    public string Detail => l.TranscribeDetail;
    public string? TakesDropsOn => EpisodeChip.TabId;
    public bool Offers(IReadOnlyList<string> paths) => paths.Any(EpisodeText.IsMedia);

    public void Drop(IReadOnlyList<string> paths, INotch notch)
    {
        episodes.AddFiles(paths);
        notch.Open(EpisodeChip.TabId);
    }
}

/// <summary>Reads the episodes kept on this computer at start, and carries on with a queue left when Notcho quit.</summary>
sealed class EpisodeStart(EpisodeService episodes) : IChipLifecycle
{
    public Task StartAsync(CancellationToken ct)
    {
        episodes.Start();
        return Task.CompletedTask;
    }
}

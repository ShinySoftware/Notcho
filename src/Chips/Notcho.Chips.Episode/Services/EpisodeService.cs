using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Shiny;
using Shiny.Speech.Whisper;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// The Episode tab's queue and list: recordings dropped or picked, and links typed or pasted, taken one at a time
/// (downloaded, their sound taken out, transcribed by Whisper, then titles, descriptions, chapters and tags written by the
/// Assistant's AI service), and kept once done, to copy from, save as Markdown or subtitles, or delete. Made for
/// backfilling a channel: a YouTube playlist's or channel's link opens out into its videos, and what's already here is
/// never added twice.
/// </summary>
/// <remarks>
/// <para>
/// Each episode is a JSON file of its own in Notcho's folder, written as it moves on, so a queue left when Notcho quits
/// carries on at the next start (what was under way starts again). Downloads and the WAV Whisper reads are deleted once
/// it's transcribed: only the text is kept.
/// </para>
/// <para>
/// Whisper is Dictation's (the model picked in Settings), the only engine that says when each phrase was said, which the
/// subtitles and the chapters need. Without its model the queue waits; without an AI service an episode is still
/// transcribed, and written when one is set up (Write).
/// </para>
/// </remarks>
[Singleton]
public sealed class EpisodeService
{
    static readonly TimeSpan ProgressEvery = TimeSpan.FromMilliseconds(250);
    static readonly TimeSpan CopiedFor = TimeSpan.FromSeconds(1.5);

    readonly SpeechToText speech;
    readonly EpisodeMedia media;
    readonly EpisodeYouTube youtube;
    readonly IEnumerable<IAiChat> chats;
    readonly EpisodeWhisperTurn turn;
    readonly IFileDialogs dialogs;
    readonly IDispatcher dispatcher;
    readonly IClipboard clipboard;
    readonly EpisodeServiceLocalized l;
    readonly ILogger logger;
    readonly Lock gate = new();
    readonly List<EpisodeItem> items = [];
    readonly string folder;
    readonly string downloads;
    bool running;
    CancellationTokenSource? working;
    string? workingId;
    DateTimeOffset lastProgress;
    int copiedToken;

    public EpisodeService(SpeechToText speech, EpisodeMedia media, EpisodeYouTube youtube, IEnumerable<IAiChat> chats, EpisodeWhisperTurn turn, IFileDialogs dialogs, IDispatcher dispatcher, IClipboard clipboard, Notcho.Services.EpisodeServiceLocalized l, ILogger<EpisodeService> logger)
    {
        this.speech = speech;
        this.media = media;
        this.youtube = youtube;
        this.chats = chats;
        this.turn = turn;
        this.dialogs = dialogs;
        this.dispatcher = dispatcher;
        this.clipboard = clipboard;
        this.l = l;
        this.logger = logger;
        this.folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Notcho", "Episodes");
        this.downloads = Path.Combine(this.folder, "Downloads");
        // Whisper's model arriving (or another picked) lets a waiting queue go on.
        speech.Changed += (_, _) =>
        {
            this.Kick();
            this.Raise();
        };
    }

    /// <summary>Anything about the episodes changed but how far the one under way has got: the tab is built again.</summary>
    public event EventHandler? Changed;

    /// <summary>The one under way got further: the tab moves its bar in place.</summary>
    public event EventHandler? ProgressChanged;

    /// <summary>Every episode, in the order added.</summary>
    public IReadOnlyList<EpisodeItem> Items
    {
        get
        {
            lock (this.gate)
                return this.items.ToList();
        }
    }

    /// <summary>The ones waiting, under way or stopped: the queue, in order.</summary>
    public IReadOnlyList<EpisodeItem> Queue => this.Items.Where(i => i.State != EpisodeState.Done).ToList();

    /// <summary>The ones done: the list, last done first.</summary>
    public IReadOnlyList<EpisodeItem> Done => this.Items.Where(i => i.State == EpisodeState.Done).OrderByDescending(i => i.Finished ?? i.Added).ToList();

    /// <summary>The episode the tab shows in full; null for the list.</summary>
    public EpisodeItem? Open => this.OpenId is { } id ? this.Find(id) : null;

    public string? OpenId { get; private set; }

    /// <summary>The episode whose Delete was pressed, asking to be sure.</summary>
    public string? ConfirmingDelete { get; private set; }

    /// <summary>What was just copied ("&lt;id&gt;/titles"), shown ticked for a moment.</summary>
    public string? Copied { get; private set; }

    /// <summary>Whisper has its model, so the queue can be transcribed.</summary>
    public bool CanTranscribe => this.speech.Models.IsSelectedReady;

    /// <summary>The Whisper model in use, by name, for the tab to say.</summary>
    public string WhisperModel => this.speech.Models.Selected.FileName;

    /// <summary>Something here can take the sound out of a recording (the system can, but on a Linux without GStreamer).</summary>
    public bool CanExtract => this.media.CanExtract;

    /// <summary>The AI service that writes, when one is set up and ready.</summary>
    public IAiChat? Writer => this.chats.FirstOrDefault(c => c.IsReady);

    /// <summary>Reads the episodes kept here, and carries on with the queue.</summary>
    public void Start()
    {
        Directory.CreateDirectory(this.folder);
        Directory.CreateDirectory(this.downloads);
        // What was being downloaded when Notcho quit starts again from nothing.
        foreach (var leftover in Directory.EnumerateFiles(this.downloads))
            TryDelete(leftover);

        var loaded = new List<EpisodeItem>();
        foreach (var file in Directory.EnumerateFiles(this.folder, "*.json"))
        {
            var item = this.Read(file);
            if (item != null)
                loaded.Add(item);
        }
        foreach (var item in loaded.Where(i => i.IsWorking))
            item.State = EpisodeState.Waiting;
        lock (this.gate)
        {
            this.items.Clear();
            this.items.AddRange(loaded.OrderBy(i => i.Added));
        }
        this.Raise();
        this.Kick();
    }

    EpisodeItem? Read(string file)
    {
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllText(file), EpisodeJson.Default.EpisodeItem);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            this.logger.LogWarning(ex, "Couldn't read episode {File}", file);
            return null;
        }
    }

    /// <summary>Recordings dropped or picked, onto the end of the queue: those already here, and anything that isn't a recording, left out.</summary>
    public int AddFiles(IEnumerable<string> paths)
        => this.Add(paths.Where(p => File.Exists(p) && EpisodeText.IsMedia(p)).Select(p => (p, Path.GetFileNameWithoutExtension(p))));

    /// <summary>The links in what was typed or pasted, onto the end of the queue. How many were new.</summary>
    public int AddLinks(string? text)
        => this.Add(EpisodeText.Links(text).Select(EpisodeYouTube.Canonical).Distinct(StringComparer.Ordinal).Select(link => (link, Uri.TryCreate(link, UriKind.Absolute, out var uri) ? uri.Host + uri.PathAndQuery : link)));

    int Add(IEnumerable<(string Source, string Name)> sources)
    {
        var added = new List<EpisodeItem>();
        lock (this.gate)
        {
            foreach (var (source, name) in sources.Where(s => !this.items.Any(i => SameSource(i.Source, s.Source))))
            {
                var item = new EpisodeItem { Source = source, Name = name, Added = DateTimeOffset.Now, State = EpisodeState.Waiting };
                this.items.Add(item);
                added.Add(item);
            }
        }
        foreach (var item in added)
            this.Save(item);
        if (added.Count > 0)
        {
            Usage.Action("episode.add", ("count", added.Count.ToString()));
            this.Raise();
            this.Kick();
        }
        return added.Count;
    }

    static bool SameSource(string a, string b)
        => EpisodeText.IsLink(a) ? String.Equals(a, b, StringComparison.Ordinal) : String.Equals(Path.GetFullPath(a), Path.GetFullPath(b), OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);

    /// <summary>Takes one out of the queue, stopping it if it's under way. Done ones go through <see cref="Delete"/>.</summary>
    public void Remove(string id)
    {
        if (this.Find(id) is not { } item || item.State == EpisodeState.Done)
            return;
        this.Forget(item);
    }

    /// <summary>Every one in the queue, stopped or waiting, taken out (the one under way stopped).</summary>
    public void ClearQueue()
    {
        foreach (var item in this.Queue)
            this.Forget(item);
    }

    /// <summary>Asks to be sure before a done episode is deleted (see <see cref="Delete"/>); null calls it off.</summary>
    public void AskToDelete(string? id)
    {
        this.ConfirmingDelete = id;
        this.Raise();
    }

    /// <summary>Deletes a done episode, its transcript and all, once <see cref="AskToDelete"/> was answered.</summary>
    public void Delete(string id)
    {
        if (this.ConfirmingDelete != id || this.Find(id) is not { } item)
            return;
        this.ConfirmingDelete = null;
        if (this.OpenId == id)
            this.OpenId = null;
        Usage.Action("episode.delete");
        this.Forget(item);
    }

    void Forget(EpisodeItem item)
    {
        if (this.workingId == item.Id)
            this.working?.Cancel();
        lock (this.gate)
            this.items.Remove(item);
        TryDelete(this.PathOf(item));
        this.Raise();
    }

    /// <summary>A stopped one goes back in the queue; a done one without what's written is written again.</summary>
    public void Retry(string id)
    {
        if (this.Find(id) is not { } item || item.IsWorking)
            return;
        item.State = EpisodeState.Waiting;
        item.Error = null;
        item.WriteProblem = null;
        this.Save(item);
        this.Raise();
        this.Kick();
    }

    /// <summary>Shows an episode in full on the tab; null goes back to the list.</summary>
    public void Show(string? id)
    {
        this.OpenId = id;
        this.ConfirmingDelete = null;
        if (id != null)
            Usage.Action("episode.open");
        this.Raise();
    }

    /// <summary>Puts text on the clipboard, and shows <paramref name="key"/>'s button ticked for a moment.</summary>
    public void Copy(string key, string text)
    {
        _ = this.clipboard.SetTextAsync(text);
        this.Copied = key;
        var token = ++this.copiedToken;
        this.Raise();
        this.dispatcher.DispatchDelayed(CopiedFor, () =>
        {
            if (token != this.copiedToken)
                return;
            this.Copied = null;
            this.Raise();
        });
    }

    /// <summary>The episode as one Markdown document.</summary>
    public string Markdown(EpisodeItem item) => EpisodeText.Markdown(item, this.Headings);

    EpisodeHeadings Headings => new(this.l.Source, this.l.Length, this.l.Titles, this.l.Description, this.l.ShortDescription, this.l.Chapters, this.l.Tags, this.l.Transcript);

    /// <summary>Saves the episode's Markdown document where the person chooses.</summary>
    public async Task SaveMarkdownAsync(string id)
    {
        if (this.Find(id) is not { } item)
            return;
        var path = await this.dialogs.SaveAsync(this.l.SaveMarkdown, EpisodeText.FileName(item.Name) + ".md");
        if (path == null)
            return;
        await File.WriteAllTextAsync(path, this.Markdown(item));
        Usage.Action("episode.save", ("kind", "markdown"));
    }

    /// <summary>Saves the episode's subtitles (SRT) where the person chooses.</summary>
    public async Task SaveSubtitlesAsync(string id)
    {
        if (this.Find(id) is not { } item)
            return;
        var path = await this.dialogs.SaveAsync(this.l.SaveSubtitles, EpisodeText.FileName(item.Name) + ".srt");
        if (path == null)
            return;
        await File.WriteAllTextAsync(path, EpisodeText.Srt(item.Lines));
        Usage.Action("episode.save", ("kind", "srt"));
    }

    /// <summary>Every done episode into a folder the person chooses: its Markdown document and its subtitles, each named for it.</summary>
    public async Task<int> ExportAllAsync()
    {
        var done = this.Done;
        if (done.Count == 0)
            return 0;
        var target = await this.dialogs.PickFolderAsync(this.l.ExportAll);
        if (target == null)
            return 0;
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in done)
        {
            var name = EpisodeText.FileName(item.Name);
            var unique = name;
            for (var n = 2; !used.Add(unique); n++)
                unique = $"{name} ({n})";
            await File.WriteAllTextAsync(Path.Combine(target, unique + ".md"), this.Markdown(item));
            if (item.Lines.Count > 0)
                await File.WriteAllTextAsync(Path.Combine(target, unique + ".srt"), EpisodeText.Srt(item.Lines));
        }
        Usage.Action("episode.export", ("count", done.Count.ToString()));
        return done.Count;
    }

    EpisodeItem? Find(string id)
    {
        lock (this.gate)
            return this.items.FirstOrDefault(i => i.Id == id);
    }

    /// <summary>Starts the queue going, unless it already is.</summary>
    void Kick()
    {
        lock (this.gate)
        {
            if (this.running)
                return;
            this.running = true;
        }
        _ = Task.Run(this.WorkAsync);
    }

    /// <summary>The next that can go on now: one already transcribed (to be written), or any, once Whisper has its model.</summary>
    EpisodeItem? Next()
    {
        var canTranscribe = this.CanTranscribe;
        return this.items.FirstOrDefault(i => i.State == EpisodeState.Waiting && (i.Lines.Count > 0 || canTranscribe));
    }

    async Task WorkAsync()
    {
        while (true)
        {
            EpisodeItem? item;
            CancellationTokenSource cancel;
            lock (this.gate)
            {
                item = this.Next();
                if (item == null)
                {
                    this.running = false;
                    return;
                }
                cancel = new CancellationTokenSource();
                this.working = cancel;
                this.workingId = item.Id;
            }
            try
            {
                await this.ProcessAsync(item, cancel.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested)
            {
                // Taken out of the queue while it was under way: Forget has it.
            }
            catch (Exception ex)
            {
                this.logger.LogWarning(ex, "Episode {Name} failed", item.Name);
                item.State = EpisodeState.Failed;
                item.Error = ex switch
                {
                    EpisodeNotARecordingException => this.l.NotARecording,
                    EpisodeYouTubeException youtube => this.l.YouTubeRefusedFormat(youtube.Message),
                    EpisodeCantReadException cant => this.l.CantReadFormat(cant.Extension.TrimStart('.').ToUpperInvariant()),
                    _ => ex.Message
                };
                item.Progress = null;
                this.SaveIfKept(item);
                this.Raise();
            }
            finally
            {
                lock (this.gate)
                {
                    this.working = null;
                    this.workingId = null;
                }
                cancel.Dispose();
            }
        }
    }

    async Task ProcessAsync(EpisodeItem item, CancellationToken ct)
    {
        if (item.Lines.Count == 0)
        {
            if (EpisodeYouTube.Kind(item.Source) is EpisodeLinkKind.Playlist or EpisodeLinkKind.Channel)
            {
                await this.OpenOutAsync(item, ct).ConfigureAwait(false);
                return;
            }
            await this.TranscribeAsync(item, ct).ConfigureAwait(false);
        }
        await this.WriteAsync(item, ct).ConfigureAwait(false);
    }

    /// <summary>A YouTube playlist or channel is replaced in the queue, where it was, by its videos (those not already here).</summary>
    async Task OpenOutAsync(EpisodeItem item, CancellationToken ct)
    {
        this.Step(item, EpisodeState.Fetching);
        var links = await this.youtube.VideosAsync(item.Source, ct).ConfigureAwait(false);
        if (links.Count == 0)
            throw new InvalidOperationException(this.l.NothingAtLink);

        var added = new List<EpisodeItem>();
        lock (this.gate)
        {
            var at = this.items.IndexOf(item);
            if (at < 0)
                return;
            this.items.RemoveAt(at);
            foreach (var link in links.Where(link => !this.items.Any(i => SameSource(i.Source, link.Url))))
            {
                var video = new EpisodeItem
                {
                    Source = link.Url,
                    Name = link.Title ?? link.Url,
                    Added = item.Added,
                    State = EpisodeState.Waiting
                };
                this.items.Insert(at + added.Count, video);
                added.Add(video);
            }
        }
        TryDelete(this.PathOf(item));
        foreach (var video in added)
            this.Save(video);
        Usage.Action("episode.playlist", ("count", added.Count.ToString()));
        this.Raise();
    }

    async Task TranscribeAsync(EpisodeItem item, CancellationToken ct)
    {
        var downloaded = (string?)null;
        var wav = Path.Combine(this.downloads, item.Id + ".wav");
        try
        {
            var input = item.Source;
            if (item.IsLink)
            {
                this.Step(item, EpisodeState.Fetching);
                var (path, title) = EpisodeYouTube.Kind(item.Source) == EpisodeLinkKind.Video
                    ? await this.youtube.DownloadAsync(item.Source, this.downloads, item.Id, this.ProgressOf(item), ct).ConfigureAwait(false)
                    : await EpisodeMedia.DownloadAsync(item.Source, this.downloads, item.Id, this.ProgressOf(item), ct).ConfigureAwait(false);
                downloaded = path;
                input = path;
                if (title is { Length: > 0 })
                    item.Name = title;
            }
            else if (!File.Exists(input))
            {
                throw new InvalidOperationException(this.l.FileGone);
            }

            this.Step(item, EpisodeState.Preparing);
            await this.media.ExtractAudioAsync(input, wav, this.ProgressOf(item), ct).ConfigureAwait(false);

            // Another chip's recording (a meeting) may have Whisper: this one waits its turn.
            using var whisper = await this.turn.TakeAsync(ct).ConfigureAwait(false);
            this.Step(item, EpisodeState.Transcribing);
            using var timing = Usage.Time("episode.transcribe");
            var result = await this.speech.Whisper.TranscribeFileAsync(wav, new WhisperTranscriptionOptions { Progress = this.ProgressOf(item) }, ct).ConfigureAwait(false);
            if (!result.HasSpeech)
                throw new InvalidOperationException(this.l.NoSpeech);
            item.Lines = result.Segments
                .Where(s => !String.IsNullOrWhiteSpace(s.Text))
                .Select(s => new EpisodeLine(s.Start.TotalSeconds, s.End.TotalSeconds, s.Text.Trim()))
                .ToList();
            item.Duration = result.AudioDuration.TotalSeconds;
            item.Language = result.Language;
            this.SaveIfKept(item);
        }
        finally
        {
            TryDelete(wav);
            if (downloaded != null)
                TryDelete(downloaded);
        }
    }

    /// <summary>Has the AI service write from the transcript; without one, it's done with the transcript alone, and says why.</summary>
    async Task WriteAsync(EpisodeItem item, CancellationToken ct)
    {
        var writer = this.Writer;
        if (writer == null)
        {
            this.Finish(item, this.chats.Any() ? this.l.NoService : this.l.NoAssistant);
            return;
        }

        this.Step(item, EpisodeState.Writing);
        try
        {
            using var timing = Usage.Time("episode.write");
            var client = await writer.GetChatClientAsync(ct).ConfigureAwait(false);
            var response = await client.GetResponseAsync([new ChatMessage(ChatRole.User, EpisodeText.Prompt(item))], new ChatOptions { MaxOutputTokens = 4096 }, ct).ConfigureAwait(false);
            if (EpisodeText.ReadAnswer(response.Text, item.Duration) is not { } writing)
            {
                this.Finish(item, this.l.UnreadableAnswer);
                return;
            }
            item.Titles = writing.Titles.ToList();
            item.Description = writing.Description;
            item.ShortDescription = writing.ShortDescription;
            item.Chapters = writing.Chapters.ToList();
            item.Tags = writing.Tags.ToList();
            item.WrittenBy = writer.ServiceName;
            this.Finish(item, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            this.logger.LogWarning(ex, "Writing for {Name} failed", item.Name);
            this.Finish(item, ex.Message);
        }
    }

    void Finish(EpisodeItem item, string? writeProblem)
    {
        item.State = EpisodeState.Done;
        item.WriteProblem = writeProblem;
        item.Finished = DateTimeOffset.Now;
        item.Progress = null;
        this.SaveIfKept(item);
        this.Raise();
    }

    void Step(EpisodeItem item, EpisodeState state)
    {
        item.State = state;
        item.Progress = null;
        item.Error = null;
        this.Raise();
    }

    IProgress<double> ProgressOf(EpisodeItem item) => new Progress(fraction =>
    {
        item.Progress = Math.Clamp(fraction, 0, 1);
        var now = DateTimeOffset.Now;
        if (now - this.lastProgress < ProgressEvery)
            return;
        this.lastProgress = now;
        this.dispatcher.Dispatch(() => this.ProgressChanged?.Invoke(this, EventArgs.Empty));
    });

    /// <summary>Reports straight away, on the thread that reports, rather than posting as <see cref="Progress{T}"/> does.</summary>
    sealed class Progress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }

    string PathOf(EpisodeItem item) => Path.Combine(this.folder, item.Id + ".json");

    /// <summary>Writes it, unless it was taken out meanwhile (a write then would bring it back at the next start).</summary>
    void SaveIfKept(EpisodeItem item)
    {
        if (this.Find(item.Id) != null)
            this.Save(item);
    }

    void Save(EpisodeItem item)
    {
        try
        {
            Directory.CreateDirectory(this.folder);
            var path = this.PathOf(item);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(item, EpisodeJson.Default.EpisodeItem));
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            this.logger.LogWarning(ex, "Couldn't save episode {Name}", item.Name);
        }
    }

    static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    void Raise() => this.dispatcher.Dispatch(() => this.Changed?.Invoke(this, EventArgs.Empty));
}

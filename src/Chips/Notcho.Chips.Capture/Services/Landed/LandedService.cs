using Microsoft.Extensions.Logging;
using Shiny;

namespace Notcho.Services;

/// <summary>
/// What the side's Landed shelf lists and does: every screenshot and recording in the capture folder (and Notcho's latest
/// captures wherever they are), with what landed in Downloads when that's asked for, read again each time the shelf opens
/// and when something lands, the ones kept, their thumbnails, and opening, copying, showing, keeping and moving one to the
/// Trash; the keys' selection, the words being found and the preview; and the shelf peeking out as something lands.
/// </summary>
/// <remarks>
/// Its state lives here, not in the view, as the shelf is made again each time it opens. The folder is read off the main
/// thread; everything else happens on it, and <see cref="Changed"/> is raised there.
/// </remarks>
[Singleton]
public sealed class LandedService
{
    /// <summary>Thumbnails kept in memory, the newest asked for.</summary>
    const int ThumbnailsKept = 120;

    readonly CaptureService capture;
    readonly CaptureShelf shelf;
    readonly CaptureChoices settings;
    readonly FileTrayService tray;
    readonly IDispatcher dispatcher;
    readonly TimeProvider time;
    readonly ILogger<LandedService> logger;
    readonly ProtectedPlaces places;
    readonly SidePeeks? peeks;
    readonly Dictionary<string, byte[]?> thumbnails = [];
    FileSystemWatcher? downloads;
    int downloadsToken;
    readonly List<string> thumbnailOrder = [];
    bool reading;

    public LandedService(CaptureService capture, CaptureShelf shelf, CaptureChoices settings, FileTrayService tray, IDispatcher dispatcher, ILogger<LandedService> logger, TimeProvider? time = null, ProtectedPlaces? places = null, SidePeeks? peeks = null)
    {
        this.capture = capture;
        this.shelf = shelf;
        this.settings = settings;
        this.tray = tray;
        this.dispatcher = dispatcher;
        this.logger = logger;
        this.time = time ?? TimeProvider.System;
        this.places = places ?? ProtectedPlaces.Here;
        this.peeks = peeks;
        shelf.Added += (_, _) => this.dispatcher.Dispatch(() => this.Landed(peek: true));
        settings.Changed += (_, key) =>
        {
            if (key is nameof(CaptureChoices.CaptureLandedDownloads))
                this.dispatcher.Dispatch(() =>
                {
                    this.WatchDownloads();
                    this.Refresh();
                });
        };
        this.dispatcher.Dispatch(this.WatchDownloads);
    }

    /// <summary>The person's Downloads folder, where a browser saves.</summary>
    public static string DownloadsFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    /// <summary>The words being found by typing on the shelf; empty for everything.</summary>
    public string Finding { get; private set; } = "";

    /// <summary>The file the keys have selected, by path.</summary>
    public string? Selected { get; private set; }

    /// <summary>The selected file is shown big over the list (Space).</summary>
    public bool Previewing { get; private set; }

    /// <summary>Something landed: read again, and peek out when that's asked for.</summary>
    void Landed(bool peek)
    {
        this.Refresh();
        if (peek && this.settings.CaptureLandedPeek)
            this.peeks?.Peek(Notcho.Views.LandedShelf.ShelfId);
    }

    /// <summary>
    /// Downloads is watched only while it's brought in: a file finished there (created, or renamed from a browser's
    /// unfinished name) is read in a moment after, as the browser may still be closing it.
    /// </summary>
    void WatchDownloads()
    {
        var want = this.settings.CaptureLandedDownloads && Directory.Exists(DownloadsFolder);
        if (want == (this.downloads != null))
            return;
        if (!want)
        {
            this.downloads?.Dispose();
            this.downloads = null;
            return;
        }
        try
        {
            var watcher = new FileSystemWatcher(DownloadsFolder) { IncludeSubdirectories = false, NotifyFilter = NotifyFilters.FileName };
            void Arrived(string path)
            {
                if (!LandedRules.IsLandedDownload(path, this.Now, this.Now))
                    return;
                this.dispatcher.Dispatch(() =>
                {
                    var token = ++this.downloadsToken;
                    this.dispatcher.DispatchDelayed(TimeSpan.FromSeconds(1.5), () =>
                    {
                        if (token == this.downloadsToken)
                            this.Landed(peek: true);
                    });
                });
            }
            watcher.Created += (_, e) => Arrived(e.FullPath);
            watcher.Renamed += (_, e) => Arrived(e.FullPath);
            watcher.EnableRaisingEvents = true;
            this.downloads = watcher;
        }
        catch (Exception ex)
        {
            this.logger.LogDebug(ex, "Couldn't watch Downloads");
        }
    }

    /// <summary>The head can capture, so there's something to land.</summary>
    public bool IsAvailable => this.capture.IsAvailable;

    /// <summary>The files, as last read (empty until the first read is done).</summary>
    public IReadOnlyList<LandedFile> Files { get; private set; } = [];

    /// <summary>The folder has been read at least once.</summary>
    public bool HasRead { get; private set; }

    /// <summary>The file a first press of its Trash button is waiting on a second for.</summary>
    public string? TrashAsked { get; private set; }

    /// <summary>A line to say on the shelf: why a file couldn't go to the Trash.</summary>
    public string? Problem { get; private set; }

    /// <summary>The files read changed, one was kept, or the Trash took one. On the main thread.</summary>
    public event EventHandler? Changed;

    public DateTimeOffset Now => this.time.GetUtcNow();

    /// <summary>The shelf's groups now: kept first, then by day.</summary>
    public IReadOnlyList<LandedGroup> Groups => LandedRules.Arrange(LandedRules.Find(this.Files, this.Finding), this.settings.CaptureLandedKept.ToHashSet(), this.Now, this.time.LocalTimeZone);

    /// <summary>The files shown now, in the shelf's order: what the keys move through.</summary>
    public IReadOnlyList<LandedFile> Shown => this.Groups.SelectMany(g => g.Files).ToList();

    /// <summary>
    /// A key pressed on the shelf (<see cref="LandedRules.Key"/>): the selection, the words being found and the preview
    /// change here, and what it asks for is done as the row's buttons do it. <see cref="LandedKeyAction.None"/> when it
    /// wasn't the shelf's.
    /// </summary>
    public LandedKeyAction Key(string name)
    {
        var shown = this.Shown;
        var result = LandedRules.Key(name, shown, this.Selected, this.Finding);
        if (result.Action == LandedKeyAction.None)
            return LandedKeyAction.None;
        var file = shown.FirstOrDefault(f => f.Path == result.Selected);
        switch (result.Action)
        {
            case LandedKeyAction.Select:
                var found = result.Finding != this.Finding;
                this.Finding = result.Finding;
                // Finding picks the first file found; moving keeps the preview on the file now selected.
                this.Selected = found ? this.Shown.FirstOrDefault()?.Path : result.Selected;
                if (found)
                    this.Previewing = false;
                this.Changed?.Invoke(this, EventArgs.Empty);
                break;
            case LandedKeyAction.Preview:
                this.Previewing = !this.Previewing;
                Usage.Action("landed.preview");
                this.Changed?.Invoke(this, EventArgs.Empty);
                break;
            // A key may be heard inside a head's keyboard hook: what it does happens on the main thread's next turn.
            case LandedKeyAction.Open when file != null:
                this.dispatcher.Dispatch(() => this.Open(file));
                break;
            case LandedKeyAction.Copy when file != null:
                this.dispatcher.Dispatch(() => this.Copy(file));
                break;
            case LandedKeyAction.Trash when file != null:
                this.dispatcher.Dispatch(() => _ = this.TrashAsync(file));
                break;
        }
        return result.Action;
    }

    public bool IsKept(LandedFile file) => this.settings.CaptureLandedKept.Contains(file.Path);

    /// <summary>The file manager's name, for "Show in Finder".</summary>
    public string FileManagerName => this.tray.Actions.FileManagerName;

    /// <summary>Whether a file can go to the Trash here (never deleted outright).</summary>
    public bool CanTrash => this.tray.Actions.CanTrash;

    /// <summary>Reads the capture folder again, off the main thread; <see cref="Changed"/> once what's there differs.</summary>
    public void Refresh()
    {
        if (this.reading)
            return;
        this.reading = true;
        var folder = this.shelf.Folder;
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var recent = this.shelf.Recent.Select(f => f.Path).ToList();
        var downloads = this.settings.CaptureLandedDownloads ? DownloadsFolder : null;
        var now = this.Now;
        _ = Task.Run(() => Read(folder, home, recent, downloads, now, this.logger)).ContinueWith(t => this.dispatcher.Dispatch(() =>
        {
            this.reading = false;
            var files = t.IsCompletedSuccessfully ? t.Result : [];
            var first = !this.HasRead;
            this.HasRead = true;
            var present = files.Select(f => f.Path).ToHashSet();
            var kept = LandedRules.Prune(this.settings.CaptureLandedKept, present);
            if (kept.Count != this.settings.CaptureLandedKept.Count)
                this.settings.CaptureLandedKept = kept;
            if (!first && files.SequenceEqual(this.Files))
                return;
            this.Files = files;
            this.Changed?.Invoke(this, EventArgs.Empty);
        }), TaskScheduler.Default);
    }

    /// <summary>
    /// The captures in the folder (its top level only) and Notcho's latest, with when each was saved; and, given a Downloads
    /// folder, the newest files that landed there (its top level only), a capture among them shown once, as a capture.
    /// </summary>
    static IReadOnlyList<LandedFile> Read(string folder, string home, IReadOnlyList<string> recent, string? downloads, DateTimeOffset now, ILogger logger)
    {
        var captures = ReadCaptures(folder, home, recent, logger);
        if (downloads == null)
            return captures;
        var known = captures.Select(f => f.Path).ToHashSet();
        IEnumerable<string> found = [];
        try
        {
            if (Directory.Exists(downloads))
                found = Directory.EnumerateFiles(downloads).Take(LandedRules.MostRead).ToList();
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Couldn't read Downloads");
        }
        var landed = found
            .Where(p => !known.Contains(p))
            .Select(p => (Path: p, Info: new FileInfo(p)))
            .Where(f => f.Info.Exists)
            .Select(f => new LandedFile(f.Path, CaptureFiles.KindOf(f.Path), new DateTimeOffset(f.Info.LastWriteTimeUtc, TimeSpan.Zero), Downloaded: true))
            .Where(f => LandedRules.IsLandedDownload(f.Path, f.At, now))
            .OrderByDescending(f => f.At)
            .Take(LandedRules.MostDownloads);
        return captures.Concat(landed).OrderByDescending(f => f.At).ToList();
    }

    static IReadOnlyList<LandedFile> ReadCaptures(string folder, string home, IReadOnlyList<string> recent, ILogger logger)
    {
        var shared = LandedRules.IsSharedFolder(folder, home);
        var recentSet = recent.ToHashSet();
        IEnumerable<string> found = [];
        try
        {
            if (Directory.Exists(folder))
                found = Directory.EnumerateFiles(folder).Take(LandedRules.MostRead).ToList();
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Couldn't read the capture folder");
        }
        return found
            .Concat(recent)
            .Distinct()
            .Where(p => LandedRules.IsCapture(p, shared, recentSet))
            .Select(p => (Path: p, Info: new FileInfo(p)))
            .Where(f => f.Info.Exists)
            .Select(f => new LandedFile(f.Path, CaptureFiles.KindOf(f.Path), new DateTimeOffset(f.Info.LastWriteTimeUtc, TimeSpan.Zero)))
            .OrderByDescending(f => f.At)
            .ToList();
    }

    /// <summary>A small picture of the file, made once and kept a while; null when there's none.</summary>
    public async Task<byte[]?> ThumbnailAsync(LandedFile file)
    {
        if (!file.HasPicture)
            return null;
        if (this.thumbnails.TryGetValue(file.Path, out var kept))
            return kept;
        var png = await this.capture.ThumbnailOfAsync(new CaptureFile(file.Path, file.Kind));
        this.thumbnails[file.Path] = png;
        this.thumbnailOrder.Remove(file.Path);
        this.thumbnailOrder.Add(file.Path);
        while (this.thumbnailOrder.Count > ThumbnailsKept)
        {
            this.thumbnails.Remove(this.thumbnailOrder[0]);
            this.thumbnailOrder.RemoveAt(0);
        }
        return png;
    }

    public void Open(LandedFile file)
    {
        Usage.Action("landed.open", ("kind", KindOf(file)));
        this.tray.Actions.Open(file.Path);
    }

    public void Copy(LandedFile file)
    {
        Usage.Action("landed.copy", ("kind", KindOf(file)));
        this.capture.Copy(new CaptureFile(file.Path, file.Kind));
    }

    /// <summary>The kind said in <c>Usage</c>: a capture's, or a download (never its name or what it is).</summary>
    static string KindOf(LandedFile file) => file.Downloaded ? "download" : file.Kind.ToString();

    public void Reveal(LandedFile file)
    {
        Usage.Action("landed.reveal");
        this.tray.Actions.Reveal([file.Path]);
    }

    /// <summary>Keeps a file at the top of the shelf, or lets it go back to its day.</summary>
    public void ToggleKept(LandedFile file)
    {
        var kept = this.settings.CaptureLandedKept;
        var on = !kept.Contains(file.Path);
        this.settings.CaptureLandedKept = on ? kept.Prepend(file.Path).ToList() : kept.Where(p => p != file.Path).ToList();
        Usage.Action("landed.keep", ("on", on ? "true" : "false"));
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// The Trash button: a first press asks (the row says so), a second moves the file to the Trash, never deleting it. A
    /// kept file, or one in a protected place, never goes.
    /// </summary>
    public async Task TrashAsync(LandedFile file)
    {
        if (!this.CanTrash || this.IsKept(file))
            return;
        if (this.TrashAsked != file.Path)
        {
            this.TrashAsked = file.Path;
            this.Problem = null;
            this.Changed?.Invoke(this, EventArgs.Empty);
            return;
        }
        this.TrashAsked = null;
        if (!this.places.Allows(file.Path, ProtectedUse.Picked))
        {
            this.Changed?.Invoke(this, EventArgs.Empty);
            return;
        }
        var result = await this.tray.Actions.MoveToTrashAsync([file.Path]);
        Usage.Action("landed.trash", ("moved", result.Moved.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        if (result.Moved > 0)
        {
            this.Files = this.Files.Where(f => f.Path != file.Path).ToList();
            this.shelf.Forget(file.Path);
        }
        else
        {
            this.Problem = file.Name;
        }
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The Trash's question is let go of (the shelf folded away, or another row pressed).</summary>
    public void ForgetAsk()
    {
        this.TrashAsked = null;
        this.Problem = null;
    }

    /// <summary>The side folded away: the keys' selection, the words being found and the preview start afresh next time.</summary>
    public void ForgetKeys()
    {
        this.Selected = null;
        this.Finding = "";
        this.Previewing = false;
    }
}

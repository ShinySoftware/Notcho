using Microsoft.Extensions.Logging;
using Shiny;

namespace Notcho.Services;

/// <summary>
/// What the side's Landed shelf lists and does: every screenshot and recording in the capture folder (and Notcho's latest
/// captures wherever they are), read again each time the shelf opens and when a capture lands, the ones kept, their
/// thumbnails, and opening, copying, showing, keeping and moving one to the Trash.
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
    readonly Dictionary<string, byte[]?> thumbnails = [];
    readonly List<string> thumbnailOrder = [];
    bool reading;

    public LandedService(CaptureService capture, CaptureShelf shelf, CaptureChoices settings, FileTrayService tray, IDispatcher dispatcher, ILogger<LandedService> logger, TimeProvider? time = null, ProtectedPlaces? places = null)
    {
        this.capture = capture;
        this.shelf = shelf;
        this.settings = settings;
        this.tray = tray;
        this.dispatcher = dispatcher;
        this.logger = logger;
        this.time = time ?? TimeProvider.System;
        this.places = places ?? ProtectedPlaces.Here;
        shelf.Added += (_, _) => this.Refresh();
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
    public IReadOnlyList<LandedGroup> Groups => LandedRules.Arrange(this.Files, this.settings.CaptureLandedKept.ToHashSet(), this.Now, this.time.LocalTimeZone);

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
        _ = Task.Run(() => Read(folder, home, recent, this.logger)).ContinueWith(t => this.dispatcher.Dispatch(() =>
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

    /// <summary>The captures in the folder (its top level only) and Notcho's latest, with when each was saved.</summary>
    static IReadOnlyList<LandedFile> Read(string folder, string home, IReadOnlyList<string> recent, ILogger logger)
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
        Usage.Action("landed.open", ("kind", file.Kind.ToString()));
        this.tray.Actions.Open(file.Path);
    }

    public void Copy(LandedFile file)
    {
        Usage.Action("landed.copy", ("kind", file.Kind.ToString()));
        this.capture.Copy(new CaptureFile(file.Path, file.Kind));
    }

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
}

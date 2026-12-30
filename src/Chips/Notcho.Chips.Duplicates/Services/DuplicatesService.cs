using Microsoft.Extensions.Logging;
using Notcho.Platform;
using Shiny;

namespace Notcho.Services;

/// <summary>What the last move to the Trash came to.</summary>
/// <param name="Moved">Files now in the Trash.</param>
/// <param name="Freed">What they freed, by the scan's reckoning.</param>
/// <param name="Changed">Files left as they'd changed since the scan (or their kept copy had).</param>
/// <param name="Left">Files left because they couldn't be moved, or are in a protected place.</param>
public sealed record DuplicateTrashOutcome(int Moved, long Freed, int Changed, int Left);

/// <summary>
/// The duplicate finder: scans the chosen folders only when asked (<see cref="ScanAsync"/>), keeps what it found and
/// what's selected in memory, and moves the selected files to the Trash only once a confirmation listing them is
/// accepted, each checked again just before. One scan or move at a time, off the main thread; <see cref="Changed"/> is
/// raised on the main one. The work is the service's, not the tab's, so it carries on with the panel closed.
/// </summary>
[Singleton]
public sealed class DuplicatesService
{
    /// <summary>The tab's id, and Settings' page.</summary>
    public const string TabId = "Duplicates";

    readonly DuplicatesSettings settings;
    readonly IFileActions? files;
    readonly IFileIdentities? identities;
    readonly IBusyWork? busyWork;
    readonly IDispatcher dispatcher;
    readonly TimeProvider time;
    readonly ILogger logger;
    readonly ProtectedPlaces places;
    readonly GuideMarks? guide;
    readonly SemaphoreSlim gate = new(1, 1);

    /// <summary>Stops the scan under way; null when none is.</summary>
    CancellationTokenSource? stop;

    /// <summary>Where the scan under way is, written from its threads and read by the tab's tick.</summary>
    DuplicateProgress progress = new(DuplicateStage.Looking, 0, 0);

    /// <summary>The time now, from the clock the service was given, for what the tab says about how long ago.</summary>
    public DateTimeOffset Now => this.time.GetUtcNow();

    public DuplicatesService(
        DuplicatesSettings settings,
        IEnumerable<IFileActions> files,
        IEnumerable<IFileIdentities> identities,
        IEnumerable<IBusyWork> busyWork,
        IDispatcher dispatcher,
        TimeProvider time,
        ILogger<DuplicatesService> logger,
        GuideMarks? guide = null,
        ProtectedPlaces? places = null)
    {
        this.settings = settings;
        this.files = files.FirstOrDefault();
        this.identities = identities.FirstOrDefault();
        this.busyWork = busyWork.FirstOrDefault();
        this.dispatcher = dispatcher;
        this.time = time;
        this.logger = logger;
        this.guide = guide;
        this.places = places ?? ProtectedPlaces.Here;
    }

    /// <summary>Raised on the main thread when a scan starts or ends, the confirmation shows or goes, or a move ends.</summary>
    public event EventHandler? Changed;

    /// <summary>The folders a first scan looks in: Downloads, Documents, Desktop and Pictures, those that are there.</summary>
    public static IReadOnlyList<string> DefaultFolders()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return new[]
            {
                Path.Combine(home, "Downloads"),
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)
            }
            .Where(f => f.Length > 0)
            .Distinct()
            .ToList();
    }

    /// <summary>The folders looked in: those chosen, or the usual ones until any are.</summary>
    public IReadOnlyList<string> Folders => this.settings.DuplicatesFolders ?? DefaultFolders();

    /// <summary>Adds a folder to look in (the usual ones become the chosen list the first time).</summary>
    public void AddFolder(string folder)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var folders = this.Folders.ToList();
        if (!folders.Contains(full))
            folders.Add(full);
        this.settings.DuplicatesFolders = folders;
    }

    public void RemoveFolder(string folder) => this.settings.DuplicatesFolders = this.Folders.Where(f => f != folder).ToList();

    /// <summary>Goes back to the usual folders.</summary>
    public void ResetFolders() => this.settings.DuplicatesFolders = null;

    /// <summary>The smallest file looked at, in bytes.</summary>
    public long MinimumBytes => (long)(Math.Max(0.01, this.settings.DuplicatesMinimumMegabytes) * 1024 * 1024);

    /// <summary>Which copy of each group "Select all duplicates" keeps.</summary>
    public DuplicateKeep Keep => this.settings.DuplicatesKeep;

    /// <summary>Whether this computer can tell a clone from a copy.</summary>
    public bool DetectsClones => this.identities?.DetectsClones == true;

    /// <summary>Whether the selected files can be moved to the Trash here: never deleted any other way.</summary>
    public bool CanTrash => this.files?.CanTrash == true;

    /// <summary>The last scan, with what's gone since taken out; null before the first has finished.</summary>
    public DuplicateScan? Last { get; private set; }

    /// <summary>The paths selected to go. Only ever changed on the main thread, through the rules.</summary>
    public IReadOnlySet<string> Selected => this.selected;

    HashSet<string> selected = [];

    public bool Scanning { get; private set; }

    /// <summary>Stop was pressed and the scan is winding down.</summary>
    public bool Stopping { get; private set; }

    /// <summary>The last scan was stopped before it finished (the one before it stays).</summary>
    public bool Stopped { get; private set; }

    /// <summary>The confirmation is showing: what goes and what's kept, waiting for Move to Trash or Cancel.</summary>
    public bool Confirming { get; private set; }

    /// <summary>Files are being moved to the Trash.</summary>
    public bool Trashing { get; private set; }

    /// <summary>What the last move to the Trash came to, or null before one (or since the next scan).</summary>
    public DuplicateTrashOutcome? LastTrash { get; private set; }

    /// <summary>Where the scan under way is.</summary>
    public DuplicateProgress Progress => this.progress;

    /// <summary>What the selection frees.</summary>
    public long SelectedFrees => this.Last is { } scan ? DuplicateRules.Freed(scan.Groups, this.selected) : 0;

    /// <summary>What every duplicate selected would free.</summary>
    public long CouldFree => this.Last is { } scan ? scan.Groups.Sum(g => DuplicateRules.Saving(g, this.Keep)) : 0;

    /// <summary>
    /// Selects or unselects a file. Refused (false) when it would leave its group with nothing kept. Doesn't raise
    /// <see cref="Changed"/>: the tab restyles the row in place.
    /// </summary>
    public bool Toggle(DuplicateGroup group, string path) => !this.Busy && DuplicateRules.Toggle(group, this.selected, path);

    /// <summary>Selects every duplicate, keeping one of each group by the rule in Settings.</summary>
    public void SelectAll()
    {
        if (this.Last is { } scan && !this.Busy)
            this.selected = DuplicateRules.SelectAll(scan.Groups, this.Keep);
    }

    public void DeselectAll()
    {
        if (!this.Busy)
            this.selected = [];
    }

    bool Busy => this.Scanning || this.Trashing || this.Confirming;

    /// <summary>Stops the scan under way; what was found before stays.</summary>
    public void Stop()
    {
        if (this.stop is not { IsCancellationRequested: false } stop)
            return;
        stop.Cancel();
        this.Stopping = true;
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Looks for duplicates in the chosen folders: only ever when asked, from the tab's Scan.</summary>
    public async Task ScanAsync()
    {
        if (this.Trashing || this.Confirming || !await this.gate.WaitAsync(0).ConfigureAwait(false))
            return;
        var stop = new CancellationTokenSource();
        this.stop = stop;
        var busy = this.busyWork?.Begin("Duplicates scan");
        var folders = this.Folders;
        var minimum = this.MinimumBytes;
        this.progress = new DuplicateProgress(DuplicateStage.Looking, 0, 0);
        this.Set(() => (this.Scanning, this.Stopping, this.Stopped) = (true, false, false));
        using var activity = Usage.Time("duplicates.scan");
        try
        {
            var finder = new DuplicateFinder(this.places, this.identities);
            var at = this.time.GetUtcNow();
            var scan = await Task.Run(() => finder.Find(folders, minimum, at, p => this.progress = p, stop.Token), stop.Token).ConfigureAwait(false);
            activity?.SetTag("folders", folders.Count);
            activity?.SetTag("files", scan.Looked);
            activity?.SetTag("groups", scan.Groups.Count);
            activity?.SetTag("clones", scan.DetectsClones);
            this.Set(() =>
            {
                this.Last = scan;
                this.selected = [];
                this.LastTrash = null;
            });
            this.guide?.Mark(DuplicatesGuide.Scanned);
        }
        catch (Exception) when (stop.IsCancellationRequested)
        {
            activity?.SetTag("stopped", true);
            this.Set(() => this.Stopped = true);
        }
        catch (Exception e)
        {
            activity?.SetStatus(System.Diagnostics.ActivityStatusCode.Error, e.GetType().Name);
            this.logger.LogWarning(e, "Duplicates: the scan failed");
        }
        finally
        {
            // Not disposed: Stop may be reading it on the main thread, and a source with no timer holds nothing to free.
            this.stop = null;
            busy?.Dispose();
            this.Set(() => (this.Scanning, this.Stopping) = (false, false));
            this.gate.Release();
        }
    }

    /// <summary>
    /// What would go and what would stay, group by group, with the selection made safe: what the confirmation lists. Only
    /// groups with something selected.
    /// </summary>
    public IReadOnlyList<(DuplicateGroup Group, IReadOnlyList<DuplicateFile> Go, IReadOnlyList<DuplicateFile> Stay)> ToTrash()
    {
        if (this.Last is not { } scan)
            return [];
        var safe = DuplicateRules.Enforce(scan.Groups, this.selected, this.Keep);
        return scan.Groups
            .Where(g => g.Files.Any(f => safe.Contains(f.Path)))
            .Select(g => (g, (IReadOnlyList<DuplicateFile>)g.Files.Where(f => safe.Contains(f.Path)).ToList(), (IReadOnlyList<DuplicateFile>)g.Files.Where(f => !safe.Contains(f.Path)).ToList()))
            .ToList();
    }

    /// <summary>Shows the confirmation; nothing when nothing's selected, work is under way, or there's no Trash here.</summary>
    public void AskToTrash()
    {
        if (this.Busy || !this.CanTrash || this.ToTrash().Count == 0)
            return;
        this.Confirming = true;
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Cancel()
    {
        if (!this.Confirming)
            return;
        this.Confirming = false;
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// The confirmation's Move to Trash: every selected file checked again (<see cref="DuplicateTrash.Plan"/>), then those
    /// that pass handed to the head's Trash, which never deletes. The scan is then shown without what went.
    /// </summary>
    public async Task ConfirmAsync()
    {
        if (!this.Confirming || this.Last is not { } scan || this.files is not { CanTrash: true } files)
            return;
        if (!await this.gate.WaitAsync(0).ConfigureAwait(false))
            return;
        var selected = this.selected.ToList();
        var keep = this.Keep;
        this.Set(() => (this.Confirming, this.Trashing) = (false, true));
        try
        {
            var plan = await Task.Run(() => DuplicateTrash.Plan(scan, selected, keep, this.places)).ConfigureAwait(false);
            var result = plan.Go.Count > 0 ? await files.MoveToTrashAsync(plan.Go).ConfigureAwait(false) : new TrashResult(0, []);
            var left = result.Left.ToHashSet();
            var gone = plan.Go.Where(p => !left.Contains(p)).ToHashSet();
            // What was freed counts only what went: a group whose copies stayed in part frees only theirs.
            var freed = scan.Groups.Sum(g => DuplicateRules.Freed(g, g.Files.Where(f => gone.Contains(f.Path)).Select(f => f.Path).ToHashSet()));
            Usage.Action("duplicates.trash", ("moved", gone.Count.ToString()), ("changed", plan.Changed.ToString()), ("left", (left.Count + plan.Refused).ToString()));
            this.Set(() =>
            {
                this.Last = this.Last is { } last ? DuplicateRules.Without(last, gone) : null;
                this.selected = this.selected.Where(p => !gone.Contains(p)).ToHashSet();
                this.LastTrash = new DuplicateTrashOutcome(gone.Count, freed, plan.Changed, left.Count + plan.Refused);
            });
        }
        catch (Exception e)
        {
            this.logger.LogWarning(e, "Duplicates: moving to the Trash failed");
        }
        finally
        {
            this.Set(() => this.Trashing = false);
            this.gate.Release();
        }
    }

    void Set(Action change) => this.dispatcher.Dispatch(() =>
    {
        change();
        this.Changed?.Invoke(this, EventArgs.Empty);
    });
}

/// <summary>The duplicate finder's Get started step.</summary>
public static class DuplicatesGuide
{
    /// <summary>A scan for duplicates has finished. Stored: never renamed.</summary>
    public const string Scanned = "duplicates.scanned";
}

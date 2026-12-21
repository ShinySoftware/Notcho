using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Notcho.Platform;
using Shiny;

namespace Notcho.Services;

/// <summary>What a scan found: every project's build output, and every other item as measured.</summary>
public sealed record TidyScan(IReadOnlyList<BuildOutput> Projects, IReadOnlyList<ItemUse> Items, DateTimeOffset At);

/// <summary>A row on the tab: one kind of project's output, or one item, with what a clean of it would delete.</summary>
/// <param name="Targets">The folders or entries a clean deletes.</param>
/// <param name="Blocked">Its size can't be known (the Mac's Trash), but it can still be cleaned.</param>
/// <param name="Projects">For a kind of project: how many would be cleaned.</param>
/// <param name="Kept">For a kind of project: how many built lately are left alone.</param>
/// <param name="Where">Where it is, for the row's second line: its first folder.</param>
public sealed record TidyRow(string Id, TidyGroup Group, IReadOnlyList<string> Targets, long Bytes, bool Blocked = false, int Projects = 0, int Kept = 0, string? Where = null)
{
    /// <summary>There's something to clean: bytes, or a Trash whose size can't be read.</summary>
    public bool HasAny => this.Bytes > 0 || (this.Blocked && this.Id == TidyService.TrashId);
}

/// <summary>
/// Tidy: measures what can be cleaned (projects' build output in the chosen folders, Xcode's leftovers, developer caches,
/// temp, the Trash) when asked to, never by itself, keeps which rows are ticked, and cleans the ticked ones only once a
/// confirmation listing them is accepted. The automatic cleans (<see cref="CleanByItselfAsync"/>) measure and clean just
/// their own rows. One scan or clean at a time, off the main thread; <see cref="Changed"/> is raised on the main one.
/// Work belongs to this service, not the tab, so it carries on to the end with the panel closed (held at full speed by
/// <see cref="IBusyWork"/>), unless <see cref="Stop"/> is pressed.
/// </summary>
[Singleton]
public sealed class TidyService
{
    /// <summary>The tab's id, and Settings' page.</summary>
    public const string TabId = "Tidy";

    public const string TrashId = "trash";
    public const string SimulatorsId = "xcode-unavailable-simulators";

    readonly TidySettings settings;
    readonly IFileActions? files;
    readonly IBusyWork? busyWork;
    readonly IDispatcher dispatcher;
    readonly TimeProvider time;
    readonly ILogger logger;
    readonly SemaphoreSlim gate = new(1, 1);

    /// <summary>Tells Get started when the person has done one of its steps.</summary>
    readonly GuideMarks? guide;

    /// <summary>Stops the scan or clean under way; null when none is.</summary>
    CancellationTokenSource? stop;

    /// <summary>Holds the system to full speed while work is under way.</summary>
    IDisposable? busy;

    public TidyService(TidySettings settings, IEnumerable<IFileActions> files, IEnumerable<IBusyWork> busyWork, IDispatcher dispatcher, TimeProvider time, ILogger<TidyService> logger, GuideMarks? guide = null)
    {
        this.guide = guide;
        this.settings = settings;
        this.files = files.FirstOrDefault();
        this.busyWork = busyWork.FirstOrDefault();
        this.dispatcher = dispatcher;
        this.time = time;
        this.logger = logger;
    }

    /// <summary>Raised on the main thread when a scan or clean starts, moves on or ends, or a row is ticked.</summary>
    public event EventHandler? Changed;

    /// <summary>The folders projects are looked for in: those chosen, or the usual places until any are.</summary>
    public IReadOnlyList<string> Folders => this.settings.TidyFolders
        ?? DevSpace.DefaultFolders(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            [Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)]);

    /// <summary>Projects built this recently are left alone.</summary>
    public TimeSpan KeepRecent
    {
        get => TimeSpan.FromDays(Math.Max(0, this.settings.TidyKeepDays));
        set => this.settings.TidyKeepDays = value.TotalDays;
    }

    /// <summary>The last scan, or null before the first has finished.</summary>
    public TidyScan? Last { get; private set; }

    /// <summary>A scan is under way.</summary>
    public bool Scanning { get; private set; }

    /// <summary>The confirmation is showing: what's ticked, waiting for Delete or Cancel.</summary>
    public bool Confirming { get; private set; }

    /// <summary>The row being cleaned now, or null.</summary>
    public string? Cleaning { get; private set; }

    /// <summary>Which of the rows being cleaned this is, from 1, and how many there are.</summary>
    public (int At, int Of) Step { get; private set; }

    /// <summary>Stop was pressed and the work under way is winding down (a file being deleted is finished first).</summary>
    public bool Stopping { get; private set; }

    /// <summary>What the last scan or clean was, when Stop ended it; null when it ran to the end.</summary>
    public TidyWork? Stopped { get; private set; }

    /// <summary>What the last clean freed, or null before one.</summary>
    public Freed? LastFreed { get; private set; }

    /// <summary>The last clean emptied the Trash through Finder, whose size it couldn't count.</summary>
    public bool LastEmptiedTrash { get; private set; }

    /// <summary>When the last clean ran by itself, or null when it was asked for on the tab (or none has run).</summary>
    public DateTimeOffset? LastByItself { get; private set; }

    /// <summary>The cleans that ran on this computer, newest first, with what each freed.</summary>
    public IReadOnlyList<TidyRun> History => this.settings.TidyHistory;

    /// <summary>The tab shows the history instead of what can be cleaned. Not kept: it opens on the rows.</summary>
    public bool ShowingHistory { get; private set; }

    /// <summary>Shows the history on the tab, or goes back to the rows.</summary>
    public void ShowHistory(bool show)
    {
        if (this.ShowingHistory == show)
            return;
        this.ShowingHistory = show;
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The rows ticked.</summary>
    public IReadOnlySet<string> Chosen => this.settings.TidyChosen.ToHashSet();

    /// <summary>Ticks a row, or unticks it.</summary>
    public void Toggle(string id)
    {
        var chosen = this.settings.TidyChosen.ToList();
        if (!chosen.Remove(id))
            chosen.Add(id);
        this.settings.TidyChosen = chosen;
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Adds a folder to look for projects in (the usual places become the chosen list the first time).</summary>
    public void AddFolder(string folder)
    {
        var full = Path.GetFullPath(folder);
        var folders = this.Folders.ToList();
        if (!folders.Any(f => DevSpace.Holds(f, full) && DevSpace.Holds(full, f)))
            folders.Add(full);
        this.settings.TidyFolders = folders;
    }

    public void RemoveFolder(string folder)
        => this.settings.TidyFolders = this.Folders.Where(f => f != folder).ToList();

    /// <summary>The folders never touched, as chosen in Settings.</summary>
    public IReadOnlyList<string> Ignored => this.settings.TidyIgnored;

    /// <summary>Adds a folder never to touch: nothing in it is searched or cleaned, nor anything holding it.</summary>
    public void Ignore(string folder)
    {
        var full = Path.GetFullPath(folder);
        if (!this.Ignored.Any(f => DevSpace.Holds(f, full) && DevSpace.Holds(full, f)))
            this.settings.TidyIgnored = [.. this.Ignored, full];
    }

    public void Unignore(string folder)
        => this.settings.TidyIgnored = this.Ignored.Where(f => f != folder).ToList();

    /// <summary>
    /// What's never offered: the folders ignored, and the running app's own (a debug build runs from a bin).
    /// </summary>
    IReadOnlyList<string> Spare => [.. this.Ignored, AppContext.BaseDirectory];

    /// <summary>
    /// The rows of a scan, as the tab lists them: a row per kind of project (.NET's always, the others when found), then
    /// each item that holds anything (or, for the Trash, that can't be measured).
    /// </summary>
    public IReadOnlyList<TidyRow> Rows(TidyScan scan)
    {
        var since = this.time.GetUtcNow().UtcDateTime - this.KeepRecent;
        var rows = new List<TidyRow>();
        foreach (var kind in DevSpace.Kinds(DevSpace.ThisOs))
        {
            var all = scan.Projects.Where(p => p.Kind == kind.Id).ToList();
            var cleanable = all.Where(p => p.Newest < since).ToList();
            if (all.Count > 0 || kind == DevSpace.AllKinds[0])
                rows.Add(new TidyRow(kind.Id, TidyGroup.Projects, cleanable.SelectMany(p => p.Paths).ToList(), cleanable.Sum(p => p.Bytes), Projects: cleanable.Count, Kept: all.Count - cleanable.Count));
        }
        var items = scan.Items
            .Select(u => new TidyRow(u.Item.Id, u.Item.Group, u.Targets, u.Bytes, u.Blocked, Where: u.Item.Paths.FirstOrDefault(Directory.Exists)))
            .Where(r => r.HasAny);
        rows.AddRange(items);
        return rows;
    }

    /// <summary>The ticked rows of the last scan that hold anything: what a clean would do now.</summary>
    public IReadOnlyList<TidyRow> ToClean()
    {
        var chosen = this.Chosen;
        return this.Last is { } scan ? this.Rows(scan).Where(r => chosen.Contains(r.Id) && r.HasAny).ToList() : [];
    }

    /// <summary>Every row id there can be on this computer, in the tab's order: what an automatic clean can be given.</summary>
    public static IReadOnlyList<string> AllRowIds()
        => [.. DevSpace.Kinds(DevSpace.ThisOs).Select(k => k.Id), .. DevSpace.Items().Select(i => i.Id)];

    /// <summary>
    /// Stops the scan or clean under way. A stopped scan is thrown away (the last one stays); a stopped clean keeps what it
    /// deleted, says what that freed, and the rows it finished show as emptied. Nothing when nothing is under way.
    /// </summary>
    public void Stop()
    {
        if (this.stop is not { IsCancellationRequested: false } stop)
            return;
        stop.Cancel();
        this.Stopping = true;
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Work starts (inside the gate): a way to stop it, and the system held at full speed.</summary>
    CancellationToken Begin(string reason)
    {
        var stop = new CancellationTokenSource();
        this.stop = stop;
        this.busy = this.busyWork?.Begin(reason);
        this.Set(() => (this.Stopped, this.Stopping) = (null, false));
        return stop.Token;
    }

    /// <summary>Work ends (still inside the gate), stopped or not.</summary>
    void End(TidyWork work)
    {
        var stopped = this.stop?.IsCancellationRequested == true;
        // Not disposed: Stop may be reading it on the main thread, and a source with no timer holds nothing to free.
        this.stop = null;
        this.busy?.Dispose();
        this.busy = null;
        this.Set(() => (this.Stopped, this.Stopping) = (stopped ? work : null, false));
    }

    /// <summary>Measures everything again: only ever when asked, from the tab's Scan.</summary>
    public async Task ScanAsync()
    {
        if (!await this.gate.WaitAsync(0).ConfigureAwait(false))
            return;
        var ct = this.Begin("Tidy scan");
        try
        {
            this.Set(() => this.Scanning = true);
            var folders = this.Folders;
            var spare = this.Spare;
            var simulators = OperatingSystem.IsMacOS() ? await UnavailableSimulatorsAsync().ConfigureAwait(false) : [];
            var scan = await Task.Run(() => Scan(folders, spare, simulators, this.time.GetUtcNow(), null, ct), ct).ConfigureAwait(false);
            this.Set(() => this.Last = scan);
            this.guide?.Mark(TidyGuide.Scanned);
        }
        catch (Exception) when (ct.IsCancellationRequested)
        {
            this.logger.LogInformation("Tidy: the scan was stopped");
        }
        catch (Exception e)
        {
            this.logger.LogWarning(e, "Tidy: the scan failed");
        }
        finally
        {
            this.End(TidyWork.Scan);
            this.Set(() => this.Scanning = false);
            this.gate.Release();
        }
    }

    /// <summary>
    /// Measures every row, or only those in <paramref name="only"/> (an automatic clean's); throws when
    /// <paramref name="ct"/> stops it.
    /// </summary>
    static TidyScan Scan(IReadOnlyList<string> folders, IReadOnlyList<string> spare, IReadOnlyList<string> simulators, DateTimeOffset at, IReadOnlySet<string>? only, CancellationToken ct)
    {
        var kinds = DevSpace.Kinds(DevSpace.ThisOs).Where(k => only == null || only.Contains(k.Id)).ToList();
        var projects = kinds.Count == 0
            ? Task.FromResult<IReadOnlyList<BuildOutput>>([])
            : Task.Run(() => DevSpace.FindBuildOutput(folders, kinds, spare, ct), ct);
        var items = DevSpace.Items()
            .Where(i => only == null || only.Contains(i.Id))
            .Select(i => i.Id == SimulatorsId ? i with { Paths = simulators } : i)
            .AsParallel()
            .AsOrdered()
            .WithCancellation(ct)
            .Select(i => DevSpace.Measure(i, at.UtcDateTime, ct, spare))
            .ToList();
        return new TidyScan(projects.Result.OrderByDescending(p => p.Bytes).ToList(), items, at);
    }

    /// <summary>The folders of the simulators Xcode lists as unavailable (their runtime is gone), from <c>simctl</c>.</summary>
    static async Task<IReadOnlyList<string>> UnavailableSimulatorsAsync()
    {
        var (code, output) = await RunAsync("/usr/bin/xcrun", "simctl", "list", "devices", "unavailable", "-j").ConfigureAwait(false);
        if (code != 0 || output.Length == 0)
            return [];
        try
        {
            using var json = JsonDocument.Parse(output);
            return json.RootElement.GetProperty("devices").EnumerateObject()
                .SelectMany(runtime => runtime.Value.EnumerateArray())
                .Select(device => device.TryGetProperty("dataPath", out var data) ? data.GetString() : null)
                .OfType<string>()
                .Select(data => Path.GetDirectoryName(data))
                .OfType<string>()
                .ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>Shows the confirmation of what's ticked; nothing when there's nothing to clean, or work is under way.</summary>
    public void AskToClean()
    {
        if (this.Scanning || this.Cleaning != null || this.ToClean().Count == 0)
            return;
        this.Confirming = true;
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Cancel()
    {
        this.Confirming = false;
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// The confirmation's Delete: cleans each ticked row in turn. Nothing is measured again afterwards (that's Scan's
    /// to do): the rows cleaned are shown as emptied (<see cref="Forget"/>).
    /// </summary>
    public void Confirm()
    {
        if (!this.Confirming)
            return;
        this.Confirming = false;
        _ = this.CleanAsync(this.ToClean());
    }

    async Task CleanAsync(IReadOnlyList<TidyRow> rows)
    {
        if (this.Last is not { } scan || rows.Count == 0 || !await this.gate.WaitAsync(0).ConfigureAwait(false))
            return;
        var ct = this.Begin("Tidy clean");
        try
        {
            var started = this.time.GetUtcNow();
            var (freed, emptiedTrash, done, parts) = await this.CleanRowsAsync(rows, scan, ct).ConfigureAwait(false);
            this.Set(() =>
            {
                this.LastFreed = freed;
                this.LastEmptiedTrash = emptiedTrash;
                this.LastByItself = null;
                this.Keep(new TidyRun(started, false, ct.IsCancellationRequested, freed.Failed, parts));
                this.Last = this.Last is { } last ? Forget(last, done) : null;
            });
        }
        finally
        {
            this.End(TidyWork.Clean);
            this.Set(() => this.Cleaning = null);
            this.gate.Release();
        }
    }

    /// <summary>
    /// An automatic clean: measures only <paramref name="rowIds"/>, then cleans whichever of them hold anything, without
    /// asking. A Trash that can't be measured is left, as emptying it goes through Finder and may ask for permission
    /// while nobody is there. Null when a scan or clean is already under way, to be tried again later.
    /// </summary>
    public async Task<Freed?> CleanByItselfAsync(IReadOnlyCollection<string> rowIds)
    {
        if (rowIds.Count == 0 || !await this.gate.WaitAsync(0).ConfigureAwait(false))
            return null;
        var ct = this.Begin("Tidy automatic clean");
        try
        {
            var only = rowIds.ToHashSet();
            var folders = this.Folders;
            var spare = this.Spare;
            var simulators = OperatingSystem.IsMacOS() && only.Contains(SimulatorsId) ? await UnavailableSimulatorsAsync().ConfigureAwait(false) : [];
            var now = this.time.GetUtcNow();
            var scan = await Task.Run(() => Scan(folders, spare, simulators, now, only, ct), ct).ConfigureAwait(false);
            var rows = this.Rows(scan).Where(r => only.Contains(r.Id) && r.Bytes > 0 && !r.Blocked).ToList();
            var (freed, _, done, parts) = await this.CleanRowsAsync(rows, scan, ct).ConfigureAwait(false);
            this.Set(() =>
            {
                this.LastFreed = freed;
                this.LastEmptiedTrash = false;
                this.LastByItself = now;
                this.Keep(new TidyRun(now, true, ct.IsCancellationRequested, freed.Failed, parts));
                this.Last = this.Last is { } last ? Forget(last, done) : null;
            });
            return freed;
        }
        catch (Exception) when (ct.IsCancellationRequested)
        {
            // Stopped while measuring: nothing was deleted, so it's tried again when next due.
            this.logger.LogInformation("Tidy: an automatic clean was stopped");
            return null;
        }
        catch (Exception e)
        {
            this.logger.LogWarning(e, "Tidy: an automatic clean failed");
            return null;
        }
        finally
        {
            this.End(TidyWork.Clean);
            this.Set(() => this.Cleaning = null);
            this.gate.Release();
        }
    }

    /// <summary>Puts a clean that ended, stopped or not, in the history.</summary>
    void Keep(TidyRun run) => this.settings.TidyHistory = TidyRun.Add(this.settings.TidyHistory, run);

    /// <summary>
    /// Cleans each row in turn, saying which it's on, until the end or <paramref name="ct"/> stops it: what was freed,
    /// whether Finder emptied the Trash, the rows cleaned to the end (a row stopped part way isn't one), and what each row
    /// freed, one stopped part way too, for the history.
    /// </summary>
    async Task<(Freed Freed, bool EmptiedTrash, IReadOnlyList<TidyRow> Done, IReadOnlyList<TidyRunRow> Parts)> CleanRowsAsync(IReadOnlyList<TidyRow> rows, TidyScan scan, CancellationToken ct)
    {
        var freed = default(Freed);
        var emptiedTrash = false;
        var done = new List<TidyRow>();
        var parts = new List<TidyRunRow>();
        try
        {
            for (var i = 0; i < rows.Count && !ct.IsCancellationRequested; i++)
            {
                var row = rows[i];
                var step = (i + 1, rows.Count);
                this.Set(() => (this.Cleaning, this.Step) = (row.Id, step));
                if (row.Blocked && row.Id == TrashId)
                {
                    var emptied = this.files != null && await this.files.EmptyTrashAsync().ConfigureAwait(false);
                    emptiedTrash |= emptied;
                    if (emptied)
                        parts.Add(new TidyRunRow(row.Id, 0));
                }
                else
                {
                    var one = await Task.Run(() => this.CleanRowAsync(row, scan, ct)).ConfigureAwait(false);
                    freed += one;
                    if (one.Bytes > 0 || one.Files > 0)
                        parts.Add(new TidyRunRow(row.Id, one.Bytes, one.Files));
                }
                if (!ct.IsCancellationRequested)
                    done.Add(row);
            }
            this.logger.LogInformation("Tidy: cleaned {Rows}{Stopped}, {Bytes} bytes freed, {Files} files deleted, {Failed} files left", String.Join(", ", done.Select(r => r.Id)), ct.IsCancellationRequested ? " (stopped)" : "", freed.Bytes, freed.Files, freed.Failed);
        }
        catch (Exception e)
        {
            this.logger.LogWarning(e, "Tidy: a clean failed");
        }
        return (freed, emptiedTrash, done, parts);
    }

    /// <summary>
    /// A scan with <paramref name="cleaned"/> taken out, for the tab to show after a clean without measuring again: each
    /// project whose output was all cleaned is gone, and each item cleaned holds nothing. A file that was in use and stayed
    /// shows again at the next Scan.
    /// </summary>
    public static TidyScan Forget(TidyScan scan, IReadOnlyList<TidyRow> cleaned)
    {
        var gone = cleaned.Where(r => r.Group == TidyGroup.Projects).SelectMany(r => r.Targets).ToHashSet(StringComparer.Ordinal);
        var emptied = cleaned.Where(r => r.Group != TidyGroup.Projects).Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        var projects = scan.Projects.Where(p => !p.Paths.All(gone.Contains)).ToList();
        var items = scan.Items.Select(u => emptied.Contains(u.Item.Id) ? u with { Targets = [], Bytes = 0, Blocked = false } : u).ToList();
        return scan with { Projects = projects, Items = items };
    }

    /// <summary>
    /// One row. Projects whose output changed since the scan (built since) are passed over; what ages out is measured again
    /// first, so nothing touched since the scan goes; Xcode's unavailable simulators are deleted by <c>simctl</c>.
    /// </summary>
    async Task<Freed> CleanRowAsync(TidyRow row, TidyScan scan, CancellationToken ct)
    {
        if (row.Id == SimulatorsId)
        {
            var (code, _) = await RunAsync("/usr/bin/xcrun", "simctl", "delete", "unavailable").ConfigureAwait(false);
            return code == 0 ? new Freed(row.Bytes, 0) : new Freed(0, 1);
        }

        // A folder ignored since the scan is spared as well, and a folder no longer looked in is left: a scan is only
        // done when asked, so it may be from before either changed.
        var spare = this.Spare;
        if (row.Group == TidyGroup.Projects)
        {
            var folders = this.Folders;
            var unchanged = row.Targets
                .Where(p => folders.Any(f => DevSpace.Holds(f, p)))
                .Where(p => !DevSpace.Touches(p, spare))
                .Where(p => Directory.GetLastWriteTimeUtc(p) < scan.At.UtcDateTime);
            return unchanged
                .TakeWhile(_ => !ct.IsCancellationRequested)
                .Aggregate(default(Freed), (sum, path) => sum + DevSpace.Delete(path, ct));
        }

        var item = scan.Items.First(u => u.Item.Id == row.Id).Item;
        var targets = item.How == TidyHow.Contents
            ? MeasureAgain(item, spare, ct)
            : row.Targets.Where(p => !DevSpace.Touches(p, spare)).ToList();
        var keepEmpty = item.OlderThan > TimeSpan.Zero;
        return targets
            .TakeWhile(_ => !ct.IsCancellationRequested)
            .Aggregate(default(Freed), (sum, path) => sum + DevSpace.Delete(path, ct, keepEmpty));
    }

    /// <summary>What ages out of an item now, or nothing once stopped.</summary>
    IReadOnlyList<string> MeasureAgain(TidyItem item, IReadOnlyCollection<string> spare, CancellationToken ct)
    {
        try
        {
            return DevSpace.Measure(item, this.time.GetUtcNow().UtcDateTime, ct, spare).Targets;
        }
        catch (OperationCanceledException)
        {
            return [];
        }
    }

    static async Task<(int Code, string Output)> RunAsync(string file, params string[] args)
    {
        try
        {
            var info = new ProcessStartInfo(file) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var arg in args)
                info.ArgumentList.Add(arg);
            using var process = Process.Start(info);
            if (process == null)
                return (-1, "");
            var output = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync().ConfigureAwait(false);
            return (process.ExitCode, await output.ConfigureAwait(false));
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // No Xcode command line tools.
            return (-1, "");
        }
    }

    /// <summary>Changes state on the main thread, where the tab reads it, and says so.</summary>
    void Set(Action change) => this.dispatcher.Dispatch(() =>
    {
        change();
        this.Changed?.Invoke(this, EventArgs.Empty);
    });
}

/// <summary>The two kinds of work Tidy does, for saying which one Stop ended.</summary>
public enum TidyWork
{
    Scan,
    Clean
}

/// <summary>Tidy's Get started steps, by id (stored once done: never renamed).</summary>
public static class TidyGuide
{
    /// <summary>A scan finished.</summary>
    public const string Scanned = "tidy.scan";

    /// <summary>An automatic clean is set up (checked).</summary>
    public const string Automatic = "tidy.auto";
}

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
/// <param name="How">How it's cleaned: <see cref="TidyHow.Trash"/> for the person's own files, picked one by one.</param>
/// <param name="Files">For <see cref="TidyHow.Trash"/>: what was found, or (in what's to clean) what was picked.</param>
public sealed record TidyRow(string Id, TidyGroup Group, IReadOnlyList<string> Targets, long Bytes, bool Blocked = false, int Projects = 0, int Kept = 0, string? Where = null, TidyHow How = TidyHow.Whole, IReadOnlyList<FoundFile>? Files = null)
{
    /// <summary>
    /// There's something to show: bytes; a Trash whose size can't be read; a tool's row whose size it wouldn't say (Docker
    /// asleep, Time Machine's snapshots, never measured); or phones' backups that need Full Disk Access to be seen.
    /// </summary>
    public bool HasAny => this.Bytes > 0 || (this.Blocked && (this.Id is TidyService.TrashId or DevSpace.PhoneBackupsId || this.How == TidyHow.Tool));

    /// <summary>The person's own files, only ever put in the Trash, picked item by item.</summary>
    public bool IsYours => this.How == TidyHow.Trash;
}

/// <summary>What a scan is given: the settings and the answers of the tools, read before it goes off the main thread.</summary>
/// <param name="Only">An automatic clean's rows, or null for all of them.</param>
/// <param name="CanTrash">The head can put files in the Trash: the person's own files are looked for only then.</param>
/// <param name="Docker">The <c>docker</c> command, or null where there's none.</param>
/// <param name="DockerBytes">What Docker said its build cache could free, or null when it didn't say in time.</param>
/// <param name="Snapshots">Time Machine's local snapshots, by name.</param>
public sealed record TidyScanPlan(
    IReadOnlyList<string> Folders,
    IReadOnlyList<string> Spare,
    IReadOnlyList<string> Simulators,
    TidyGuard Guard,
    DateTimeOffset At,
    IReadOnlySet<string>? Only = null,
    bool CanTrash = false,
    long LargeMinBytes = 100_000_000,
    TimeSpan LargeUnused = default,
    string? Docker = null,
    long? DockerBytes = null,
    IReadOnlyList<string>? Snapshots = null);

/// <summary>
/// Tidy: measures what can be cleaned (projects' build output in the chosen folders, Xcode's leftovers, developer caches,
/// temp, the Trash) when asked to, never by itself, keeps which rows are ticked, and cleans the ticked ones only once a
/// confirmation listing them is accepted. The person's own files (large ones, installers, phones' backups) are listed
/// item by item where the head has a Trash, picked one by one (in memory only, never ticked to start with), and only ever
/// put in the Trash. Nothing <see cref="ProtectedPlaces"/> refuses is offered or taken. The automatic cleans (<see cref="CleanByItselfAsync"/>) measure and clean just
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
    readonly ProtectedPlaces places;
    readonly SemaphoreSlim gate = new(1, 1);

    /// <summary>The person's files picked to go to the Trash, by path: never stored, so never synced, and gone at a restart.</summary>
    readonly HashSet<string> picked = new(StringComparer.Ordinal);

    /// <summary>Tells Get started when the person has done one of its steps.</summary>
    readonly GuideMarks? guide;

    /// <summary>Stops the scan or clean under way; null when none is.</summary>
    CancellationTokenSource? stop;

    /// <summary>Holds the system to full speed while work is under way.</summary>
    IDisposable? busy;

    /// <param name="places">The places nothing may delete; this computer's (<see cref="ProtectedPlaces.Here"/>) unless given.</param>
    /// <summary>The time now, from the clock the service was given, for what the tab says about how long ago.</summary>
    public DateTimeOffset Now => this.time.GetUtcNow();

    public TidyService(TidySettings settings, IEnumerable<IFileActions> files, IEnumerable<IBusyWork> busyWork, IDispatcher dispatcher, TimeProvider time, ILogger<TidyService> logger, GuideMarks? guide = null, ProtectedPlaces? places = null)
    {
        this.guide = guide;
        this.places = places ?? ProtectedPlaces.Here;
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

    /// <summary>Whether the head can put files in the Trash: the rows of the person's own files are offered only then.</summary>
    public bool CanTrash => this.files?.CanTrash == true;

    /// <summary>The system file manager's name, for the person's files' Reveal.</summary>
    public string FileManagerName => this.files?.FileManagerName ?? "";

    /// <summary>The person's files picked to go to the Trash, by path.</summary>
    public IReadOnlySet<string> Picked => this.picked;

    /// <summary>Picks one of the person's files to go to the Trash, or unpicks it.</summary>
    public void TogglePick(string path)
    {
        if (!this.picked.Remove(path))
            this.picked.Add(path);
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Shows one of the person's files in the file manager.</summary>
    public void Reveal(string path) => this.files?.Reveal([path]);

    /// <summary>Large files at least this big are listed.</summary>
    public long LargeMinBytes => (long)this.settings.TidyLargeMinMb * 1000 * 1000;

    /// <summary>Large files not opened for this long are listed.</summary>
    public TimeSpan LargeUnused => TimeSpan.FromDays(this.settings.TidyLargeUnusedMonths * 30.44);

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
            .Where(u => u.Item.How != TidyHow.Trash || this.CanTrash)
            .Select(u => new TidyRow(u.Item.Id, u.Item.Group, u.Targets, u.Bytes, u.Blocked, Where: u.Where, How: u.Item.How, Files: u.Files))
            .Where(r => r.HasAny);
        rows.AddRange(items);
        return rows;
    }

    /// <summary>
    /// What a clean would do now: the ticked rows of the last scan that hold anything, and each row of the person's files
    /// with only what's picked in it (its targets, bytes and files those alone).
    /// </summary>
    public IReadOnlyList<TidyRow> ToClean() => this.Last is { } scan ? ToClean(this.Rows(scan), this.Chosen, this.picked) : [];

    /// <summary>The rows a clean takes: ticked ones, and the person's files picked from theirs. Never a row of theirs ticked whole.</summary>
    public static IReadOnlyList<TidyRow> ToClean(IReadOnlyList<TidyRow> rows, IReadOnlySet<string> chosen, IReadOnlySet<string> picked) => rows
        .Select(r => r.IsYours ? Only(r, picked) : chosen.Contains(r.Id) && r.HasAny ? r : null)
        .OfType<TidyRow>()
        .ToList();

    /// <summary>A row of the person's files with just what's picked in it; null with nothing picked.</summary>
    static TidyRow? Only(TidyRow row, IReadOnlySet<string> picked)
    {
        var files = (row.Files ?? []).Where(f => picked.Contains(f.Path)).ToList();
        return files.Count == 0 ? null : row with { Files = files, Targets = files.Select(f => f.Path).ToList(), Bytes = files.Sum(f => f.Bytes) };
    }

    /// <summary>
    /// Every row id an automatic clean can be given on this computer, in the tab's order: never the person's own files,
    /// which are only ever picked by hand, nor Docker's where there's no <c>docker</c>.
    /// </summary>
    public static IReadOnlyList<string> AllRowIds()
    {
        var docker = DockerCli.Find(DevSpace.ThisOs, Home, Environment.GetEnvironmentVariable) != null;
        var items = DevSpace.Items()
            .Where(i => i.How != TidyHow.Trash)
            .Where(i => docker || i.Id != DevSpace.DockerId)
            .Select(i => i.Id);
        return [.. DevSpace.Kinds(DevSpace.ThisOs).Select(k => k.Id), .. items];
    }

    static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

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
            var plan = await this.PlanAsync(null).ConfigureAwait(false);
            var scan = await Task.Run(() => Scan(plan, ct), ct).ConfigureAwait(false);
            this.Set(() =>
            {
                this.Last = scan;
                // What was picked and is no longer offered can't be cleaned by accident later.
                var offered = scan.Items.SelectMany(u => u.Files ?? []).Select(f => f.Path).ToHashSet(StringComparer.Ordinal);
                this.picked.RemoveWhere(p => !offered.Contains(p));
            });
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
    /// What a scan needs that has to be read here or asked of a tool first: the settings, the protected places, Xcode's
    /// unavailable simulators, Docker's build cache and Time Machine's snapshots, each only when its row is wanted.
    /// </summary>
    async Task<TidyScanPlan> PlanAsync(IReadOnlySet<string>? only)
    {
        bool Wants(string id) => only == null || only.Contains(id);
        var folders = this.Folders;
        var mac = OperatingSystem.IsMacOS();
        var simulators = mac && Wants(SimulatorsId) ? await UnavailableSimulatorsAsync().ConfigureAwait(false) : [];
        var docker = Wants(DevSpace.DockerId) ? DockerCli.Find(DevSpace.ThisOs, Home, Environment.GetEnvironmentVariable) : null;
        long? dockerBytes = null;
        if (docker != null)
        {
            var (code, output) = await RunAsync(docker, ["system", "df", "--format", "{{.Type}}|{{.Reclaimable}}"], TimeSpan.FromSeconds(10)).ConfigureAwait(false);
            dockerBytes = code == 0 ? DockerCli.BuildCacheBytes(output) : null;
        }
        IReadOnlyList<string> snapshots = [];
        if (mac && Wants(DevSpace.TimeMachineId))
        {
            var (code, output) = await RunAsync("/usr/bin/tmutil", ["listlocalsnapshots", "/"], TimeSpan.FromSeconds(10)).ConfigureAwait(false);
            snapshots = code == 0 ? TimeMachineSnapshots.Read(output) : [];
        }
        return new TidyScanPlan(folders, this.Spare, simulators, new TidyGuard(this.places, folders), this.time.GetUtcNow(), only,
            this.CanTrash, this.LargeMinBytes, this.LargeUnused, docker, dockerBytes, snapshots);
    }

    /// <summary>
    /// Measures every row, or only those in the plan's <see cref="TidyScanPlan.Only"/> (an automatic clean's); throws when
    /// <paramref name="ct"/> stops it. Nothing the protected places refuse is offered: build output and caches as found by
    /// a rule (<see cref="ProtectedUse.Found"/>, the project folders chosen for it), the person's files as theirs to pick.
    /// </summary>
    public static TidyScan Scan(TidyScanPlan plan, CancellationToken ct) => Scan(plan, DevSpace.Items(), DevSpace.Kinds(DevSpace.ThisOs), Home, ct);

    /// <summary>A scan of the rows given, for tests that pretend to be another system.</summary>
    public static TidyScan Scan(TidyScanPlan plan, IReadOnlyList<TidyItem> all, IReadOnlyList<ProjectKind> allKinds, string home, CancellationToken ct)
    {
        bool Wants(string id) => plan.Only == null || plan.Only.Contains(id);
        var guard = plan.Guard;
        bool Found(string path) => guard.Offers(path, ProtectedUse.Found);
        var at = plan.At.UtcDateTime;

        var kinds = allKinds.Where(k => Wants(k.Id)).ToList();
        var projects = kinds.Count == 0
            ? Task.FromResult<IReadOnlyList<BuildOutput>>([])
            : Task.Run(() => DevSpace.FindBuildOutput(plan.Folders, kinds, plan.Spare, ct, Found), ct);

        var wanted = all.Where(i => Wants(i.Id)).Where(i => i.How != TidyHow.Trash || plan.CanTrash).ToList();
        var ids = wanted.Select(i => i.Id).ToHashSet();
        var large = ids.Contains(DevSpace.LargeFilesId);
        var litter = ids.Contains(DevSpace.DsStoreId);
        var appData = OperatingSystem.IsWindows() ? Path.Combine(home, "AppData") : OperatingSystem.IsMacOS() ? Path.Combine(home, "Library") : null;
        var walk = large || litter
            ? Task.Run(() => YourFiles.WalkHome(home, plan.Folders, appData, plan.LargeMinBytes, at - plan.LargeUnused, large, litter, guard.Places, plan.Spare, ct), ct)
            : Task.FromResult(new YourFiles.HomeFinds([], []));

        var measured = wanted
            .Where(i => !FoundBySelf.Contains(i.Id) && i.How != TidyHow.Trash)
            .Select(i => i.Id == SimulatorsId ? i with { Paths = plan.Simulators } : i)
            .AsParallel()
            .AsOrdered()
            .WithCancellation(ct)
            .Select(i => DevSpace.Measure(i, at, ct, plan.Spare, Found))
            .ToDictionary(u => u.Item.Id);

        var os = DevSpace.ThisOs;
        ItemUse? FoundItself(TidyItem item) => item.Id switch
        {
            DevSpace.DockerId => new ItemUse(item, [], plan.DockerBytes ?? 0, plan.Docker != null && plan.DockerBytes == null),
            DevSpace.TimeMachineId => new ItemUse(item, plan.Snapshots ?? [], 0, plan.Snapshots is { Count: > 0 }),
            DevSpace.DsStoreId => Litter(item, walk.Result.Litter),
            DevSpace.LargeFilesId => YourFiles.Of(item, walk.Result.Large, where: home),
            DevSpace.InstallersId => YourFiles.Of(item, YourFiles.FilesIn(item.Paths, n => YourFiles.IsInstaller(n, os), YourFiles.InstallerMinBytes, guard.Places, plan.Spare, ct)),
            DevSpace.PhoneFirmwareId => YourFiles.Of(item, YourFiles.FilesIn(item.Paths, YourFiles.IsFirmware, 1, guard.Places, plan.Spare, ct)),
            DevSpace.PhoneBackupsId => Backups(item, YourFiles.PhoneBackups(item.Paths, guard.Places, plan.Spare, ct)),
            _ => null
        };
        var items = wanted
            .Select(i => measured.TryGetValue(i.Id, out var use) ? use : FoundItself(i))
            .OfType<ItemUse>()
            .ToList();
        return new TidyScan(projects.Result.OrderByDescending(p => p.Bytes).ToList(), YourFiles.WithoutRepeats(items), plan.At);
    }

    /// <summary>The rows whose targets a scan finds itself, or asks a tool for, rather than measuring folders.</summary>
    static readonly HashSet<string> FoundBySelf = [DevSpace.DockerId, DevSpace.TimeMachineId, DevSpace.DsStoreId];

    /// <summary>The folders' view settings, as a row deleted for good: each file a target.</summary>
    static ItemUse Litter(TidyItem item, IReadOnlyList<FoundFile> files)
        => new(item, files.Select(f => f.Path).ToList(), files.Sum(f => f.Bytes), false);

    static ItemUse Backups(TidyItem item, (IReadOnlyList<FoundFile> Backups, bool Blocked) found)
        => YourFiles.Of(item, found.Backups, found.Blocked, item.Paths.FirstOrDefault(Directory.Exists));

    /// <summary>The folders of the simulators Xcode lists as unavailable (their runtime is gone), from <c>simctl</c>.</summary>
    static async Task<IReadOnlyList<string>> UnavailableSimulatorsAsync()
    {
        var (code, output) = await RunAsync("/usr/bin/xcrun", ["simctl", "list", "devices", "unavailable", "-j"], TimeSpan.FromMinutes(1)).ConfigureAwait(false);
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
                this.Keep(new TidyRun(started, false, ct.IsCancellationRequested, freed.Failed + freed.Protected, parts));
                this.Last = this.Last is { } last ? Forget(last, done) : null;
                // What went to the Trash can't be picked again; what stayed is still picked, to try again.
                this.picked.RemoveWhere(p => !File.Exists(p) && !Directory.Exists(p));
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
            // Never the person's own files, whatever a stored job says: those are only ever picked by hand.
            var yours = DevSpace.Items().Where(i => i.How == TidyHow.Trash).Select(i => i.Id).ToHashSet();
            var only = rowIds.Where(id => !yours.Contains(id)).ToHashSet();
            var plan = await this.PlanAsync(only).ConfigureAwait(false);
            var now = plan.At;
            var scan = await Task.Run(() => Scan(plan, ct), ct).ConfigureAwait(false);
            var rows = this.Rows(scan).Where(r => only.Contains(r.Id) && !r.IsYours && r.Bytes > 0 && !r.Blocked).ToList();
            var (freed, _, done, parts) = await this.CleanRowsAsync(rows, scan, ct).ConfigureAwait(false);
            this.Set(() =>
            {
                this.LastFreed = freed;
                this.LastEmptiedTrash = false;
                this.LastByItself = now;
                this.Keep(new TidyRun(now, true, ct.IsCancellationRequested, freed.Failed + freed.Protected, parts));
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
        var cleaner = new TidyCleaner(new TidyGuard(this.places, this.Folders), this.Folders, this.Spare, this.files, () => this.time.GetUtcNow().UtcDateTime, RunAsync,
            rows.Any(r => r.Id == DevSpace.DockerId) ? DockerCli.Find(DevSpace.ThisOs, Home, Environment.GetEnvironmentVariable) : null);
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
                    var one = await Task.Run(() => cleaner.CleanAsync(row, scan, ct)).ConfigureAwait(false);
                    freed += one;
                    if (one.Bytes > 0 || one.Files > 0)
                        parts.Add(new TidyRunRow(row.Id, one.Bytes, one.Files));
                }
                if (!ct.IsCancellationRequested)
                    done.Add(row);
            }
            this.logger.LogInformation("Tidy: cleaned {Rows}{Stopped}, {Bytes} bytes freed, {Files} files deleted, {Failed} files left, {Protected} protected", String.Join(", ", done.Select(r => r.Id)), ct.IsCancellationRequested ? " (stopped)" : "", freed.Bytes, freed.Files, freed.Failed, freed.Protected);
            var trashed = done.Where(r => r.IsYours).ToList();
            if (trashed.Count > 0)
                Usage.Action("tidy.trash", ("rows", trashed.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("items", trashed.Sum(r => r.Files?.Count ?? 0).ToString(System.Globalization.CultureInfo.InvariantCulture)));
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
    /// <remarks>A row of the person's files loses only what's no longer where it was (in the Trash now); the rest stays to pick.</remarks>
    public static TidyScan Forget(TidyScan scan, IReadOnlyList<TidyRow> cleaned)
    {
        var gone = cleaned.Where(r => r.Group == TidyGroup.Projects).SelectMany(r => r.Targets).ToHashSet(StringComparer.Ordinal);
        var emptied = cleaned.Where(r => r.Group != TidyGroup.Projects && !r.IsYours).Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        var trashed = cleaned.Where(r => r.IsYours).SelectMany(r => r.Targets).Where(p => !File.Exists(p) && !Directory.Exists(p)).ToHashSet(StringComparer.Ordinal);
        var projects = scan.Projects.Where(p => !p.Paths.All(gone.Contains)).ToList();
        var items = scan.Items.Select(u => emptied.Contains(u.Item.Id)
            ? u with { Targets = [], Bytes = 0, Blocked = false }
            : u.Files is { } files && files.Any(f => trashed.Contains(f.Path))
                ? YourFiles.Of(u.Item, files.Where(f => !trashed.Contains(f.Path)).ToList(), u.Blocked, u.Where)
                : u).ToList();
        return scan with { Projects = projects, Items = items };
    }

    /// <summary>
    /// Runs a tool to its end, or until <paramref name="timeout"/> (when it's stopped, and fails): its exit code and what it
    /// printed. -1 when it isn't there (no Xcode command line tools, no Docker) or took too long.
    /// </summary>
    static async Task<(int Code, string Output)> RunAsync(string file, IReadOnlyList<string> args, TimeSpan timeout)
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
            using var limit = new CancellationTokenSource(timeout);
            try
            {
                await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                return (-1, "");
            }
            return (process.ExitCode, await output.ConfigureAwait(false));
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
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

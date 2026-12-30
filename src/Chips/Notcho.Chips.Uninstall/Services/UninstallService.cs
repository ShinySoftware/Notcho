using Microsoft.Extensions.Logging;
using Notcho.Platform;
using Shiny;

namespace Notcho.Services;

/// <summary>What the Apps tab shows.</summary>
public enum UninstallScreen
{
    /// <summary>The installed apps, filtered, searched and sorted.</summary>
    List,
    /// <summary>One app, with its leftovers ticked by how sure they are.</summary>
    App,
    /// <summary>Everything about to go, with its size, waiting for Move to Trash or Cancel.</summary>
    Confirm,
    /// <summary>A run under way.</summary>
    Working,
    /// <summary>What the last run did.</summary>
    Result,
    /// <summary>What apps already gone left behind.</summary>
    Orphans
}

/// <summary>What the confirmation is for.</summary>
public enum UninstallMode
{
    /// <summary>The app and its leftovers (on Windows, the leftovers its uninstaller left).</summary>
    Uninstall,
    /// <summary>The app's data, the app kept.</summary>
    Reset,
    /// <summary>What apps already gone left.</summary>
    Orphans
}

/// <summary>Why no leftovers of apps already gone are offered.</summary>
public enum OrphansUnknown
{
    /// <summary>They are, or there are none.</summary>
    None,
    /// <summary>The system can't say which bundle ids it knows (Spotlight is off).</summary>
    NoIndex,
    /// <summary>Spotlight doesn't know every installed app, so it can't be trusted to say an app is gone.</summary>
    IncompleteIndex
}

/// <summary>
/// The Apps part of the Clean tab: the installed apps (listed as the tab opens, through the head's <see cref="IInstalledApps"/>),
/// one picked with its leftovers found by <see cref="LeftoverRules"/> and ticked by tier, and the confirmation and run of
/// an uninstall, a reset of its data, or the leftovers of apps already gone (<see cref="UninstallRun"/>). Everything goes
/// to the Trash, never deleted; nothing is offered where the head can't put things there. State lives here, not on the
/// tab, which is built again on every <see cref="Changed"/>, raised on the main thread.
/// </summary>
[Singleton]
public sealed class UninstallService
{
    /// <summary>The tab's id: stored, never renamed.</summary>
    public const string TabId = "Uninstall";

    /// <summary>The list is read again when the tab opens this long after it was last read.</summary>
    static readonly TimeSpan ListFresh = TimeSpan.FromMinutes(2);

    readonly IInstalledApps? apps;
    readonly IFileActions? files;
    readonly IDispatcher dispatcher;
    readonly UninstallServiceLocalized l;
    readonly ILogger logger;
    readonly ProtectedPlaces protectedPlaces;
    readonly IReadOnlyList<LeftoverPlace> places;
    readonly HashSet<string> ticked = new(StringComparer.Ordinal);

    /// <summary>Moves on with every pick, so what's found for an app picked before is dropped.</summary>
    int generation;
    DateTimeOffset listedAt;
    readonly TimeProvider time;

    public UninstallService(
        IEnumerable<IInstalledApps> apps,
        IEnumerable<IFileActions> files,
        IDispatcher dispatcher,
        Notcho.Services.UninstallServiceLocalized l,
        ILogger<UninstallService> logger,
        ProtectedPlaces? protectedPlaces = null,
        IReadOnlyList<LeftoverPlace>? places = null,
        TimeProvider? time = null)
    {
        this.time = time ?? TimeProvider.System;
        this.apps = apps.FirstOrDefault();
        this.files = files.FirstOrDefault();
        this.dispatcher = dispatcher;
        this.l = l;
        this.logger = logger;
        this.protectedPlaces = protectedPlaces ?? ProtectedPlaces.Here;
        this.places = places ?? LeftoverPlaces.Here();
    }

    /// <summary>Raised on the main thread when anything the tab shows changes.</summary>
    public event EventHandler? Changed;

    /// <summary>The time now, from the clock the service was given, for what the tab says about how long ago.</summary>
    public DateTimeOffset Now => this.time.GetUtcNow();

    /// <summary>
    /// Whether there's an Apps tab here: the head lists apps, and can take one away (a Mac moves it to the Trash, so only
    /// where it can; Windows runs its uninstaller). Linux has none.
    /// </summary>
    public bool IsSupported => this.apps != null && (this.apps.RunsUninstallers || this.CanTrash);

    /// <summary>Whether things can go to the Trash here; without, no leftovers are offered.</summary>
    public bool CanTrash => this.files?.CanTrash == true;

    /// <summary>An app is uninstalled by running its own uninstaller (Windows), not by moving it to the Trash.</summary>
    public bool RunsUninstallers => this.apps?.RunsUninstallers == true;

    /// <summary>Whether leftovers of apps already gone can be looked for: a Mac, where the system can say which apps it knows.</summary>
    public bool OffersOrphans => this.apps != null && !this.apps.RunsUninstallers && this.CanTrash;

    /// <summary>Every app installed, the system's included; null until the first listing is done.</summary>
    public IReadOnlyList<InstalledApp>? Apps { get; private set; }

    public bool Listing { get; private set; }

    public AppFilter Filter { get; private set; }

    public AppSort Sort { get; private set; }

    /// <summary>What's searched for, or empty.</summary>
    public string Search { get; private set; } = "";

    public UninstallScreen Screen { get; private set; }

    public UninstallMode Mode { get; private set; }

    /// <summary>The app picked, on its screen and the ones after it.</summary>
    public InstalledApp? Picked { get; private set; }

    /// <summary>What was read about the picked app once it was picked; null while it's read.</summary>
    public InstalledAppDetail? Detail { get; private set; }

    /// <summary>The picked app's leftovers, or the leftovers of apps already gone, measured; null while they're looked for.</summary>
    public IReadOnlyList<Leftover>? Leftovers { get; private set; }

    /// <summary>Why no leftovers of apps already gone are offered.</summary>
    public OrphansUnknown OrphansUnknown { get; private set; }

    /// <summary>On Windows: the program's uninstaller has run and the program is gone, so what's left is its leftovers.</summary>
    public bool UninstallerDone { get; private set; }

    /// <summary>On Windows: the uninstaller closed but the program is still listed (it was cancelled, or is still working).</summary>
    public bool StillInstalled { get; private set; }

    /// <summary>The uninstaller couldn't be started, or was refused.</summary>
    public bool UninstallerNotStarted { get; private set; }

    /// <summary>What a run is on, while one is.</summary>
    public UninstallStep? Step { get; private set; }

    /// <summary>What the last run did.</summary>
    public UninstallResult? Result { get; private set; }

    /// <summary>The paths ticked.</summary>
    public IReadOnlySet<string> Ticked => this.ticked;

    /// <summary>The list, as the filter, search and sort have it.</summary>
    public IReadOnlyList<InstalledApp> Shown => this.Apps == null ? [] : AppList.Arrange(this.Apps, this.Filter, this.Sort, this.Search, this.time.GetLocalNow());

    /// <summary>Whether any app's last opening is known, so the "not opened in" filters mean something.</summary>
    public bool KnowsLastOpened => this.Apps?.Any(a => a.LastOpened != null) == true;

    /// <summary>Whether the list can tell Intel-only apps.</summary>
    public bool KnowsArchitecture => this.Apps?.Any(a => a.Architecture != AppArchitecture.Unknown) == true;

    /// <summary>The tab opened: reads the list, the first time or once it's a while old.</summary>
    public void Opened()
    {
        Usage.Action("uninstall.open");
        if (this.Apps == null || this.time.GetUtcNow() - this.listedAt > ListFresh)
            _ = this.ListAsync();
    }

    /// <summary>Reads the installed apps again.</summary>
    public async Task ListAsync()
    {
        if (this.apps is not { } source || this.Listing)
            return;
        this.Listing = true;
        this.Raise();
        try
        {
            var listed = await Task.Run(source.List).ConfigureAwait(false);
            this.OnMain(() =>
            {
                this.Apps = listed;
                this.listedAt = this.time.GetUtcNow();
            });
        }
        catch (Exception e)
        {
            this.logger.LogWarning(e, "Listing installed apps failed");
        }
        finally
        {
            this.OnMain(() => this.Listing = false);
        }
    }

    public void SetFilter(AppFilter filter)
    {
        this.Filter = filter;
        Usage.Action("uninstall.filter", ("filter", filter.ToString()));
        this.Raise();
    }

    public void SetSort(AppSort sort)
    {
        this.Sort = sort;
        Usage.Action("uninstall.sort", ("sort", sort.ToString()));
        this.Raise();
    }

    public void SetSearch(string search)
    {
        this.Search = search.Trim();
        if (this.Search.Length > 0)
            Usage.Action("uninstall.search");
        this.Raise();
    }

    /// <summary>Picks an app: its screen, with its leftovers looked for and measured off the main thread.</summary>
    public void Pick(InstalledApp app)
    {
        Usage.Action("uninstall.pick");
        var at = ++this.generation;
        this.Picked = app;
        this.Detail = null;
        this.Leftovers = null;
        this.UninstallerDone = this.StillInstalled = this.UninstallerNotStarted = false;
        this.ticked.Clear();
        this.Screen = UninstallScreen.App;
        this.Raise();
        if (this.apps is not { } source)
            return;
        _ = Task.Run(() =>
        {
            var detail = source.Detail(app);
            IReadOnlyList<Leftover> found = this.CanTrash && !source.RunsUninstallers ? this.FindFor(app, detail, this.Apps ?? []) : [];
            this.OnMain(() =>
            {
                if (at != this.generation)
                    return;
                this.Detail = detail;
                this.Show(found);
            });
        });
    }

    /// <summary>Back to the list from an app or the leftovers of apps gone.</summary>
    public void Back()
    {
        this.generation++;
        this.Screen = UninstallScreen.List;
        this.Picked = null;
        this.Leftovers = null;
        this.Raise();
    }

    public void Toggle(string path)
    {
        if (!this.ticked.Remove(path))
            this.ticked.Add(path);
        this.Raise();
    }

    /// <summary>
    /// Uninstall was pressed: on a Mac the confirmation, listing the app and everything ticked; on Windows the program's
    /// own uninstaller, where the person sees it, and its leftovers looked for once it has gone.
    /// </summary>
    public void AskToUninstall()
    {
        if (this.Picked is not { } app)
            return;
        if (this.RunsUninstallers && !this.UninstallerDone)
        {
            _ = this.RunUninstallerAsync(app);
            return;
        }
        this.Mode = UninstallMode.Uninstall;
        this.Screen = UninstallScreen.Confirm;
        this.Raise();
    }

    /// <summary>Reset was pressed: the confirmation, listing what's ticked, the app kept.</summary>
    public void AskToReset()
    {
        this.Mode = UninstallMode.Reset;
        this.Screen = UninstallScreen.Confirm;
        this.Raise();
    }

    /// <summary>Move to Trash on the leftovers of apps already gone: the confirmation, listing what's ticked.</summary>
    public void AskToTrashOrphans()
    {
        this.Mode = UninstallMode.Orphans;
        this.Screen = UninstallScreen.Confirm;
        this.Raise();
    }

    /// <summary>The leftovers of apps already gone, looked for afresh.</summary>
    public void ShowOrphans()
    {
        Usage.Action("uninstall.orphans");
        var at = ++this.generation;
        this.Picked = null;
        this.Leftovers = null;
        this.OrphansUnknown = OrphansUnknown.None;
        this.ticked.Clear();
        this.Screen = UninstallScreen.Orphans;
        this.Raise();
        if (this.apps is not { } source || !this.OffersOrphans)
            return;
        _ = Task.Run(() =>
        {
            var installed = this.Apps ?? source.List();
            var known = source.KnownBundleIds();
            // An app here that Spotlight doesn't know means it can't be trusted to say one is gone.
            var unknown = known == null
                ? OrphansUnknown.NoIndex
                : installed.Any(a => a.BundleId is { Length: > 0 } id && !a.IsSystem && !known.Contains(id))
                    ? OrphansUnknown.IncompleteIndex
                    : OrphansUnknown.None;
            IReadOnlyList<Leftover> found = unknown == OrphansUnknown.None && known != null
                ? Measured(LeftoverRules.Orphans(this.places, installed.Select(a => a.BundleId ?? ""), known, source.ProgramMissing, this.time.GetUtcNow(), this.protectedPlaces))
                : [];
            this.OnMain(() =>
            {
                if (at != this.generation)
                    return;
                this.OrphansUnknown = unknown;
                this.Show(found);
            });
        });
    }

    /// <summary>The confirmation's Move to Trash: runs what it listed.</summary>
    public async Task ConfirmAsync()
    {
        if (this.apps is not { } source || this.files is not { } trash || !this.CanTrash || this.Screen != UninstallScreen.Confirm)
            return;
        var plan = this.Plan();
        var back = this.Mode;
        Usage.Action("uninstall." + (back switch { UninstallMode.Reset => "reset", UninstallMode.Orphans => "orphans-trash", _ => "uninstall" }),
            ("items", plan.Leftovers.Count.ToString()), ("app", (plan.App != null).ToString()));
        this.Screen = UninstallScreen.Working;
        this.Step = null;
        this.Raise();
        UninstallResult result;
        try
        {
            var run = new UninstallRun(source, trash, this.protectedPlaces);
            result = await run.RunAsync(plan, step => this.OnMain(() => this.Step = step)).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            this.logger.LogWarning(e, "Uninstall run failed");
            result = new UninstallResult(UninstallStop.None, 0, 0, plan.Leftovers.Select(x => x.Path).ToList(), [], false, false);
        }
        this.OnMain(() =>
        {
            this.Result = result;
            this.Step = null;
            this.Screen = UninstallScreen.Result;
        });
        if (back != UninstallMode.Reset)
            await this.ListAsync().ConfigureAwait(false);
    }

    /// <summary>The confirmation's Cancel, or Done after a run: back where it came from.</summary>
    public void Cancel()
    {
        this.Screen = this.Mode == UninstallMode.Orphans ? UninstallScreen.Orphans : UninstallScreen.App;
        this.Raise();
    }

    /// <summary>Done after a run: the list, or the app's screen again after a reset.</summary>
    public void Finish()
    {
        this.Result = null;
        if (this.Mode == UninstallMode.Reset && this.Picked is { } app)
        {
            this.Pick(app);
            return;
        }
        this.Back();
    }

    /// <summary>What the confirmation lists, in the order it goes.</summary>
    public UninstallPlan Plan()
    {
        var leftovers = (this.Leftovers ?? []).Where(x => this.ticked.Contains(x.Path)).ToList();
        var app = this.Picked;
        var bundle = this.Mode == UninstallMode.Uninstall && !this.RunsUninstallers && app != null
            ? app with { Bytes = this.Detail?.Bytes is > 0 ? this.Detail.Bytes : app.Bytes }
            : null;
        var quit = this.Mode == UninstallMode.Orphans || this.RunsUninstallers ? null : app;
        return new UninstallPlan(bundle, quit, leftovers, this.l.AdminPrompt, this.Detail?.HasSystemExtensions == true);
    }

    async Task RunUninstallerAsync(InstalledApp app)
    {
        if (this.apps is not { } source)
            return;
        Usage.Action("uninstall.run-uninstaller");
        this.UninstallerNotStarted = this.StillInstalled = false;
        this.Screen = UninstallScreen.Working;
        this.Step = UninstallStep.App;
        this.Raise();
        var outcome = await source.RunUninstallerAsync(app).ConfigureAwait(false);
        var listed = outcome == UninstallerOutcome.Ran ? await Task.Run(source.List).ConfigureAwait(false) : null;
        var gone = listed != null && listed.All(a => a.Id != app.Id);
        IReadOnlyList<Leftover> found = gone && this.CanTrash ? this.FindFor(app, this.Detail ?? new InstalledAppDetail(null, -1, false), listed!) : [];
        this.OnMain(() =>
        {
            this.Step = null;
            this.Screen = UninstallScreen.App;
            if (listed != null)
            {
                this.Apps = listed;
                this.listedAt = this.time.GetUtcNow();
            }
            this.UninstallerNotStarted = outcome != UninstallerOutcome.Ran;
            this.StillInstalled = outcome == UninstallerOutcome.Ran && !gone;
            this.UninstallerDone = gone;
            if (gone)
                this.Show(found);
        });
    }

    /// <summary>An app's leftovers, measured: everything a rule matches that no other app installed also matches.</summary>
    IReadOnlyList<Leftover> FindFor(InstalledApp app, InstalledAppDetail detail, IReadOnlyList<InstalledApp> installed)
    {
        // Every other app counts, the system's too, and another copy of this one (two copies of Xcode share one id).
        var others = installed.Where(a => a.Id != app.Id).Select(a => AppIdentity.Of(a)).ToList();
        var leftovers = LeftoverRules.Find(AppIdentity.Of(app, detail.TeamId), others, this.places, this.protectedPlaces).ToList();
        if (this.RunsUninstallers)
        {
            var roots = new[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)
            }.Where(r => r.Length > 0).ToList();
            var folder = LeftoverRules.InstallFolder(app, installed.Where(a => a.Id != app.Id).ToList(), roots, this.protectedPlaces);
            if (folder != null && leftovers.All(x => x.Path != folder.Path))
                leftovers.Insert(0, folder);
        }
        return Measured(leftovers);
    }

    static IReadOnlyList<Leftover> Measured(IReadOnlyList<Leftover> leftovers) => leftovers.Select(x => x with { Bytes = UninstallRun.Measure(x.Path) }).ToList();

    /// <summary>Shows what was found, the sure ones ticked and the loose ones not.</summary>
    void Show(IReadOnlyList<Leftover> found)
    {
        this.Leftovers = found;
        this.ticked.Clear();
        foreach (var leftover in found.Where(x => x.Tier != LeftoverTier.Possible))
            this.ticked.Add(leftover.Path);
        this.Raise();
    }

    void Raise() => this.OnMain(() => { });

    /// <summary>Changes state on the main thread, then says so.</summary>
    void OnMain(Action change)
        => this.dispatcher.Dispatch(() =>
        {
            change();
            this.Changed?.Invoke(this, EventArgs.Empty);
        });
}

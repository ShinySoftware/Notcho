using Notcho.Platform;

namespace Notcho.Services;

/// <summary>What one press of Uninstall, Reset or Move to Trash is to take away, as the confirmation listed it.</summary>
/// <param name="App">The app itself, moved to the Trash first (a Mac's bundle); null when only its data goes, or on Windows.</param>
/// <param name="QuitFirst">The app asked to quit before anything goes; null when there's no app to ask (leftovers of one gone).</param>
/// <param name="Leftovers">What else goes, ticked.</param>
/// <param name="AdminPrompt">What the administrator's prompt says, if one is needed.</param>
/// <param name="HasSystemExtensions">The app carries a system extension or driver.</param>
public sealed record UninstallPlan(InstalledApp? App, InstalledApp? QuitFirst, IReadOnlyList<Leftover> Leftovers, string AdminPrompt, bool HasSystemExtensions = false);

/// <summary>Why a run stopped before the end, or that it didn't.</summary>
public enum UninstallStop
{
    /// <summary>It ran to the end; anything that couldn't go is in <see cref="UninstallResult.Left"/>.</summary>
    None,
    /// <summary>The app wouldn't quit: nothing was touched.</summary>
    WontQuit,
    /// <summary>The app couldn't be moved to the Trash (or the administrator's prompt was declined for it): nothing else was touched.</summary>
    AppLeft,
    /// <summary>The app's bundle is somewhere nothing may be taken from: nothing was touched.</summary>
    AppRefused
}

/// <summary>What a run did.</summary>
/// <param name="Moved">How many things went to the Trash, the app included.</param>
/// <param name="Bytes">How big they were, as measured before.</param>
/// <param name="Left">What couldn't be moved and is where it was.</param>
/// <param name="Refused">What <see cref="ProtectedPlaces"/> refused when it was checked again just before, left where it was.</param>
/// <param name="AdminDeclined">The administrator's prompt was declined, so what needed it was left.</param>
/// <param name="RestartMayBeNeeded">A launch daemon, a driver or a system extension went: only a restart stops one that's running.</param>
public sealed record UninstallResult(UninstallStop Stopped, int Moved, long Bytes, IReadOnlyList<string> Left, IReadOnlyList<string> Refused, bool AdminDeclined, bool RestartMayBeNeeded);

/// <summary>
/// Takes an app, its data, or what apps already gone left, to the Trash, in this order: the app asked to quit (never
/// forced: one that won't is left alone, and nothing goes); the app's bundle; then its leftovers; and last, in one
/// administrator's prompt, whatever only an administrator may move. Everything is checked against
/// <see cref="ProtectedPlaces"/> again just before it goes, and goes through <see cref="IFileActions.MoveToTrashAsync"/>
/// (or the head's administrator's move into the Trash): nothing is ever deleted. No views, so tested with fakes.
/// </summary>
public sealed class UninstallRun
{
    /// <summary>How long an app asked to quit has to go: long enough to ask about a document to save.</summary>
    public static readonly TimeSpan QuitWait = TimeSpan.FromSeconds(20);

    readonly IInstalledApps apps;
    readonly IFileActions files;
    readonly ProtectedPlaces protectedPlaces;

    public UninstallRun(IInstalledApps apps, IFileActions files, ProtectedPlaces protectedPlaces)
    {
        this.apps = apps;
        this.files = files;
        this.protectedPlaces = protectedPlaces;
    }

    /// <summary>
    /// Whether <paramref name="path"/> may go: <see cref="ProtectedPlaces"/> lets it, and a real folder holds nothing it
    /// protects. A link is only ever moved itself, so what it points to isn't looked into.
    /// </summary>
    public bool MayGo(string path)
    {
        if (!this.protectedPlaces.Allows(path, ProtectedUse.Found))
            return false;
        var folder = new DirectoryInfo(path);
        return !(folder.Exists && folder.LinkTarget == null && this.protectedPlaces.HoldsProtected(path));
    }

    /// <summary>Runs <paramref name="plan"/>, saying what it's on through <paramref name="step"/>.</summary>
    public async Task<UninstallResult> RunAsync(UninstallPlan plan, Action<UninstallStep>? step = null)
    {
        // Gone since it was listed: nothing to do for it.
        var leftovers = plan.Leftovers.Where(l => Exists(l.Path)).ToList();
        var refused = leftovers.Where(l => !this.MayGo(l.Path)).Select(l => l.Path).ToList();
        var allowed = leftovers.Where(l => !refused.Contains(l.Path)).ToList();
        var app = plan.App?.Path is { } bundle && Exists(bundle) ? bundle : null;
        if (app != null && !this.MayGo(app))
            return new UninstallResult(UninstallStop.AppRefused, 0, 0, [], [app, .. refused], false, false);

        if (plan.QuitFirst is { } running)
        {
            step?.Invoke(UninstallStep.Quitting);
            var quit = await this.apps.QuitAsync(running, QuitWait).ConfigureAwait(false);
            if (quit == QuitOutcome.StillRunning)
                return new UninstallResult(UninstallStop.WontQuit, 0, 0, [], refused, false, false);
        }

        var moved = new List<string>();
        var left = new List<string>();
        var adminDone = false;
        var adminDeclined = false;
        if (app != null)
        {
            step?.Invoke(UninstallStep.App);
            var trashed = await this.files.MoveToTrashAsync([app]).ConfigureAwait(false);
            if (trashed.Left.Count > 0)
            {
                // An app installed for every user: the administrator moves it, with everything else only they may, in one prompt.
                var withApp = new List<string> { app };
                withApp.AddRange(allowed.Where(l => l.Shared || l.NeedsAdmin).Select(l => l.Path));
                step?.Invoke(UninstallStep.Administrator);
                var admin = await this.AsAdministrator(withApp, plan.AdminPrompt).ConfigureAwait(false);
                if (admin.Outcome != AdminTrashOutcome.Done || admin.Left.Contains(app))
                    return new UninstallResult(UninstallStop.AppLeft, 0, 0, [app], refused, admin.Outcome == AdminTrashOutcome.Cancelled, false);
                adminDone = true;
                moved.AddRange(withApp.Where(p => !admin.Left.Contains(p)));
                left.AddRange(admin.Left);
            }
            else
            {
                moved.Add(app);
            }
        }

        // The person's own first, then what every user shares that they may move themselves.
        var plain = allowed.Where(l => !l.NeedsAdmin && !(adminDone && l.Shared)).OrderBy(l => l.Shared).Select(l => l.Path).ToList();
        List<string> forAdmin = adminDone ? [] : allowed.Where(l => l.NeedsAdmin).Select(l => l.Path).ToList();
        if (plain.Count > 0)
        {
            step?.Invoke(UninstallStep.Leftovers);
            // Checked once more, just before: a folder may have been given something since it was listed.
            var now = plain.Where(this.MayGo).ToList();
            refused.AddRange(plain.Except(now));
            var trashed = await this.files.MoveToTrashAsync(now).ConfigureAwait(false);
            moved.AddRange(now.Except(trashed.Left));
            var shared = allowed.Where(l => l.Shared).Select(l => l.Path).ToHashSet();
            // What every user shares and the person couldn't move goes to the administrator; their own is just left.
            if (!adminDone)
                forAdmin.AddRange(trashed.Left.Where(shared.Contains));
            left.AddRange(trashed.Left.Where(p => adminDone || !shared.Contains(p)));
        }

        if (forAdmin.Count > 0)
        {
            step?.Invoke(UninstallStep.Administrator);
            var now = forAdmin.Where(this.MayGo).ToList();
            refused.AddRange(forAdmin.Except(now));
            var admin = await this.AsAdministrator(now, plan.AdminPrompt).ConfigureAwait(false);
            adminDeclined = admin.Outcome == AdminTrashOutcome.Cancelled;
            var notMoved = admin.Outcome == AdminTrashOutcome.Done ? admin.Left : now;
            moved.AddRange(now.Except(notMoved));
            left.AddRange(notMoved);
        }

        var movedSet = moved.ToHashSet();
        var bytes = plan.Leftovers.Where(l => movedSet.Contains(l.Path)).Sum(l => Math.Max(0, l.Bytes))
            + (app != null && movedSet.Contains(app) ? Math.Max(0, plan.App!.Bytes) : 0);
        var restart = (plan.HasSystemExtensions && app != null && movedSet.Contains(app))
            || plan.Leftovers.Any(l => movedSet.Contains(l.Path) && NeedsRestart(l));
        return new UninstallResult(UninstallStop.None, moved.Count, bytes, left.Distinct().ToList(), refused.Distinct().ToList(), adminDeclined, restart);
    }

    /// <summary>A launch daemon, a privileged helper, a driver or a system extension: running until the next restart.</summary>
    public static bool NeedsRestart(Leftover leftover)
        => leftover.Kind is PlaceKind.LaunchDaemons or PlaceKind.HelperTools
            || leftover.Path.EndsWith(".kext", StringComparison.OrdinalIgnoreCase)
            || leftover.Path.EndsWith(".systemextension", StringComparison.OrdinalIgnoreCase);

    async Task<AdminTrashResult> AsAdministrator(IReadOnlyList<string> paths, string prompt)
        => paths.Count == 0
            ? new AdminTrashResult(AdminTrashOutcome.Done, [])
            : await this.apps.TrashAsAdministratorAsync(paths, prompt).ConfigureAwait(false);

    static bool Exists(string path)
    {
        var file = new FileInfo(path);
        return file.Exists || Directory.Exists(path) || file.LinkTarget != null;
    }

    /// <summary>How much room a file or folder takes (see <see cref="DiskSize.Of"/>).</summary>
    public static long Measure(string path) => DiskSize.Of(path);
}

/// <summary>What a run is on, for the tab to say.</summary>
public enum UninstallStep { Quitting, App, Leftovers, Administrator }

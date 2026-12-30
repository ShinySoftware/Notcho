using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// Disk space's word with <see cref="ProtectedPlaces"/>: what a scan may offer, and what a clean may take at the last
/// moment. On top of every other rule (links, folders ignored, what's measured again), never in place of them.
/// </summary>
/// <param name="chosen">The project folders in Settings ▸ Disk space: what a rule finds in one may go, even in Documents.</param>
public sealed class TidyGuard(ProtectedPlaces places, IReadOnlyList<string> chosen)
{
    /// <summary>The protected places asked.</summary>
    public ProtectedPlaces Places => places;

    /// <summary>The project folders, where what a rule found may go even inside the person's own folders.</summary>
    public IReadOnlyList<string> Chosen => chosen;

    /// <summary>
    /// Whether a scan may offer <paramref name="path"/>. What isn't a path (a Time Machine snapshot's name) isn't the
    /// protected places' to answer, and is offered.
    /// </summary>
    public bool Offers(string path, ProtectedUse use) => !Path.IsPathRooted(path) || places.Allows(path, use, chosen);

    /// <summary>
    /// Whether <paramref name="path"/> may go now: offered, and, when it's a folder that goes whole, holding nothing
    /// protected anywhere below it (a <c>.git</c>, an <c>.env</c>). Walks the folder, so it's asked just before it goes.
    /// </summary>
    public bool MayGo(string path, ProtectedUse use)
    {
        if (!this.Offers(path, use))
            return false;
        var dir = new DirectoryInfo(path);
        // Everything Disk space deletes for good is made again by its tool, so an editor's folder a package shipped in it
        // doesn't keep it; a .git or a secret does.
        return !(dir.Exists && DevSpace.IsReal(dir) && places.HoldsProtected(path, remade: true));
    }
}

/// <summary>
/// Cleans one row of a scan: deletes what can be made again for good, puts the person's own files in the Trash, or asks
/// the tool that owns a row (<c>simctl</c>, <c>docker</c>, <c>tmutil</c>) to. Every path is put to <see cref="TidyGuard"/>
/// just before it goes, and one refused is left and counted (<see cref="Freed.Protected"/>). Apart from the service so
/// it's tested on folders of its own, with a fake Trash and fake tools.
/// </summary>
/// <param name="folders">The folders projects are looked for in now: a project no longer in one is left.</param>
/// <param name="spare">The folders never touched now: ignored since the scan, they're still spared.</param>
/// <param name="files">The head's file actions, for the Trash; null where there are none.</param>
/// <param name="now">The time now, for what ages out.</param>
/// <param name="run">Runs a tool to its end: its exit code and what it printed.</param>
/// <param name="docker">The <c>docker</c> command, or null where there's none.</param>
public sealed class TidyCleaner(
    TidyGuard guard,
    IReadOnlyList<string> folders,
    IReadOnlyCollection<string> spare,
    IFileActions? files,
    Func<DateTime> now,
    Func<string, IReadOnlyList<string>, TimeSpan, Task<(int Code, string Output)>> run,
    string? docker)
{
    /// <summary>How long a tool is given to clean before it's given up on.</summary>
    static readonly TimeSpan ToolTime = TimeSpan.FromMinutes(30);

    /// <summary>
    /// One row. Projects whose output changed since the scan (built since) are passed over; what ages out is measured again
    /// first, so nothing touched since the scan goes; a file of the person's opened or changed since is left; the tools'
    /// rows are cleaned by their tools.
    /// </summary>
    public async Task<Freed> CleanAsync(TidyRow row, TidyScan scan, CancellationToken ct)
    {
        if (row.Id == TidyService.SimulatorsId)
        {
            var (code, _) = await run("/usr/bin/xcrun", ["simctl", "delete", "unavailable"], ToolTime).ConfigureAwait(false);
            return code == 0 ? new Freed(row.Bytes, 0) : new Freed(0, 1);
        }
        if (row.Id == DevSpace.DockerId)
            return await this.PruneDockerAsync(row).ConfigureAwait(false);
        if (row.Id == DevSpace.TimeMachineId)
        {
            var (code, _) = await run("/usr/bin/tmutil", ["thinlocalsnapshots", "/", TimeMachineSnapshots.PurgeBytes, "4"], ToolTime).ConfigureAwait(false);
            return code == 0 ? default : new Freed(0, 1);
        }
        if (row.How == TidyHow.Trash)
            return await this.TrashAsync(row, scan).ConfigureAwait(false);

        if (row.Group == TidyGroup.Projects)
        {
            var unchanged = row.Targets
                .Where(p => folders.Any(f => DevSpace.Holds(f, p)))
                .Where(p => !DevSpace.Touches(p, spare))
                .Where(p => Directory.GetLastWriteTimeUtc(p) < scan.At.UtcDateTime);
            return this.DeleteAll(unchanged, keepEmpty: false, ct);
        }

        var item = scan.Items.First(u => u.Item.Id == row.Id).Item;
        var targets = item.How == TidyHow.Contents
            ? this.MeasureAgain(item, ct)
            : row.Targets.Where(p => !DevSpace.Touches(p, spare)).ToList();
        var use = row.Id == DevSpace.DsStoreId ? ProtectedUse.Remade : ProtectedUse.Found;
        return this.DeleteAll(targets, keepEmpty: item.OlderThan > TimeSpan.Zero, ct, use);
    }

    /// <summary>Deletes each target in turn, for good, until stopped; one the protected places refuse now is left and counted.</summary>
    Freed DeleteAll(IEnumerable<string> targets, bool keepEmpty, CancellationToken ct, ProtectedUse use = ProtectedUse.Found) => targets
        .TakeWhile(_ => !ct.IsCancellationRequested)
        .Aggregate(default(Freed), (sum, path) => sum + (guard.MayGo(path, use)
            ? DevSpace.Delete(path, ct, keepEmpty)
            : new Freed(0, 0, 0, 1)));

    /// <summary>What ages out of an item now, or nothing once stopped. Not put to the guard here: the delete does, and counts it.</summary>
    IReadOnlyList<string> MeasureAgain(TidyItem item, CancellationToken ct)
    {
        try
        {
            return DevSpace.Measure(item, now(), ct, spare).Targets;
        }
        catch (OperationCanceledException)
        {
            return [];
        }
    }

    /// <summary>
    /// The picked files of a row of the person's own, into the Trash and never deleted: each still there, unchanged since
    /// the scan, not spared and allowed as picked (<see cref="ProtectedUse.Picked"/>). What the Trash wouldn't take stays
    /// where it is and is counted as left; without a Trash, nothing moves.
    /// </summary>
    async Task<Freed> TrashAsync(TidyRow row, TidyScan scan)
    {
        var picked = (row.Files ?? []).Where(f => File.Exists(f.Path) || Directory.Exists(f.Path)).ToList();
        var refused = picked.Where(f => DevSpace.Touches(f.Path, spare) || !guard.MayGo(f.Path, ProtectedUse.Picked)).ToList();
        var allowed = picked.Except(refused).ToList();
        // A file opened or changed since the scan isn't the one that was picked: it's left, as one in use would be.
        var changed = allowed.Where(f => File.Exists(f.Path) && File.GetLastWriteTimeUtc(f.Path) >= scan.At.UtcDateTime).ToList();
        var going = allowed.Except(changed).ToList();
        if (files is not { CanTrash: true } || going.Count == 0)
            return new Freed(0, going.Count + changed.Count, 0, refused.Count);

        var result = await files.MoveToTrashAsync(going.Select(f => f.Path).ToList()).ConfigureAwait(false);
        var left = result.Left.ToHashSet(StringComparer.Ordinal);
        var moved = going.Where(f => !left.Contains(f.Path)).ToList();
        return new Freed(moved.Sum(f => f.Bytes), going.Count - moved.Count + changed.Count, moved.Count, refused.Count);
    }

    /// <summary>
    /// Docker's build cache, by <c>docker builder prune --all --force</c>: every build cache layer no image or container
    /// uses, never an image, a container or a volume. What it freed is what it says; its row's size when it doesn't.
    /// </summary>
    async Task<Freed> PruneDockerAsync(TidyRow row)
    {
        if (docker == null)
            return new Freed(0, 1);
        var (code, output) = await run(docker, ["builder", "prune", "--all", "--force"], ToolTime).ConfigureAwait(false);
        if (code != 0)
            return new Freed(0, 1);
        return new Freed(DockerCli.Reclaimed(output) ?? row.Bytes, 0);
    }
}

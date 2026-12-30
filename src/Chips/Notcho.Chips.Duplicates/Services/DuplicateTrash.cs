namespace Notcho.Services;

/// <summary>
/// What's about to go to the Trash, once each file has been checked again: the paths that may go, and how many were left
/// because they'd changed since the scan, or are in a protected place.
/// </summary>
/// <param name="Go">The files to move to the Trash.</param>
/// <param name="Changed">Selected files left where they are: gone, or a different size or time from the scan, or their group's kept copy is.</param>
/// <param name="Refused">Selected files left because they're somewhere nothing is ever removed from.</param>
/// <param name="Freed">What moving <paramref name="Go"/> frees, by the scan's reckoning.</param>
public sealed record DuplicateTrashPlan(IReadOnlyList<string> Go, int Changed, int Refused, long Freed);

/// <summary>
/// Decides, just before anything goes, what may: the selection made safe (<see cref="DuplicateRules.Enforce"/>), every
/// path asked of <see cref="ProtectedPlaces"/>, and every file looked at again. A selected file goes only if it's still
/// the size and has the time it had when it was hashed; and a group's selected files go only if one of the files it keeps
/// is still there as it was, so the last copy of something is never what's left to chance.
/// </summary>
public static class DuplicateTrash
{
    /// <summary>A file's size and time now, or null when it's gone, a link, or can't be read: what the check compares.</summary>
    public delegate (long Size, DateTime Modified)? Look(string path);

    /// <summary>Plans the move for <paramref name="selected"/> in <paramref name="scan"/>, looking at the files with <paramref name="look"/> (the disk, unless a test says otherwise).</summary>
    public static DuplicateTrashPlan Plan(DuplicateScan scan, IEnumerable<string> selected, DuplicateKeep keep, ProtectedPlaces places, Look? look = null)
    {
        look ??= OnDisk;
        var safe = DuplicateRules.Enforce(scan.Groups, selected, keep);
        var go = new List<string>();
        var changed = 0;
        var refused = 0;
        long freed = 0;
        foreach (var group in scan.Groups.Where(g => g.Files.Any(f => safe.Contains(f.Path))))
        {
            var chosen = group.Files.Where(f => safe.Contains(f.Path)).ToList();
            var keptStill = group.Files.Where(f => !safe.Contains(f.Path)).Any(f => Unchanged(f, look));
            if (!keptStill)
            {
                changed += chosen.Count;
            }
            else
            {
                var allowed = chosen.Where(f => places.Why(f.Path, ProtectedUse.Picked) == ProtectedReason.None).ToList();
                refused += chosen.Count - allowed.Count;
                var going = allowed.Where(f => Unchanged(f, look)).ToList();
                changed += allowed.Count - going.Count;
                go.AddRange(going.Select(f => f.Path));
                freed += DuplicateRules.Freed(group, going.Select(f => f.Path).ToHashSet());
            }
        }
        return new DuplicateTrashPlan(go, changed, refused, freed);
    }

    /// <summary>Whether a file is still as the scan saw it: there, not a link, the same size and the same time.</summary>
    static bool Unchanged(DuplicateFile file, Look look)
        => look(file.Path) is { } now && now.Size == file.Size && now.Modified == file.Modified;

    /// <summary>The file on disk now, never through a link.</summary>
    public static (long Size, DateTime Modified)? OnDisk(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || (info.Attributes & FileAttributes.ReparsePoint) != 0)
                return null;
            return (info.Length, info.LastWriteTimeUtc);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}

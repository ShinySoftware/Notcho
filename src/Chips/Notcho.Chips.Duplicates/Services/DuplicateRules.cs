namespace Notcho.Services;

/// <summary>Which copy of a group "Select all duplicates" keeps.</summary>
public enum DuplicateKeep
{
    /// <summary>The one written longest ago: most likely the original.</summary>
    Oldest,

    /// <summary>The one in the shortest path: most likely where it was put on purpose, not a copy in a subfolder.</summary>
    ShortestPath
}

/// <summary>
/// The rules for what's selected to go and what that frees, with no files or views: tested on their own. Above all, a
/// group is never emptied: whatever is pressed, at least one of its files stays unselected.
/// </summary>
public static class DuplicateRules
{
    /// <summary>A group's files in the order shown: the one kept first, then the rest by the same rule.</summary>
    public static IReadOnlyList<DuplicateFile> Ordered(DuplicateGroup group, DuplicateKeep keep) => keep == DuplicateKeep.ShortestPath
        ? group.Files.OrderBy(f => f.Path.Length).ThenBy(f => f.Modified).ThenBy(f => f.Path, StringComparer.Ordinal).ToList()
        : group.Files.OrderBy(f => f.Modified).ThenBy(f => f.Path.Length).ThenBy(f => f.Path, StringComparer.Ordinal).ToList();

    /// <summary>The copy the rule keeps.</summary>
    public static DuplicateFile Keeper(DuplicateGroup group, DuplicateKeep keep) => Ordered(group, keep)[0];

    /// <summary>
    /// What "Select all duplicates" selects in a group: every file but the one kept, leaving out those that would free
    /// nothing (a hard link or clone of the one kept, or data also held where the scan didn't look).
    /// </summary>
    public static IEnumerable<string> Duplicates(DuplicateGroup group, DuplicateKeep keep)
    {
        var keeper = Keeper(group, keep);
        return group.Files.Where(f => f.Space != keeper.Space && !f.Elsewhere).Select(f => f.Path);
    }

    /// <summary>"Select all duplicates" across every group.</summary>
    public static HashSet<string> SelectAll(IEnumerable<DuplicateGroup> groups, DuplicateKeep keep)
        => groups.SelectMany(g => Duplicates(g, keep)).ToHashSet();

    /// <summary>Whether at least one of the group's files isn't selected: the only kind of selection allowed.</summary>
    public static bool KeepsOne(DuplicateGroup group, IReadOnlySet<string> selected) => group.Files.Any(f => !selected.Contains(f.Path));

    /// <summary>
    /// Selects or unselects one file of a group. Selecting the last unselected file is refused (nothing changes): a group
    /// is never emptied. True when the selection changed.
    /// </summary>
    public static bool Toggle(DuplicateGroup group, ISet<string> selected, string path)
    {
        if (!group.Files.Any(f => f.Path == path))
            return false;
        if (selected.Remove(path))
            return true;
        var unselected = group.Files.Count(f => !selected.Contains(f.Path));
        if (unselected <= 1)
            return false;
        selected.Add(path);
        return true;
    }

    /// <summary>
    /// The selection made safe, whatever it was: in a group with every file selected, the one the rule keeps is taken
    /// out of it. What goes to the Trash always passes through here first.
    /// </summary>
    public static HashSet<string> Enforce(IEnumerable<DuplicateGroup> groups, IEnumerable<string> selected, DuplicateKeep keep)
    {
        var safe = selected.ToHashSet();
        foreach (var group in groups.Where(g => !KeepsOne(g, safe)))
            safe.Remove(Keeper(group, keep).Path);
        return safe;
    }

    /// <summary>
    /// What trashing the selected files of a group frees: the size once for each stored copy whose every name is
    /// selected, and nothing for one also held elsewhere. Hard links and clones of a file that stays free nothing.
    /// </summary>
    public static long Freed(DuplicateGroup group, IReadOnlySet<string> selected)
    {
        if (!KeepsOne(group, selected))
            return 0;
        var copies = group.Files
            .GroupBy(f => f.Space)
            .Count(space => space.All(f => selected.Contains(f.Path)) && !space.Any(f => f.Elsewhere));
        return copies * group.Size;
    }

    /// <summary>What a group frees with all its duplicates selected: what it's sorted by.</summary>
    public static long Saving(DuplicateGroup group, DuplicateKeep keep) => Freed(group, Duplicates(group, keep).ToHashSet());

    /// <summary>What the selection frees across every group.</summary>
    public static long Freed(IEnumerable<DuplicateGroup> groups, IReadOnlySet<string> selected) => groups.Sum(g => Freed(g, selected));

    /// <summary>
    /// The scan with the files that went taken out: a group left with one file isn't a group any more, and a file whose
    /// partner went no longer shares its space with it.
    /// </summary>
    public static DuplicateScan Without(DuplicateScan scan, IReadOnlySet<string> gone)
    {
        var groups = scan.Groups
            .Select(g => g with { Files = g.Files.Where(f => !gone.Contains(f.Path)).ToList() })
            .Where(g => g.Files.Count > 1)
            .Select(g => g with { Files = g.Files.Select(f => f with { Shared = f.Elsewhere || g.Files.Count(o => o.Space == f.Space) > 1 }).ToList() })
            .ToList();
        return scan with { Groups = groups };
    }
}

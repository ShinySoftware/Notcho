namespace Notcho.Services;

/// <summary>What a row of the folders window is: the folder it's over, the last place this kind of file went, a folder
/// inside it, or a new folder made for the drop.</summary>
public enum FolderRowKind
{
    Here,
    Last,
    Inside,
    NewFolder
}

/// <summary>A row of the folders window.</summary>
public sealed record FolderRow(FolderRowKind Kind, string Path);

/// <summary>
/// The rules of dropping into any folder, with no views or heads so they're tested: the window's rows, where a dropped file
/// goes (never over one already there), whether it moves or is copied, and where each kind of file went last.
/// </summary>
public static class FolderDrop
{
    /// <summary>The most folders inside that are listed.</summary>
    public const int MostInside = 10;

    /// <summary>
    /// The rows for <paramref name="folder"/>: it, the last place this kind went (when that's somewhere else and still
    /// there), the folders inside it by name (hidden ones left out), and a new folder.
    /// </summary>
    public static IReadOnlyList<FolderRow> Rows(string folder, IEnumerable<string> inside, string? last)
    {
        var rows = new List<FolderRow> { new(FolderRowKind.Here, folder) };
        if (last != null && !SamePath(last, folder))
            rows.Add(new FolderRow(FolderRowKind.Last, last));
        rows.AddRange(inside
            .Where(p => !System.IO.Path.GetFileName(p).StartsWith('.'))
            .OrderBy(p => System.IO.Path.GetFileName(p), StringComparer.CurrentCultureIgnoreCase)
            .Take(MostInside)
            .Select(p => new FolderRow(FolderRowKind.Inside, p)));
        rows.Add(new FolderRow(FolderRowKind.NewFolder, folder));
        return rows;
    }

    static bool SamePath(string a, string b)
        => String.Equals(a.TrimEnd(System.IO.Path.DirectorySeparatorChar), b.TrimEnd(System.IO.Path.DirectorySeparatorChar), OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Where a file or folder named <paramref name="name"/> goes in <paramref name="folder"/>: its own name, or with a number
    /// after it ("Report 2.pdf") when that's taken, as the file manager does. Never one that's there.
    /// </summary>
    public static string Target(string folder, string name, Func<string, bool> taken, bool isFolder = false)
    {
        var first = System.IO.Path.Combine(folder, name);
        if (!taken(first))
            return first;
        var stem = System.IO.Path.GetFileNameWithoutExtension(name);
        var extension = System.IO.Path.GetExtension(name);
        // A folder's name keeps its dots: "v1.2" isn't a file with an extension ".2".
        if (isFolder || extension.Length == 0)
        {
            stem = name;
            extension = "";
        }
        return Enumerable.Range(2, 9998).Select(n => System.IO.Path.Combine(folder, $"{stem} {n}{extension}")).First(p => !taken(p));
    }

    /// <summary>The name for a new folder in <paramref name="folder"/>, as <see cref="Target"/> would have it.</summary>
    public static string NewFolder(string folder, string untitled, Func<string, bool> taken) => Target(folder, untitled, taken, isFolder: true);

    /// <summary>
    /// It's moved when it stays on the same disk (the volume whose root is the longest that holds both), copied when it
    /// goes to another, as the file manager does.
    /// </summary>
    public static bool Moves(string from, string to, IEnumerable<string> volumeRoots)
    {
        var roots = volumeRoots.OrderByDescending(r => r.Length).ToList();
        string? RootOf(string path) => roots.FirstOrDefault(r => path.StartsWith(r, OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase));
        return RootOf(from) == RootOf(to);
    }

    /// <summary>The key a kind of file is remembered by: its extension, lower case, or "folder".</summary>
    public static string KindOf(string path, bool isFolder) => isFolder ? "folder" : System.IO.Path.GetExtension(path).ToLowerInvariant() is { Length: > 0 } e ? e : "file";

    /// <summary>Where this kind went last, from the stored lines (<c>kind|path</c>).</summary>
    public static string? LastFor(IEnumerable<string> lines, string kind)
        => lines.Select(l => l.Split('|', 2)).Where(p => p.Length == 2 && p[0] == kind).Select(p => p[1]).FirstOrDefault();

    /// <summary>The stored lines with this kind's place put first, at most <paramref name="most"/> kinds kept.</summary>
    public static IReadOnlyList<string> Remember(IEnumerable<string> lines, string kind, string folder, int most = 40)
        => lines.Where(l => !l.StartsWith(kind + "|", StringComparison.Ordinal)).Prepend(kind + "|" + folder).Take(most).ToList();
}

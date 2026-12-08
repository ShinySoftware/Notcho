namespace Notcho.Services;

/// <summary>The recent decks list: newest first, each path once, at most <see cref="Max"/>, and only files still there.</summary>
public static class RecentDecks
{
    public const int Max = 5;

    /// <summary>The list with <paramref name="path"/> at the front, once, and the oldest pushed off the end.</summary>
    public static string[] Add(IReadOnlyList<string> recents, string path)
        => recents.Where(p => !Same(p, path)).Prepend(path).Take(Max).ToArray();

    /// <summary>The list without <paramref name="path"/> (Forget, or a file that's gone).</summary>
    public static string[] Remove(IReadOnlyList<string> recents, string path)
        => recents.Where(p => !Same(p, path)).ToArray();

    /// <summary>The paths whose files are still there, in order, at most <see cref="Max"/>.</summary>
    public static string[] Existing(IReadOnlyList<string> recents, Func<string, bool> exists)
        => recents.Where(p => p.Length > 0).Where(exists).Distinct(StringComparer.OrdinalIgnoreCase).Take(Max).ToArray();

    /// <summary>One file on a Mac's (case-insensitive) disk, whichever way its name was written.</summary>
    static bool Same(string a, string b) => String.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}

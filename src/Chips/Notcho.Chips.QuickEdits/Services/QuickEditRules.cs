namespace Notcho.Services;

/// <summary>What quick edits offers for the files picked, with no views, heads or clock, so it's tested.</summary>
public static class QuickEditRules
{
    static readonly HashSet<string> Pictures = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".heic", ".heif", ".gif", ".bmp", ".tif", ".tiff", ".webp" };

    /// <summary>The most offers the little window lists.</summary>
    public const int MostOffers = 9;

    /// <summary>A picture, by its extension.</summary>
    public static bool IsPicture(string path) => Pictures.Contains(Path.GetExtension(path));

    /// <summary>Its text can be copied: one picture, where the head reads a picture's text.</summary>
    public static bool CopiesText(IReadOnlyList<string> paths, bool readsFileText)
        => readsFileText && paths.Count == 1 && IsPicture(paths[0]);

    /// <summary>What's left to offer of the picked paths: files and folders that are there, each once, in their order.</summary>
    public static IReadOnlyList<string> Usable(IEnumerable<string> paths, Func<string, bool> exists)
        => paths.Where(p => p.Length > 0).Distinct(StringComparer.Ordinal).Where(exists).ToList();

    /// <summary>A line naming what's picked: the one file's name, or how many.</summary>
    public static string Picked(IReadOnlyList<string> paths, Func<int, string> many)
        => paths.Count == 1 ? Path.GetFileName(paths[0].TrimEnd(Path.DirectorySeparatorChar)) : many(paths.Count);
}

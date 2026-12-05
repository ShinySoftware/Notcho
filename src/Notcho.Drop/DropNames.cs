namespace Notcho.Drop;

/// <summary>Names as they arrive from another computer, made safe to save under.</summary>
public static class DropNames
{
    const int MaxLength = 200;

    /// <summary>
    /// The last part of the name only (no folders, no <c>..</c>), without control characters or characters the
    /// file systems refuse, not starting with a dot, trimmed to a sane length; "file" when nothing's left.
    /// </summary>
    public static string Clean(string? name)
    {
        var last = (name ?? "").Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? "";
        var invalid = Path.GetInvalidFileNameChars().Concat(['<', '>', ':', '"', '|', '?', '*']).ToHashSet();
        var kept = new string(last.Where(c => !Char.IsControl(c) && !invalid.Contains(c)).ToArray()).Trim().TrimStart('.').TrimEnd('.', ' ');
        if (kept.Length > MaxLength)
        {
            var extension = Path.GetExtension(kept);
            var keep = extension.Length < 20 ? extension : "";
            kept = kept[..(MaxLength - keep.Length)].TrimEnd() + keep;
        }
        return kept.Length == 0 ? "file" : kept;
    }

    /// <summary>A path in the folder for the name that nothing's using yet: "name (2).ext" and so on.</summary>
    public static string Unique(string directory, string name)
    {
        var path = Path.Combine(directory, name);
        var stem = Path.GetFileNameWithoutExtension(name);
        var extension = Path.GetExtension(name);
        for (var n = 2; File.Exists(path) || Directory.Exists(path); n++)
            path = Path.Combine(directory, $"{stem} ({n}){extension}");
        return path;
    }
}

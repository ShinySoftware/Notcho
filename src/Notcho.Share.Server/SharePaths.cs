namespace Notcho.Share.Server;

/// <summary>
/// Turning what a browser asks for into a place inside the shared folder, and nowhere else. Every path a
/// request names goes through <see cref="Resolve"/>: no "..", no hidden files, and no symbolic link that
/// leads out of the folder.
/// </summary>
public static class SharePaths
{
    const int MaxName = 200;

    static readonly StringComparison PathComparison = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    static readonly char[] Forbidden = Path.GetInvalidFileNameChars().Concat(['/', '\\', ':', '*', '?', '"', '<', '>', '|']).Distinct().ToArray();

    /// <summary>
    /// The full path of <paramref name="relative"/> ("Photos/2026", "/" separated, the root being "") inside
    /// <paramref name="root"/>, or null when it would leave the folder or touch something hidden. Whether
    /// anything is there isn't checked.
    /// </summary>
    public static string? Resolve(string root, string? relative)
    {
        var segments = Segments(relative);
        if (segments == null)
            return null;

        var top = Path.GetFullPath(root);
        var full = Path.GetFullPath(Path.Combine([top, .. segments]));
        if (!IsInside(top, full))
            return null;

        // A link anywhere along the way may point outside the folder: each step is checked where it really leads.
        var walked = top;
        foreach (var segment in segments)
        {
            walked = Path.Combine(walked, segment);
            if (!StaysInside(top, walked))
                return null;
        }
        return full;
    }

    /// <summary>The path relative to the root, "/" separated, for showing and for links.</summary>
    public static string Relative(string root, string full)
    {
        var relative = Path.GetRelativePath(Path.GetFullPath(root), full).Replace('\\', '/');
        return relative == "." ? "" : relative;
    }

    /// <summary>Hidden from listings and refused when asked for: dotfiles, and what the system marks hidden.</summary>
    public static bool IsHidden(FileSystemInfo info)
        => info.Name.StartsWith('.') || (info.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0;

    /// <summary>Whether a listed entry is one to show: not hidden, and not a link leading out of the folder.</summary>
    /// <param name="top">The share's folder, already made full (once per listing, not per entry).</param>
    public static bool IsListable(string top, FileSystemInfo info)
        => !IsHidden(info) && (info.LinkTarget == null || StaysInside(top, info.FullName));

    /// <summary>
    /// A name a browser sent, made safe to create: no separators or characters the file system refuses, not
    /// hidden, not too long. Null when nothing usable is left.
    /// </summary>
    public static string? SafeName(string? name)
    {
        var cleaned = new string((name ?? "").Select(c => Forbidden.Contains(c) || Char.IsControl(c) ? '_' : c).ToArray()).Trim().TrimStart('.').Trim();
        if (cleaned.Length > MaxName)
        {
            var extension = Path.GetExtension(cleaned);
            var keep = extension.Length < 20 ? extension : "";
            cleaned = cleaned[..(MaxName - keep.Length)] + keep;
        }
        return cleaned.Length == 0 || cleaned is "." or ".." ? null : cleaned;
    }

    /// <summary>A path in <paramref name="directory"/> for <paramref name="name"/> that's free: "name (2).ext" and on, when it's taken.</summary>
    public static string Unique(string directory, string name)
    {
        var path = Path.Combine(directory, name);
        var stem = Path.GetFileNameWithoutExtension(name);
        var extension = Path.GetExtension(name);
        for (var n = 2; File.Exists(path) || Directory.Exists(path); n++)
            path = Path.Combine(directory, $"{stem} ({n}){extension}");
        return path;
    }

    static string[]? Segments(string? relative)
    {
        var segments = (relative ?? "").Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var refused = segments.Any(s => s is "." or ".." || s.StartsWith('.') || s.IndexOfAny(Forbidden) >= 0 || s.Any(Char.IsControl));
        return refused ? null : segments;
    }

    static bool IsInside(string top, string full)
    {
        var withSeparator = top.EndsWith(Path.DirectorySeparatorChar) ? top : top + Path.DirectorySeparatorChar;
        return String.Equals(full.TrimEnd(Path.DirectorySeparatorChar), top.TrimEnd(Path.DirectorySeparatorChar), PathComparison)
            || full.StartsWith(withSeparator, PathComparison);
    }

    /// <summary>A path that, if it's a link, leads somewhere inside the folder. Anything that isn't a link stays where it is.</summary>
    static bool StaysInside(string top, string path)
    {
        FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
        if (info.LinkTarget == null)
            return true;
        try
        {
            var target = info.ResolveLinkTarget(returnFinalTarget: true);
            return target != null && IsInside(top, Path.GetFullPath(target.FullName));
        }
        catch (IOException)
        {
            return false;
        }
    }
}

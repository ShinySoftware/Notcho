using System.Globalization;

namespace Notcho.Services;

/// <summary>What a capture is, from its file.</summary>
public enum CaptureKind
{
    Screenshot,
    Movie,
    Gif
}

/// <summary>
/// Where captures are saved and what they're called. Pure: the file system is passed in, so it's unit tested.
/// </summary>
public static class CaptureFiles
{
    /// <summary>A screenshot's file name, as macOS names its own: "Screenshot 2026-12-03 at 14.05.09.png".</summary>
    public static string ScreenshotName(DateTime local) => Name("Screenshot", local, ".png");

    /// <summary>A recording's file name, as macOS names its own: "Screen Recording 2026-12-03 at 14.05.09.mov".</summary>
    public static string RecordingName(DateTime local, string extension) => Name("Screen Recording", local, extension);

    static string Name(string kind, DateTime local, string extension)
        => String.Create(CultureInfo.InvariantCulture, $"{kind} {local:yyyy-MM-dd} at {local:HH.mm.ss}{extension}");

    /// <summary>The name in <paramref name="folder"/>, or "name (2).ext" and on when that's taken.</summary>
    public static string Unique(string folder, string name, Func<string, bool> exists)
    {
        var path = Path.Combine(folder, name);
        var stem = Path.GetFileNameWithoutExtension(name);
        var extension = Path.GetExtension(name);
        var n = 2;
        while (exists(path))
            path = Path.Combine(folder, $"{stem} ({n++}){extension}");
        return path;
    }

    /// <summary>
    /// The folder captures go to: the one chosen in the tab, else where the system saves its own screenshots, else the
    /// Desktop, else Pictures/Notcho. A chosen or system folder that's gone (an unplugged drive) is passed over.
    /// </summary>
    /// <param name="home">The user's home folder.</param>
    public static string Folder(string? chosen, string? system, string home, Func<string, bool> exists)
    {
        var desktop = Path.Combine(home, "Desktop");
        string?[] candidates = [chosen, system, desktop];
        return candidates
            .OfType<string>()
            .Where(f => !String.IsNullOrWhiteSpace(f))
            .Select(f => Expand(f, home))
            .FirstOrDefault(exists)
            ?? Path.Combine(home, "Pictures", "Notcho");
    }

    /// <summary>A leading "~" as the home folder, as macOS's screencapture location is often written.</summary>
    public static string Expand(string folder, string home)
        => folder == "~" ? home
            : folder.StartsWith("~/", StringComparison.Ordinal) ? Path.Combine(home, folder[2..])
            : folder;

    /// <summary>A folder as the tab shows it: its own name, or "Desktop" and the like.</summary>
    public static string FolderName(string folder) => Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar)) is { Length: > 0 } name ? name : folder;

    public static CaptureKind KindOf(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".png" or ".jpg" or ".jpeg" or ".heic" or ".tiff" => CaptureKind.Screenshot,
        ".gif" => CaptureKind.Gif,
        _ => CaptureKind.Movie
    };
}

using Notcho.Platform;

namespace Notcho.Services;

/// <summary>A screenshot or recording on the Landed shelf: where it is, what it is, and when it was saved (UTC).</summary>
public sealed record LandedFile(string Path, CaptureKind Kind, DateTimeOffset At)
{
    public string Name => System.IO.Path.GetFileName(this.Path);
}

/// <summary>Where a group of the Landed shelf's files comes: those kept first, then by the day they landed.</summary>
public enum LandedDay
{
    Kept,
    Today,
    Yesterday,
    Earlier
}

/// <summary>One heading of the Landed shelf and its files, newest first; <see cref="Date"/> is the day for <see cref="LandedDay.Earlier"/>.</summary>
public sealed record LandedGroup(LandedDay Day, DateOnly? Date, IReadOnlyList<LandedFile> Files);

/// <summary>
/// What the side's Landed shelf shows, with no files, clock or views in it so it's tested: which files in the capture folder
/// are captures, and how they're grouped (kept at the top, then by day, newest first).
/// </summary>
public static class LandedRules
{
    /// <summary>The most files the shelf lists: past that, the oldest aren't shown.</summary>
    public const int MostShown = 80;

    /// <summary>The most files in the folder looked at, so a folder of thousands never stalls a read.</summary>
    public const int MostRead = 4000;

    /// <summary>What a screenshot or a recording is saved as, here and by the system.</summary>
    static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase) { ".png", ".jpg", ".jpeg", ".heic", ".tiff", ".gif", ".mov", ".mp4", ".m4v" };

    /// <summary>
    /// How the system's own screenshots and recordings start their names, in the languages Notcho speaks and a few more: in a
    /// folder that isn't only for captures (the Desktop, where a Mac saves them), only these are taken for captures.
    /// </summary>
    static readonly string[] CapturePrefixes =
    [
        "Screenshot", "Screen Recording", "Screen Shot", "Capture d’écran", "Capture d'écran", "Enregistrement de l’écran",
        "Enregistrement de l'écran", "Captura de pantalla", "Grabación de pantalla", "Bildschirmfoto", "Bildschirmaufnahme"
    ];

    /// <summary>
    /// The file is a capture the shelf shows: a picture or a movie, and, in a folder that also holds other things (the
    /// Desktop, the home folder, Documents, Downloads, Pictures), named as a screenshot or a recording. One Notcho has on its
    /// latest captures always is.
    /// </summary>
    /// <param name="sharedFolder">The capture folder also holds other files (see <see cref="IsSharedFolder"/>).</param>
    public static bool IsCapture(string path, bool sharedFolder, IReadOnlySet<string> recent)
    {
        if (recent.Contains(path))
            return true;
        if (!Extensions.Contains(Path.GetExtension(path)))
            return false;
        var name = Path.GetFileName(path);
        return !name.StartsWith('.') && (!sharedFolder || CapturePrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// The capture folder is one of the person's everyday folders rather than one for captures: the home folder itself, or a
    /// folder of it that holds everything else too.
    /// </summary>
    public static bool IsSharedFolder(string folder, string home)
    {
        var trimmed = Path.TrimEndingDirectorySeparator(folder);
        var homeTrimmed = Path.TrimEndingDirectorySeparator(home);
        var comparison = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        if (String.Equals(trimmed, homeTrimmed, comparison))
            return true;
        return new[] { "Desktop", "Documents", "Downloads", "Pictures" }.Any(f => String.Equals(trimmed, Path.Combine(homeTrimmed, f), comparison));
    }

    /// <summary>
    /// The shelf's groups: the kept files first, then each day's, newest first, today and yesterday by the computer's own
    /// day (<paramref name="zone"/>). At most <see cref="MostShown"/> files, the kept ones among them first.
    /// </summary>
    public static IReadOnlyList<LandedGroup> Arrange(IEnumerable<LandedFile> files, IReadOnlySet<string> kept, DateTimeOffset now, TimeZoneInfo zone)
    {
        var all = files.DistinctBy(f => f.Path).OrderByDescending(f => f.At).ToList();
        var keptFiles = all.Where(f => kept.Contains(f.Path)).Take(MostShown).ToList();
        var rest = all.Where(f => !kept.Contains(f.Path)).Take(MostShown - keptFiles.Count).ToList();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var groups = new List<LandedGroup>();
        if (keptFiles.Count > 0)
            groups.Add(new LandedGroup(LandedDay.Kept, null, keptFiles));
        groups.AddRange(rest
            .GroupBy(f => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(f.At, zone).DateTime))
            .OrderByDescending(g => g.Key)
            .Select(g => new LandedGroup(Day(g.Key, today), g.Key, g.ToList())));
        return groups;
    }

    static LandedDay Day(DateOnly day, DateOnly today)
        => day >= today ? LandedDay.Today : day == today.AddDays(-1) ? LandedDay.Yesterday : LandedDay.Earlier;

    /// <summary>The kept list without the paths no longer on the shelf's files, so a file moved or deleted drops off.</summary>
    public static IReadOnlyList<string> Prune(IReadOnlyList<string> kept, IReadOnlySet<string> present) => kept.Where(present.Contains).ToList();
}

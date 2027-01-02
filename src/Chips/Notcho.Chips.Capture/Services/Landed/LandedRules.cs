using System.Globalization;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// A screenshot or recording on the Landed shelf, or a file that landed in Downloads (<paramref name="Downloaded"/>): where
/// it is, what it is, and when it was saved (UTC).
/// </summary>
public sealed record LandedFile(string Path, CaptureKind Kind, DateTimeOffset At, bool Downloaded = false)
{
    public string Name => System.IO.Path.GetFileName(this.Path);

    /// <summary>A picture or a movie, which has a thumbnail; a download of anything else shows its kind's symbol.</summary>
    public bool HasPicture => LandedRules.IsPictureOrMovie(this.Path);
}

/// <summary>What a key pressed on the Landed shelf does (<see cref="LandedRules.Key"/>).</summary>
public enum LandedKeyAction
{
    /// <summary>Not the shelf's key: it goes on as usual.</summary>
    None,
    /// <summary>The selection moved (the arrows, Home, End), or the words being found changed.</summary>
    Select,
    Open,
    /// <summary>The selected file shown big on the shelf, or put away again.</summary>
    Preview,
    Copy,
    /// <summary>The Trash, asked first as its button asks.</summary>
    Trash
}

/// <summary>A key's outcome: what to do, the file selected after it (by path), and the words being found.</summary>
public sealed record LandedKeyResult(LandedKeyAction Action, string? Selected, string Finding);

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

    /// <summary>How far back Downloads is looked at: what landed there in the last week.</summary>
    public static readonly TimeSpan DownloadsFor = TimeSpan.FromDays(7);

    /// <summary>The most files brought in from Downloads, the newest.</summary>
    public const int MostDownloads = 40;

    /// <summary>What a browser writes while a download is still coming: such a file hasn't landed yet.</summary>
    static readonly HashSet<string> Unfinished = new(StringComparer.OrdinalIgnoreCase) { ".crdownload", ".part", ".partial", ".download", ".opdownload", ".tmp" };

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

    /// <summary>A picture or a movie by its extension, as screenshots and recordings are saved.</summary>
    public static bool IsPictureOrMovie(string path) => Extensions.Contains(Path.GetExtension(path));

    /// <summary>
    /// A file in Downloads that has landed: finished (no browser's unfinished extension), not hidden, and saved within
    /// <see cref="DownloadsFor"/> of now.
    /// </summary>
    public static bool IsLandedDownload(string path, DateTimeOffset savedAt, DateTimeOffset now)
    {
        var name = Path.GetFileName(path);
        return name.Length > 0 && !name.StartsWith('.') && !Unfinished.Contains(Path.GetExtension(path)) && now - savedAt <= DownloadsFor;
    }

    /// <summary>The files whose names hold the words being found, in any case and with or without accents; all of them with no words.</summary>
    public static IEnumerable<LandedFile> Find(IEnumerable<LandedFile> files, string finding)
        => finding.Length == 0
            ? files
            : files.Where(f => CultureInfo.InvariantCulture.CompareInfo.IndexOf(f.Name, finding, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0);

    /// <summary>
    /// What a key does on the shelf, over the files shown in their order (<paramref name="shown"/>, already found by the
    /// words being found): Up and Down move the selection (the first when there's none), Home and End to either end; Return
    /// opens, Space shows it big (or, while finding, is part of the words), Primary+C copies and Primary+Backspace asks for
    /// the Trash; a letter or digit is added to the words being found and Backspace takes the last one off, the selection
    /// then going to the first file found (<see cref="LandedKeyResult.Selected"/> null). Escape isn't the shelf's: it folds
    /// the side away. Anything else isn't the shelf's either.
    /// </summary>
    public static LandedKeyResult Key(string name, IReadOnlyList<LandedFile> shown, string? selected, string finding)
    {
        var index = shown.ToList().FindIndex(f => f.Path == selected);
        var current = index >= 0 ? shown[index].Path : null;
        string? At(int i) => shown.Count == 0 ? null : shown[Math.Clamp(i, 0, shown.Count - 1)].Path;
        switch (name)
        {
            case "Down":
                return new(LandedKeyAction.Select, At(index < 0 ? 0 : index + 1), finding);
            case "Up":
                return new(LandedKeyAction.Select, At(index < 0 ? 0 : index - 1), finding);
            case "Home":
                return new(LandedKeyAction.Select, At(0), finding);
            case "End":
                return new(LandedKeyAction.Select, At(shown.Count - 1), finding);
            case "Return":
                return new(current == null ? LandedKeyAction.None : LandedKeyAction.Open, current, finding);
            case "Primary+c":
                return new(current == null ? LandedKeyAction.None : LandedKeyAction.Copy, current, finding);
            case "Primary+Backspace":
                return new(current == null ? LandedKeyAction.None : LandedKeyAction.Trash, current, finding);
            case "Space" when finding.Length == 0:
                return new(current == null ? LandedKeyAction.None : LandedKeyAction.Preview, current, finding);
            case "Space":
                return new(LandedKeyAction.Select, null, finding + " ");
            case "Backspace" when finding.Length > 0:
                return new(LandedKeyAction.Select, null, finding[..^1]);
        }
        // A letter, a digit or a name's punctuation typed alone (no modifier named before it): the words being found grow.
        var typed = name.Length == 1 && (Char.IsLetterOrDigit(name[0]) || name is "." or "-" or "_");
        return typed ? new(LandedKeyAction.Select, null, finding + name) : new(LandedKeyAction.None, current, finding);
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

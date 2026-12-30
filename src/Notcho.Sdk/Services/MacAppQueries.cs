using System.Globalization;

namespace Notcho.Services;

/// <summary>When an app was last opened and how big it is, as Spotlight keeps them, for the Apps list.</summary>
public sealed record SpotlightAppInfo(DateTimeOffset? LastUsed, long Bytes);

/// <summary>
/// What the Mac's head reads from Spotlight's tools for the Apps part of the Clean tab, as text: <c>mdls</c>'s values for
/// many apps at once, and <c>mdfind</c>'s list of every bundle identifier it knows. Plain parsing, tested here, so the head
/// only runs the tools.
/// </summary>
public static class MacAppQueries
{
    /// <summary>
    /// The attributes asked of <c>mdls</c>, in the order it writes them (by name, whatever order they're asked in): when
    /// the app was last opened, and the room it takes on the disk.
    /// </summary>
    public static readonly string[] MdlsNames = ["kMDItemLastUsedDate", "kMDItemPhysicalSize"];

    /// <summary>
    /// <c>mdls -raw</c>'s output for <paramref name="files"/> apps: each app's values in turn, separated by NUL, <c>(null)</c>
    /// where Spotlight has none. Null when it doesn't add up, so nothing is taken for the wrong app.
    /// </summary>
    public static IReadOnlyList<SpotlightAppInfo>? ParseMdls(string output, int files)
    {
        var values = output.Split('\0');
        // The last value has no NUL after it; a newline may be.
        if (values.Length != files * MdlsNames.Length)
            return null;
        var infos = new List<SpotlightAppInfo>(files);
        for (var i = 0; i < files; i++)
            infos.Add(new SpotlightAppInfo(Date(values[i * 2]), Size(values[i * 2 + 1])));
        return infos;
    }

    /// <summary>
    /// <c>mdfind -0 -attr kMDItemCFBundleIdentifier</c>'s output: a path, then <c>kMDItemCFBundleIdentifier = &lt;id&gt;</c>, for
    /// each bundle, separated by NUL. Every identifier, as the system writes them.
    /// </summary>
    public static IReadOnlySet<string> ParseBundleIds(string output)
    {
        const string marker = "kMDItemCFBundleIdentifier = ";
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in output.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var at = entry.LastIndexOf(marker, StringComparison.Ordinal);
            var id = at < 0 ? "" : entry[(at + marker.Length)..].Trim().Trim('"');
            if (id.Length > 0 && id != "(null)")
                ids.Add(id);
        }
        return ids;
    }

    /// <summary>A date as <c>mdls</c> writes it, <c>2026-12-29 17:56:19 +0000</c>; null for <c>(null)</c>.</summary>
    static DateTimeOffset? Date(string text)
    {
        var trimmed = text.Trim();
        // +0000 as +00:00, which is how .NET reads an offset.
        var colon = trimmed.Length > 5 && trimmed[^5] is '+' or '-' ? trimmed[..^2] + ":" + trimmed[^2..] : trimmed;
        return DateTimeOffset.TryParseExact(colon, "yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ? at : null;
    }

    static long Size(string text) => Int64.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var bytes) && bytes > 0 ? bytes : -1;
}

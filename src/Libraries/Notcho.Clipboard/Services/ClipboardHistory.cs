using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Notcho.Services;

/// <param name="Copied">When it was last copied (UTC), by anyone: picking it again counts.</param>
/// <param name="Text">What was copied. Empty for an image.</param>
/// <param name="Image">
/// For an image, its content hash: the name of its files in the clipboard's image folder (see
/// <see cref="ClipboardImageStore"/>). Null for text.
/// </param>
/// <param name="Width">An image's width in pixels.</param>
/// <param name="Height">An image's height in pixels.</param>
/// <param name="Bytes">The size of an image's PNG on disk, which counts against the history's disk budget.</param>
/// <param name="From">The name of the Notcho it was copied on, when it came from one it shares its clipboard with.</param>
public sealed record ClipboardItem(
    string Id,
    string Text,
    DateTimeOffset Copied,
    bool Pinned,
    string? Image = null,
    int Width = 0,
    int Height = 0,
    long Bytes = 0,
    string? From = null)
{
    [JsonIgnore]
    public bool IsImage => this.Image != null;
}

/// <summary>What a clipboard entry is, for how its card looks.</summary>
public enum ClipboardKind
{
    Text,
    /// <summary>A web address (or mail link) on its own.</summary>
    Link,
    /// <summary>A colour on its own: #RGB, #RRGGBB, #RRGGBBAA, rgb() or rgba().</summary>
    Colour,
    /// <summary>A file or folder path on its own.</summary>
    File,
    Image
}

/// <summary>What the Clipboard tab shows: everything, or one kind of entry.</summary>
public enum ClipboardFilter
{
    All,
    Images,
    Files,
    /// <summary>Everything that isn't an image or a file: text, links and colours.</summary>
    Text
}

/// <summary>
/// The clipboard history's rules that don't touch the screen or the disk: what falls off the end, and
/// what kind of thing an entry is. Kept apart from <see cref="ClipboardService"/> so they can be tested.
/// </summary>
public static partial class ClipboardHistory
{
    /// <summary>Unpinned entries kept; older ones fall off the end.</summary>
    public const int Limit = 50;

    /// <summary>Unpinned images kept, within <see cref="Limit"/>: each is a file on disk.</summary>
    public const int ImageLimit = 16;

    /// <summary>Disk the unpinned images may take together. The newest image is always kept.</summary>
    public const long ImageBudget = 160L * 1024 * 1024;

    /// <summary>A bigger copied image (as PNG) isn't kept at all.</summary>
    public const long MaxImageBytes = 40L * 1024 * 1024;

    /// <summary>
    /// The entries that no longer fit, oldest last: unpinned ones past <paramref name="limit"/>, and
    /// unpinned images past <paramref name="imageLimit"/> or once together they'd take more than
    /// <paramref name="imageBudget"/>. Pinned entries always stay.
    /// </summary>
    public static List<ClipboardItem> Overflow(IEnumerable<ClipboardItem> items, int limit = Limit, int imageLimit = ImageLimit, long imageBudget = ImageBudget)
    {
        var overflow = new List<ClipboardItem>();
        var kept = 0;
        var images = 0;
        long bytes = 0;
        foreach (var item in items.Where(i => !i.Pinned).OrderByDescending(i => i.Copied))
        {
            var fits = kept < limit && (!item.IsImage || (images < imageLimit && (images == 0 || bytes + item.Bytes <= imageBudget)));
            if (fits)
            {
                kept++;
                if (item.IsImage)
                {
                    images++;
                    bytes += item.Bytes;
                }
            }
            else
            {
                overflow.Add(item);
            }
        }
        return overflow;
    }

    /// <summary>
    /// The image files no longer needed once <paramref name="removed"/> have gone: those none of
    /// <paramref name="remaining"/> still shows.
    /// </summary>
    public static IEnumerable<string> Orphans(IEnumerable<ClipboardItem> removed, IEnumerable<ClipboardItem> remaining)
    {
        var used = remaining.Where(i => i.Image != null).Select(i => i.Image!).ToHashSet();
        return removed
            .Where(i => i.Image != null && !used.Contains(i.Image))
            .Select(i => i.Image!)
            .Distinct();
    }

    /// <summary>Whether <paramref name="item"/> shows under <paramref name="filter"/>.</summary>
    public static bool Matches(ClipboardItem item, ClipboardFilter filter) => filter switch
    {
        ClipboardFilter.Images => Kind(item) == ClipboardKind.Image,
        ClipboardFilter.Files => Kind(item) == ClipboardKind.File,
        ClipboardFilter.Text => Kind(item) is not (ClipboardKind.Image or ClipboardKind.File),
        _ => true
    };

    /// <summary>The entries that show under <paramref name="filter"/>, in the order given.</summary>
    public static List<ClipboardItem> Filter(IEnumerable<ClipboardItem> items, ClipboardFilter filter)
        => items.Where(i => Matches(i, filter)).ToList();

    public static ClipboardKind Kind(ClipboardItem item)
    {
        if (item.IsImage)
            return ClipboardKind.Image;

        var text = item.Text.Trim();
        if (text.Length == 0 || text.Length > 2048 || text.Contains('\n'))
            return ClipboardKind.Text;
        if (TryColour(text, out _))
            return ClipboardKind.Colour;
        if (IsLink(text))
            return ClipboardKind.Link;
        if (IsPath(text))
            return ClipboardKind.File;
        return ClipboardKind.Text;
    }

    /// <summary>A colour written on its own, as 0xRRGGBBAA.</summary>
    public static bool TryColour(string text, out uint rgba)
    {
        rgba = 0;
        var value = text.Trim();
        var hex = HexColour().Match(value);
        if (hex.Success)
        {
            var digits = hex.Groups[1].Value;
            // #RGB and #RGBA: each digit doubled.
            if (digits.Length is 3 or 4)
                digits = String.Concat(digits.Select(c => $"{c}{c}"));
            if (digits.Length == 6)
                digits += "FF";
            rgba = UInt32.Parse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return true;
        }

        var rgb = RgbColour().Match(value);
        if (!rgb.Success)
            return false;

        var channels = new[] { rgb.Groups[1].Value, rgb.Groups[2].Value, rgb.Groups[3].Value }
            .Select(c => Double.Parse(c, CultureInfo.InvariantCulture))
            .ToArray();
        if (channels.Any(c => c > 255))
            return false;
        var alpha = 1.0;
        if (rgb.Groups[4].Success)
        {
            var a = rgb.Groups[4].Value;
            alpha = a.EndsWith('%')
                ? Double.Parse(a[..^1], CultureInfo.InvariantCulture) / 100
                : Double.Parse(a, CultureInfo.InvariantCulture);
        }
        if (alpha is < 0 or > 1)
            return false;

        rgba = ((uint)Math.Round(channels[0]) << 24) | ((uint)Math.Round(channels[1]) << 16) | ((uint)Math.Round(channels[2]) << 8) | (uint)Math.Round(alpha * 255);
        return true;
    }

    /// <summary>A web address or mail link with nothing else around it.</summary>
    public static bool IsLink(string text)
    {
        var value = text.Trim();
        if (value.Contains(' '))
            return false;
        if (value.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
            value = "https://" + value;
        return Uri.TryCreate(value, UriKind.Absolute, out var uri)
            && uri.Scheme is "http" or "https" or "mailto" or "ftp"
            && (uri.Scheme == "mailto" || uri.Host.Length > 0);
    }

    /// <summary>
    /// The address split for a card: where it goes (the host, or a mail link's address) and the rest of
    /// it, without the scheme.
    /// </summary>
    public static (string Host, string Path) SplitLink(string text)
    {
        var value = text.Trim();
        var bare = value.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? "https://" + value : value;
        if (!Uri.TryCreate(bare, UriKind.Absolute, out var uri))
            return (value, "");
        if (uri.Scheme == "mailto")
            return (value["mailto:".Length..], "");

        var host = uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host;
        var rest = uri.PathAndQuery == "/" ? "" : Uri.UnescapeDataString(uri.PathAndQuery) + uri.Fragment;
        return (host, rest);
    }

    /// <summary>A Unix, home-relative, file:// or Windows path on a line of its own.</summary>
    public static bool IsPath(string text)
    {
        var value = text.Trim();
        if (value.Length < 2)
            return false;
        if (value.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
            return true;
        if (value.StartsWith("~/", StringComparison.Ordinal))
            return true;
        if (WindowsPath().IsMatch(value))
            return true;
        // "/" then a name, and more than one word joined by slashes rather than a sentence with one in it.
        return value[0] == '/' && !Char.IsWhiteSpace(value[1]) && value.Count(c => c == ' ') <= value.Count(c => c == '/') + 1;
    }

    /// <summary>The path split for a card: the file's name, and the folder it's in.</summary>
    public static (string Name, string Folder) SplitPath(string text)
    {
        var value = text.Trim();
        if (value.StartsWith("file://", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(value, UriKind.Absolute, out var uri))
            value = uri.LocalPath;
        var trimmed = value.TrimEnd('/', '\\');
        var cut = trimmed.LastIndexOfAny(['/', '\\']);
        return cut < 0 || cut == trimmed.Length - 1
            ? (trimmed, "")
            : (trimmed[(cut + 1)..], trimmed[..cut]);
    }

    /// <summary>
    /// Several lines of an entry, for a card: tabs as spaces, trailing spaces gone, runs of blank lines
    /// down to one, cut short after <paramref name="max"/> characters.
    /// </summary>
    public static string Snippet(string text, int max = 400)
    {
        var builder = new StringBuilder(Math.Min(text.Length, max + 1));
        var blank = false;
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Trim('\n').Split('\n');
        foreach (var raw in lines.Select(l => l.Replace('\t', ' ').TrimEnd()))
        {
            var isBlank = raw.Length == 0;
            if (!(isBlank && blank) && builder.Length < max)
            {
                if (builder.Length > 0)
                    builder.Append('\n');
                builder.Append(raw);
            }
            blank = isBlank;
        }

        var snippet = builder.ToString().Trim();
        return snippet.Length > max ? snippet[..max].TrimEnd() + "…" : snippet;
    }

    [GeneratedRegex("^#([0-9a-fA-F]{3}|[0-9a-fA-F]{4}|[0-9a-fA-F]{6}|[0-9a-fA-F]{8})$")]
    private static partial Regex HexColour();

    [GeneratedRegex(@"^rgba?\(\s*(\d{1,3}(?:\.\d+)?)\s*[,\s]\s*(\d{1,3}(?:\.\d+)?)\s*[,\s]\s*(\d{1,3}(?:\.\d+)?)\s*(?:[,/]\s*((?:\d+(?:\.\d+)?|\.\d+)%?)\s*)?\)$", RegexOptions.IgnoreCase)]
    private static partial Regex RgbColour();

    [GeneratedRegex(@"^(?:[A-Za-z]:\\|\\\\[^\\\s]+\\)")]
    private static partial Regex WindowsPath();
}

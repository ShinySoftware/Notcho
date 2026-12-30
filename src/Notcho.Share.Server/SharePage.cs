using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Notcho.Share.Server;

/// <summary>
/// The share's two pages in the visitor's language (the request's, chosen in <see cref="ShareServer"/>): each
/// <c>{{Key}}</c> in index.html and enter.html becomes that string from SharePage.resx, <c>{{Lang}}</c> the
/// language, and <c>{{Strings}}</c> every string as JSON, which the scripts read for the text they write.
/// </summary>
sealed partial class SharePage
{
    static readonly SharePageLocalized L = new(Strings.For<SharePage>());

    /// <summary>The page's words that say "folder", and what they say instead while a set of files is shared.</summary>
    static readonly Dictionary<string, string> ForASet = new(StringComparer.Ordinal)
    {
        ["SharedFolder"] = "SharedFiles",
        ["SharedWithCode"] = "SharedFilesWithCode",
        ["OpenFolder"] = "OpenFiles"
    };

    /// <summary>The page's words that say "folder", and what they say instead while the photo library is shared.</summary>
    static readonly Dictionary<string, string> ForPhotos = new(StringComparer.Ordinal)
    {
        ["SharedFolder"] = "SharedPhotos",
        ["SharedWithCode"] = "SharedPhotosWithCode",
        ["OpenFolder"] = "OpenFiles"
    };

    /// <param name="isSet">A set of files is shared rather than a folder: the page's words say so.</param>
    /// <param name="isPhotos">The photo library is shared rather than a folder: the page's words say so.</param>
    public static byte[] Render(ShareAsset template, bool isSet = false, bool isPhotos = false)
    {
        var instead = isPhotos ? ForPhotos : isSet ? ForASet : null;
        var strings = L.Localizer.GetAllStrings(includeParentCultures: true)
            .GroupBy(s => s.Name, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().Value, StringComparer.Ordinal);
        var html = Encoding.UTF8.GetString(template.Bytes);
        html = Placeholder().Replace(html, m => m.Groups[1].Value switch
        {
            "Lang" => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName,
            // Data, not script: the policy's script-src 'self' doesn't apply, and the writer escapes < and >.
            "Strings" => $"<script type=\"application/json\" id=\"strings\">{Json(strings)}</script>",
            var key => strings.TryGetValue(instead != null && instead.TryGetValue(key, out var other) ? other : key, out var value) ? WebUtility.HtmlEncode(value) : m.Value
        });
        return Encoding.UTF8.GetBytes(html);
    }

    static string Json(Dictionary<string, string> strings)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            foreach (var (key, value) in strings)
                writer.WriteString(key, value);
            writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    [GeneratedRegex(@"\{\{(\w+)\}\}")]
    private static partial Regex Placeholder();
}

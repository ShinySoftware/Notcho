using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Notcho.Services;

/// <summary>A file of the audience page, read once from the assembly.</summary>
sealed record AudienceAsset(byte[] Bytes, string ContentType);

/// <summary>
/// The audience page: one small page, its script and styles, the website's Lilita One and the nacho hat, embedded in the
/// chip (Audience/ in the project) so nothing is fetched from anywhere else and a crowd on a slow network loads little.
/// The page is written in the visitor's language: each <c>{{Key}}</c> in audience.html becomes that string from
/// AudiencePage.resx, <c>{{Lang}}</c> the language, and <c>{{Strings}}</c> every string as JSON for the script.
/// </summary>
sealed partial class AudiencePage
{
    static readonly Dictionary<string, AudienceAsset> Assets = new(StringComparer.Ordinal)
    {
        ["/a/audience.js"] = Load("audience.js", "text/javascript; charset=utf-8"),
        ["/a/audience.css"] = Load("audience.css", "text/css; charset=utf-8"),
        ["/a/lilita.woff2"] = Load("LilitaOne.woff2", "font/woff2"),
        ["/a/hat.svg"] = Load("hat.svg", "image/svg+xml"),
        ["/favicon.ico"] = Load("hat.svg", "image/svg+xml")
    };

    static readonly AudienceAsset Template = Load("audience.html", "text/html; charset=utf-8");

    readonly AudiencePageLocalized l;

    public AudiencePage(AudiencePageLocalized l) => this.l = l;

    /// <summary>One of the page's own files by its path, or null.</summary>
    public static AudienceAsset? Find(string path) => Assets.GetValueOrDefault(path);

    /// <summary>The page in the current UI language (the visitor's, for the length of a request).</summary>
    public byte[] Render()
    {
        var strings = this.l.Localizer.GetAllStrings(includeParentCultures: true)
            .GroupBy(s => s.Name, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First().Value, StringComparer.Ordinal);
        var html = Encoding.UTF8.GetString(Template.Bytes);
        html = Placeholder().Replace(html, m => m.Groups[1].Value switch
        {
            "Lang" => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName,
            // Data, not script: the policy's script-src 'self' doesn't apply, and the writer escapes < and >.
            "Strings" => $"<script type=\"application/json\" id=\"strings\">{Json(strings)}</script>",
            var key => strings.TryGetValue(key, out var value) ? WebUtility.HtmlEncode(value) : m.Value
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

    static AudienceAsset Load(string name, string contentType)
    {
        using var stream = typeof(AudiencePage).Assembly.GetManifestResourceStream($"Notcho.Audience.{name}")
            ?? throw new InvalidOperationException($"The audience page's {name} isn't in the build.");
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return new AudienceAsset(memory.ToArray(), contentType);
    }

    [GeneratedRegex(@"\{\{(\w+)\}\}")]
    private static partial Regex Placeholder();
}

using System.Text.Json;
using System.Text.RegularExpressions;

namespace Notcho.Share.Viewer;

/// <summary>
/// The viewer's words: the share page's strings (SharePage.resx, in English, French and Spanish), which the server
/// puts in the viewer's page in the visitor's language, as it does for the folder page. So the viewer has no string
/// table of its own, and its language is the one the list was shown in.
/// </summary>
sealed partial class ViewerText
{
    readonly Dictionary<string, string> strings;

    ViewerText(Dictionary<string, string> strings) => this.strings = strings;

    /// <summary>Read from the page's JSON; a page without it (or broken) shows each string's key.</summary>
    public static ViewerText From(string? json)
    {
        Dictionary<string, string>? read = null;
        try
        {
            read = JsonSerializer.Deserialize(json ?? "{}", ViewerJson.Default.DictionaryStringString);
        }
        catch (JsonException)
        {
        }
        return new ViewerText(read ?? new Dictionary<string, string>(StringComparer.Ordinal));
    }

    /// <summary>The string, with <c>{0}</c>, <c>{1}</c> filled in.</summary>
    public string this[string key, params object[] values]
    {
        get
        {
            var text = this.strings.GetValueOrDefault(key, key);
            return values.Length == 0 ? text : Placeholder().Replace(text, m =>
            {
                var index = Int32.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                return index < values.Length ? Convert.ToString(values[index], System.Globalization.CultureInfo.CurrentCulture) ?? "" : m.Value;
            });
        }
    }

    [GeneratedRegex(@"\{(\d+)\}")]
    private static partial Regex Placeholder();
}

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Shiny.Net.HttpServer.CalDav;

namespace Notcho.Services;

/// <summary>
/// Writing and reading the line-based text vCard and iCalendar share (RFC 6350, RFC 5545): escaping, folding, structured
/// values split on their semicolons, and the names and ETags objects go by.
/// </summary>
public static class DavText
{
    /// <summary>One property line, its value escaped as text, folded at 75 octets.</summary>
    public static void Line(StringBuilder text, string name, string? value, string? parameters = null)
    {
        if (String.IsNullOrEmpty(value))
            return;
        Raw(text, name, Escape(value), parameters);
    }

    /// <summary>One property line whose value is already in its wire form (a date, a structured value, base64).</summary>
    public static void Raw(StringBuilder text, string name, string value, string? parameters = null)
    {
        var line = parameters == null ? $"{name}:{value}" : $"{name};{parameters}:{value}";
        Fold(text, line);
    }

    /// <summary>A structured value (N, ADR, ORG): each part escaped, joined with semicolons.</summary>
    public static string Structured(params string?[] parts) => String.Join(";", parts.Select(p => Escape(p ?? "")));

    /// <summary>Backslash, semicolon, comma and line breaks escaped, as text values have them.</summary>
    public static string Escape(string value) => value
        .Replace("\\", "\\\\")
        .Replace(";", "\\;")
        .Replace(",", "\\,")
        .Replace("\r\n", "\\n")
        .Replace("\n", "\\n")
        .Replace("\r", "\\n");

    /// <summary>A structured value's parts, split on the semicolons that aren't escaped, each unescaped.</summary>
    public static IReadOnlyList<string> Parts(string? raw)
    {
        var parts = new List<string>();
        if (raw == null)
            return parts;
        var current = new StringBuilder();
        for (var i = 0; i < raw.Length; i++)
        {
            var c = raw[i];
            if (c == '\\' && i + 1 < raw.Length)
            {
                current.Append(c).Append(raw[++i]);
            }
            else if (c == ';')
            {
                parts.Add(ContentProperty.UnescapeText(current.ToString()));
                current.Clear();
            }
            else
            {
                current.Append(c);
            }
        }
        parts.Add(ContentProperty.UnescapeText(current.ToString()));
        return parts;
    }

    /// <summary>Part <paramref name="index"/> of a structured value, or null when it's missing or empty.</summary>
    public static string? Part(IReadOnlyList<string> parts, int index) => index < parts.Count && parts[index].Length > 0 ? parts[index] : null;

    /// <summary>Lines longer than 75 octets go on in continuation lines that start with a space, never splitting a character.</summary>
    static void Fold(StringBuilder text, string line)
    {
        var octets = 0;
        var limit = 75;
        foreach (var rune in line.EnumerateRunes())
        {
            var size = rune.Utf8SequenceLength;
            if (octets + size > limit)
            {
                text.Append("\r\n ");
                octets = 1;
                limit = 75;
            }
            text.Append(rune.ToString());
            octets += size;
        }
        text.Append("\r\n");
    }

    /// <summary>The TYPE parameter's values, in upper case, from however they were sent (TYPE=A,B or TYPE=A;TYPE=B).</summary>
    public static HashSet<string> Types(ContentProperty property)
    {
        var types = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var parameter in property.Parameters.Where(p => String.Equals(p.Name, "TYPE", StringComparison.OrdinalIgnoreCase)))
        {
            foreach (var value in parameter.Values.SelectMany(v => v.Split(',')))
                types.Add(value.Trim());
        }
        return types;
    }

    /// <summary>A quoted, strong ETag for the text: it changes whenever the text does.</summary>
    public static string ETag(string text) => "\"" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..32].ToLowerInvariant() + "\"";

    /// <summary>
    /// The path segment an object goes by: the device's id made safe for a URL (ids carry colons, slashes and bars), then the
    /// extension. The same id always gives the same name.
    /// </summary>
    public static string NameFor(string id, string extension)
        => Convert.ToBase64String(Encoding.UTF8.GetBytes(id)).TrimEnd('=').Replace('+', '-').Replace('/', '_') + extension;

    /// <summary>The device id back out of a name <see cref="NameFor"/> made; null for a name it didn't make.</summary>
    public static string? IdFrom(string name, string extension)
    {
        if (!name.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            return null;
        var b64 = name[..^extension.Length].Replace('-', '+').Replace('_', '/');
        b64 = b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '=');
        try
        {
            return Encoding.UTF8.GetString(Convert.FromBase64String(b64));
        }
        catch (FormatException)
        {
            return null;
        }
    }

    public static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}

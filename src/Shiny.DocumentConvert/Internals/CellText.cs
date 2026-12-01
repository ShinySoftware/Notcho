using System.Globalization;

namespace Shiny.DocumentConvert.Internals;

static class CellText
{
    static readonly string[] DateFormats = ["yyyy-MM-dd", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ssZ", "yyyy-MM-ddTHH:mm:ss.fffZ", "yyyy-MM-ddTHH:mm"];


    /// <summary>
    /// Typed value for numeric / boolean / ISO date text. Leaves anything ambiguous (leading zeros, phone numbers...) as text.
    /// </summary>
    public static object? Detect(string text)
    {
        var t = text.Trim();
        if (t.Length == 0 || t.Length != text.Length)
            return null;

        if (t.Equals("true", StringComparison.OrdinalIgnoreCase))
            return true;
        if (t.Equals("false", StringComparison.OrdinalIgnoreCase))
            return false;

        // "007" or "+1 555" are identifiers, not numbers
        var leadingZero = t.Length > 1 && t[0] == '0' && t[1] != '.';
        if (!leadingZero && t[0] != '+' && double.TryParse(t, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out var number))
            return number;

        if (t.Length >= 10 && t[4] == '-' && DateTime.TryParseExact(t, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var date))
            return date;

        return null;
    }


    public static string Format(object value) => value switch
    {
        double d => d.ToString("R", CultureInfo.InvariantCulture),
        float f => f.ToString("R", CultureInfo.InvariantCulture),
        decimal m => m.ToString(CultureInfo.InvariantCulture),
        bool b => b ? "TRUE" : "FALSE",
        DateTime dt => dt.TimeOfDay == TimeSpan.Zero
            ? dt.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : dt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        IFormattable fmt => fmt.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? ""
    };
}

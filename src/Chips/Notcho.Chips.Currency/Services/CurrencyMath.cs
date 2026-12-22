using System.Globalization;

namespace Notcho.Services;

/// <summary>
/// The amount as typed on the tab's keys, kept as text so "12." and "0.50" show as typed. Digits, a point, ⌫ and AC; at
/// most twelve digits before the point and four after it.
/// </summary>
public static class AmountInput
{
    const int MostWhole = 12;
    const int MostDecimals = 4;

    /// <summary>The text after <paramref name="key"/> is pressed on <paramref name="text"/>.</summary>
    public static string Press(string text, string key)
    {
        var point = text.IndexOf('.');
        var whole = point < 0 ? text.Length : point;
        var decimals = point < 0 ? 0 : text.Length - point - 1;
        return key switch
        {
            "AC" => "0",
            "⌫" => text.Length <= 1 ? "0" : text[..^1],
            "." => point < 0 ? text + "." : text,
            "00" when text == "0" => text,
            "00" => point < 0 ? (whole + 2 <= MostWhole ? text + "00" : text) : decimals + 2 <= MostDecimals ? text + "00" : text,
            [var digit] when Char.IsAsciiDigit(digit) && text == "0" => key,
            [var digit] when Char.IsAsciiDigit(digit) => point < 0 ? (whole < MostWhole ? text + key : text) : decimals < MostDecimals ? text + key : text,
            _ => text
        };
    }

    /// <summary>The number the text says; 0 when it says none.</summary>
    public static double Value(string text)
        => Double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) ? value : 0;

    /// <summary>The text as the person's language writes it: thousands grouped, its own decimal mark, a trailing point kept.</summary>
    public static string Show(string text, CultureInfo culture)
    {
        var point = text.IndexOf('.');
        var whole = point < 0 ? text : text[..point];
        var shown = (Int64.TryParse(whole, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : 0).ToString("N0", culture);
        return point < 0 ? shown : shown + culture.NumberFormat.NumberDecimalSeparator + text[(point + 1)..];
    }
}

/// <summary>How amounts and rates are written on the tab.</summary>
public static class CurrencyFormat
{
    /// <summary>An amount in a currency, to its usual decimals: "1,234.50", "16,172" for yen.</summary>
    public static string Money(double amount, int decimals, CultureInfo culture) => amount.ToString("N" + decimals, culture);

    /// <summary>
    /// A rate, to as many decimals as tell it apart from the next: two from a hundred up, four from one, and enough under
    /// one to show four figures that aren't zero's ("0.006183").
    /// </summary>
    public static string Rate(double rate, CultureInfo culture) => rate.ToString("N" + RateDecimals(rate), culture);

    public static int RateDecimals(double rate) => rate switch
    {
        >= 100 => 2,
        >= 1 => 4,
        <= 0 => 4,
        _ => Math.Min(8, (int)Math.Floor(-Math.Log10(rate)) + 4)
    };

    /// <summary>
    /// A day short, in the language's own order: its long date with the day's and month's names shortened, "Fri, Dec 19,
    /// 2025", "ven. 19 déc. 2025".
    /// </summary>
    public static string Day(DateOnly day, CultureInfo culture)
    {
        var pattern = culture.DateTimeFormat.LongDatePattern.Replace("dddd", "ddd").Replace("MMMM", "MMM");
        return day.ToString(pattern, culture);
    }

    /// <summary>A change as a signed percentage: "+0.42%", "−1.20%".</summary>
    public static string Change(double percent, CultureInfo culture)
        => (percent >= 0 ? "+" : "−") + Math.Abs(percent).ToString("0.00", culture) + "%";
}

using System.Globalization;

namespace Notcho.Services;

/// <summary>A currency the tab offers: its ISO code, how many decimals its amounts show, and whether the ECB publishes it.</summary>
/// <param name="Ecb">The European Central Bank's reference rates have it, so the fallback can answer for it.</param>
public sealed record CurrencyCode(string Code, int Decimals, bool Ecb)
{
    /// <summary>The currency's name in the language Notcho speaks, "US dollar" for USD.</summary>
    public string Name => CurrencyCodes.NameOf(this.Code);
}

/// <summary>
/// The currencies the tab converts between: the world's most traded, and every one the ECB publishes, so the fallback
/// covers most of them. Their names are <c>CurrencyNames</c>'s strings, keyed by code, in every language.
/// </summary>
public static class CurrencyCodes
{
    static readonly Microsoft.Extensions.Localization.IStringLocalizer<CurrencyNames> Names = Strings.For<CurrencyNames>();

    /// <summary>Every currency offered, the most used first, as the picker lists them.</summary>
    public static readonly IReadOnlyList<CurrencyCode> All =
    [
        new("USD", 2, true), new("EUR", 2, true), new("GBP", 2, true), new("JPY", 0, true), new("CAD", 2, true),
        new("AUD", 2, true), new("CHF", 2, true), new("CNY", 2, true), new("HKD", 2, true), new("NZD", 2, true),
        new("SEK", 2, true), new("NOK", 2, true), new("DKK", 2, true), new("SGD", 2, true), new("KRW", 0, true),
        new("INR", 2, true), new("MXN", 2, true), new("BRL", 2, true), new("ZAR", 2, true), new("TRY", 2, true),
        new("PLN", 2, true), new("CZK", 2, true), new("HUF", 2, true), new("RON", 2, true), new("ISK", 0, true),
        new("ILS", 2, true), new("IDR", 0, true), new("MYR", 2, true), new("PHP", 2, true), new("THB", 2, true),
        new("TWD", 2, false), new("VND", 0, false), new("AED", 2, false), new("SAR", 2, false), new("QAR", 2, false),
        new("EGP", 2, false), new("NGN", 2, false), new("KES", 2, false), new("PKR", 2, false), new("ARS", 2, false),
        new("CLP", 0, false), new("COP", 0, false)
    ];

    static readonly Dictionary<string, CurrencyCode> ByCode = All.ToDictionary(c => c.Code, StringComparer.OrdinalIgnoreCase);

    /// <summary>The currency with this code; null when it isn't one the tab offers.</summary>
    public static CurrencyCode? Find(string? code) => code != null && ByCode.TryGetValue(code, out var found) ? found : null;

    /// <summary>The name of a currency by its code, or the code itself when there's no name for it.</summary>
    public static string NameOf(string code)
    {
        var name = Names[code];
        return name.ResourceNotFound ? code : name.Value;
    }

    /// <summary>
    /// The currency of the computer's region, when it's one the tab offers; else the US dollar. What the tab converts from
    /// until another is picked.
    /// </summary>
    public static string Home()
    {
        try
        {
            return Find(RegionInfo.CurrentRegion.ISOCurrencySymbol)?.Code ?? "USD";
        }
        catch (ArgumentException)
        {
            return "USD";
        }
    }

    /// <summary>The currencies listed until some are picked: the most traded, less the one converted from.</summary>
    public static IReadOnlyList<string> Defaults(string from)
        => new[] { "USD", "EUR", "GBP", "JPY", "CAD", "AUD" }.Where(c => c != from).Take(5).ToArray();
}

/// <summary>The type the currencies' names are looked up by: <c>CurrencyNames.resx</c>, one key per ISO code.</summary>
public sealed class CurrencyNames;

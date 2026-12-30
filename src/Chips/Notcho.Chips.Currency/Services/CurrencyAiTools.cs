using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;
using Notcho.Chips;
using Notcho.Views;

namespace Notcho.Services;

/// <summary>
/// The Assistant's currency tool, which only reads: an amount converted at the rate now, or at a past day's close, through
/// <see cref="CurrencyRates"/> (Yahoo Finance, then the ECB's reference rates), as the Currency tab converts. It fetches
/// as it's asked, tab or no tab, and changes nothing the tab shows.
/// </summary>
sealed class CurrencyAiTools(CurrencyRates rates, TimeProvider time, CurrencyAiToolsLocalized l) : IAiToolSource
{
    public string Id => "currency";
    public string Name => l.Name;
    public string Description => l.Description;
    public string Symbol => "dollarsign.circle";
    public Color Tint => Ui.Green;
    public bool IsAvailable => true;
    public bool HasWriteTools => false;

    public string? Instructions =>
        "Convert money with currency_convert rather than from rates you remember: it gives today's rate, or a past day's close. " +
        "Currencies are ISO codes (USD, EUR, JPY).";

    /// <summary>Its tools as Settings ▸ Assistant ▸ Tools lists them, each with a choice of its own.</summary>
    public IReadOnlyList<AiToolInfo> Describe() =>
    [
        new("currency_convert", l.CurrencyConvertTool, l.CurrencyConvertToolAbout, Writes: false)
    ];

    public IEnumerable<AITool> GetTools(bool write)
    {
        yield return new HandMadeTool("currency_convert",
            "Converts an amount from one currency to another at the rate now, or at the close of a past day.",
            """{"type":"object","properties":{"amount":{"type":"number"},"from":{"type":"string","description":"ISO code, such as USD"},"to":{"type":"string","description":"ISO code, such as EUR"},"date":{"type":"string","description":"yyyy-MM-dd, for a past day's rate; today's if not given"}},"required":["amount","from","to"]}""",
            (args, _) => this.ConvertAsync(ToolArgs.Number(args, "amount"), ToolArgs.Text(args, "from"), ToolArgs.Text(args, "to"), ToolArgs.Text(args, "date")));
    }

    async Task<string> ConvertAsync(double? amount, string? fromCode, string? toCode, string? date)
    {
        if (amount is not { } value || Double.IsNaN(value) || Double.IsInfinity(value))
            return "Give the amount as a number.";
        if (Code(fromCode) is not { } from || Code(toCode) is not { } to)
            return "Give both currencies as three-letter ISO codes, such as USD and EUR.";

        var today = DateOnly.FromDateTime(time.GetLocalNow().DateTime);
        DateOnly? day = null;
        if (date != null)
        {
            if (!DateOnly.TryParseExact(date.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
                return "Give the date as yyyy-MM-dd.";
            day = parsed < today ? parsed : null;
        }

        var quote = from == to
            ? new RateQuote(1, null, day, RateSource.Yahoo, time.GetUtcNow().UtcDateTime)
            : day is { } past ? await rates.OnAsync(from, to, past).ConfigureAwait(false) : await rates.LiveAsync(from, to).ConfigureAwait(false);
        return quote == null ? $"No rate from {from} to {to} could be found." : Answer(value, from, to, quote);
    }

    /// <summary>A currency's code as the rates are asked for it, upper case; null when it isn't three letters.</summary>
    internal static string? Code(string? text)
    {
        var code = text?.Trim().ToUpperInvariant();
        return code is { Length: 3 } && code.All(Char.IsAsciiLetterUpper) ? code : null;
    }

    /// <summary>What the model is given: the amount, the rate and what it comes to, to the currency's own decimals.</summary>
    internal static string Answer(double amount, string from, string to, RateQuote quote)
    {
        var decimals = CurrencyCodes.Find(to)?.Decimals ?? 2;
        var answer = new JsonObject
        {
            ["amount"] = amount,
            ["from"] = from,
            ["to"] = to,
            ["rate"] = Math.Round(quote.Rate, CurrencyFormat.RateDecimals(quote.Rate) + 2),
            ["converted"] = Math.Round(amount * quote.Rate, decimals),
            ["source"] = quote.Source == RateSource.Ecb ? "European Central Bank reference rate" : "Yahoo Finance"
        };
        if (quote.Day is { } day)
            answer["rate_of"] = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        else
            answer["live"] = true;
        if (quote.ChangePercent is { } change)
            answer["rate_change_today_percent"] = Math.Round(change, 2);
        return answer.ToJsonString();
    }
}

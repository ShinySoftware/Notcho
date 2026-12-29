using System.Globalization;
using Shiny.AiConversation;

namespace Notcho.Services;

/// <summary>What one service was used for in one month on this computer: the tokens each way and the replies.</summary>
/// <param name="Month">The month, as <c>yyyy-MM</c> on this computer's clock.</param>
/// <param name="ProviderId">The service, by its <see cref="AiProvider.Id"/>.</param>
/// <param name="Cached">Of the tokens in, those the service read from its cache (often billed for less).</param>
public sealed record AssistantUsageEntry(string Month, string ProviderId, long Input, long Output, long Cached, int Replies);

/// <summary>A service's price as the person typed it: what a million tokens cost each way, in whatever currency it bills in.</summary>
public sealed record AssistantPrice(decimal Input, decimal Output);

/// <summary>
/// The arithmetic of what the Assistant costs, with nothing to show, store or ask a clock, so it's tested: a turn's tokens
/// added to its month and service, a month's totals, the person's own price per service (stored as <c>id|in|out</c>), the
/// estimate from it, and the numbers written short. An estimate is only ever made from a price the person typed: Notcho
/// keeps no price list of its own, which would go out of date unseen.
/// </summary>
public static class AssistantCosts
{
    /// <summary>How many months of totals are kept, this one included.</summary>
    public const int MonthsKept = 13;

    const decimal Million = 1_000_000m;

    /// <summary>The month a moment falls in, on the clock it's given in.</summary>
    public static string MonthOf(DateTimeOffset when) => when.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    /// <summary>
    /// The totals with one turn's usage added to its month and service, and months older than <see cref="MonthsKept"/>
    /// dropped. A turn that reported nothing changes nothing.
    /// </summary>
    public static IReadOnlyList<AssistantUsageEntry> Add(IReadOnlyList<AssistantUsageEntry> totals, DateTimeOffset when, string providerId, UsageSnapshot usage)
    {
        var input = usage.InputTokens ?? 0;
        var output = usage.OutputTokens ?? 0;
        if (input == 0 && output == 0)
            return totals;
        var month = MonthOf(when);
        var oldest = MonthOf(new DateTimeOffset(when.Year, when.Month, 1, 0, 0, 0, when.Offset).AddMonths(1 - MonthsKept));
        var kept = totals.Where(t => String.CompareOrdinal(t.Month, oldest) >= 0).ToList();
        var index = kept.FindIndex(t => t.Month == month && t.ProviderId == providerId);
        var before = index >= 0 ? kept[index] : new AssistantUsageEntry(month, providerId, 0, 0, 0, 0);
        var after = before with
        {
            Input = before.Input + input,
            Output = before.Output + output,
            Cached = before.Cached + (usage.CachedInputTokens ?? 0),
            Replies = before.Replies + 1
        };
        if (index >= 0)
            kept[index] = after;
        else
            kept.Add(after);
        return kept;
    }

    /// <summary>A month's totals, a line per service, the busiest first.</summary>
    public static IReadOnlyList<AssistantUsageEntry> Month(IEnumerable<AssistantUsageEntry> totals, string month)
        => totals.Where(t => t.Month == month).OrderByDescending(t => t.Input + t.Output).ToList();

    /// <summary>
    /// The estimated cost of <paramref name="input"/> and <paramref name="output"/> tokens at a price per million; null
    /// without a price, so nothing is guessed.
    /// </summary>
    public static decimal? Estimate(long input, long output, AssistantPrice? price)
        => price == null ? null : (input * price.Input + output * price.Output) / Million;

    /// <summary>
    /// Whether a kind of service can be given a price: not the ones running on this computer, which no one bills for. A
    /// custom service can, as only the person knows what it charges.
    /// </summary>
    public static bool TakesPrice(AiProviderKind kind) => kind is not (AiProviderKind.Ollama or AiProviderKind.LmStudio or AiProviderKind.OnDevice);

    /// <summary>
    /// A price per million typed: a number at least 0, written the person's way or with a dot, a currency sign or spaces
    /// round it allowed; null for nothing or anything else.
    /// </summary>
    public static decimal? ParsePrice(string? typed, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        var text = new string((typed ?? "").Where(c => Char.IsDigit(c) || c is '.' or ',' or '-').ToArray());
        if (text.Length == 0)
            return null;
        // A decimal sign alone, never a thousands one: a price per million is small, and "3,5" is three and a half
        // whichever way the person writes numbers.
        const NumberStyles style = NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign;
        var read = Decimal.TryParse(text, style, culture, out var value)
            || Decimal.TryParse(text.Replace(',', '.'), style, CultureInfo.InvariantCulture, out value);
        return read && value >= 0 ? value : null;
    }

    /// <summary>A price as it's put back in its box: the person's way of writing a number, no more places than it needs.</summary>
    public static string FormatPrice(decimal price, CultureInfo? culture = null) => price.ToString("0.######", culture ?? CultureInfo.CurrentCulture);

    /// <summary>A service's price from the stored lines (<c>id|in|out</c>, written the invariant way); null when it has none.</summary>
    public static AssistantPrice? PriceOf(IEnumerable<string> lines, string providerId)
    {
        var parts = lines.Select(l => l.Split('|')).FirstOrDefault(p => p.Length == 3 && p[0] == providerId);
        if (parts == null)
            return null;
        var input = ParsePrice(parts[1], CultureInfo.InvariantCulture);
        var output = ParsePrice(parts[2], CultureInfo.InvariantCulture);
        return input == null || output == null ? null : new AssistantPrice(input.Value, output.Value);
    }

    /// <summary>The stored lines with a service's price set, or taken away with null.</summary>
    public static IReadOnlyList<string> WithPrice(IEnumerable<string> lines, string providerId, AssistantPrice? price)
    {
        var others = lines.Where(l => l.Split('|')[0] != providerId).ToList();
        if (price == null)
            return others;
        var invariant = CultureInfo.InvariantCulture;
        return [.. others, $"{providerId}|{price.Input.ToString(invariant)}|{price.Output.ToString(invariant)}"];
    }

    /// <summary>A count of tokens written short: 950, 12.3k, 4.5M (the person's decimal sign).</summary>
    public static string Tokens(long tokens, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        return tokens switch
        {
            < 1_000 => tokens.ToString(culture),
            < 100_000 => (tokens / 1_000d).ToString("0.#", culture) + "k",
            < 1_000_000 => (tokens / 1_000d).ToString("0", culture) + "k",
            < 100_000_000 => (tokens / 1_000_000d).ToString("0.#", culture) + "M",
            _ => (tokens / 1_000_000d).ToString("0", culture) + "M"
        };
    }

    /// <summary>An estimate written for reading: two places, or "&lt; 0.01" for a little more than nothing.</summary>
    public static string Cost(decimal cost, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        if (cost > 0 && cost < 0.01m)
            return "< " + 0.01m.ToString("0.00", culture);
        return cost.ToString("#,0.00", culture);
    }
}

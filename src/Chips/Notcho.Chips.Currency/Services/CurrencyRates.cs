using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Shiny;

namespace Notcho.Services;

/// <summary>Where a rate came from, said under the tab's list.</summary>
public enum RateSource { Yahoo, Ecb }

/// <summary>How far back the chart goes. Stored by name: never renamed.</summary>
public enum ChartRange { Day, Week, Month, Year, FiveYears, All }

/// <summary>
/// One unit of a currency in another: now (with the last close, for the day's change), or on a past day, the close of
/// the last trading day on or before it.
/// </summary>
/// <param name="Previous">The last close before this rate, for how it's moved today; null for a past day's rate.</param>
/// <param name="Day">The trading day the rate is from, for a past day; null for a live rate.</param>
public sealed record RateQuote(double Rate, double? Previous, DateOnly? Day, RateSource Source, DateTime FetchedUtc)
{
    /// <summary>How much it's moved since the last close, as a percentage; null when that isn't known.</summary>
    public double? ChangePercent => this.Previous is > 0 and var previous ? (this.Rate - previous) / previous * 100 : null;
}

/// <summary>A point on the chart: when, and one unit of the first currency in the second.</summary>
public readonly record struct RatePoint(DateTime Utc, double Rate);

/// <summary>A pair's rates over a <see cref="ChartRange"/>, oldest first.</summary>
public sealed record RateSeries(IReadOnlyList<RatePoint> Points, RateSource Source, DateTime FetchedUtc)
{
    public double First => this.Points[0].Rate;

    public double Last => this.Points[^1].Rate;

    public double High => this.Points.Max(p => p.Rate);

    public double Low => this.Points.Min(p => p.Rate);

    /// <summary>How much it moved over the range, as a percentage.</summary>
    public double ChangePercent => this.First > 0 ? (this.Last - this.First) / this.First * 100 : 0;
}

/// <summary>
/// The answers of the two places rates come from, read without the network so they can be tested: Yahoo Finance's chart
/// data (live, every pair, minute by minute while markets are open, back to 2003) and the European Central Bank's daily
/// reference rates through Frankfurter (its currencies only, back to 1999), the fallback.
/// </summary>
public static class RateAnswers
{
    /// <summary>The most points a chart draws: a longer series keeps every so many, and always its last.</summary>
    public const int MostPoints = 400;

    /// <summary>Yahoo's symbol for a pair: one unit of <paramref name="from"/> in <paramref name="to"/>, "EURUSD=X".</summary>
    public static string YahooSymbol(string from, string to) => $"{from}{to}=X";

    /// <summary>The range and interval Yahoo is asked for, for a chart over <paramref name="range"/>.</summary>
    public static string YahooRange(ChartRange range) => range switch
    {
        ChartRange.Day => "range=1d&interval=5m",
        ChartRange.Week => "range=5d&interval=30m",
        ChartRange.Month => "range=1mo&interval=1d",
        ChartRange.Year => "range=1y&interval=1d",
        ChartRange.FiveYears => "range=5y&interval=1wk",
        _ => "range=max&interval=1mo"
    };

    /// <summary>The first day of a chart over <paramref name="range"/> from the ECB, which has no rates within a day.</summary>
    public static DateOnly EcbStart(ChartRange range, DateOnly today) => range switch
    {
        ChartRange.Day or ChartRange.Week => today.AddDays(-7),
        ChartRange.Month => today.AddMonths(-1),
        ChartRange.Year => today.AddYears(-1),
        ChartRange.FiveYears => today.AddYears(-5),
        _ => new DateOnly(1999, 1, 4)
    };

    /// <summary>
    /// The trading day a Yahoo daily bar is for. Its timestamp is midnight in London, so 23:00 UTC the day before in summer
    /// and 00:00 UTC in winter: two hours on lands in the right day either way.
    /// </summary>
    public static DateOnly YahooDay(long unixSeconds) => DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeSeconds(unixSeconds).UtcDateTime.AddHours(2));

    /// <summary>A live rate from Yahoo's chart answer: the price now and the last close; null when it has none.</summary>
    public static RateQuote? YahooLive(string json, DateTime nowUtc)
    {
        var meta = Result(json)?["meta"];
        if (Num(meta?["regularMarketPrice"]) is not { } price || price <= 0)
            return null;
        var previous = Num(meta!["chartPreviousClose"]) ?? Num(meta["previousClose"]);
        return new RateQuote(price, previous, null, RateSource.Yahoo, nowUtc);
    }

    /// <summary>The close of the last trading day on or before <paramref name="day"/>, from Yahoo's daily bars around it.</summary>
    public static RateQuote? YahooOn(string json, DateOnly day, DateTime nowUtc)
    {
        var last = YahooPoints(json)
            .Select(p => (Day: YahooDay(new DateTimeOffset(p.Utc).ToUnixTimeSeconds()), p.Rate))
            .Where(p => p.Day <= day)
            .OrderBy(p => p.Day)
            .LastOrDefault();
        return last.Rate > 0 ? new RateQuote(last.Rate, null, last.Day, RateSource.Yahoo, nowUtc) : null;
    }

    /// <summary>A chart from Yahoo's answer, its empty bars left out; null when it has fewer than two points.</summary>
    public static RateSeries? YahooSeries(string json, DateTime nowUtc)
    {
        var points = Thin(YahooPoints(json));
        return points.Count >= 2 ? new RateSeries(points, RateSource.Yahoo, nowUtc) : null;
    }

    /// <summary>Every bar in Yahoo's answer with a close, oldest first.</summary>
    static List<RatePoint> YahooPoints(string json)
    {
        var result = Result(json);
        var times = result?["timestamp"] as JsonArray ?? [];
        var closes = result?["indicators"]?["quote"]?[0]?["close"] as JsonArray ?? [];
        return Enumerable.Range(0, Math.Min(times.Count, closes.Count))
            .Select(i => (Time: Num(times[i]), Rate: Num(closes[i])))
            .Where(p => p.Time != null && p.Rate is > 0)
            .Select(p => new RatePoint(DateTimeOffset.FromUnixTimeSeconds((long)p.Time!.Value).UtcDateTime, p.Rate!.Value))
            .ToList();
    }

    /// <summary>A rate from the ECB's answer for a day or the latest, with the day it's from; null when it hasn't the pair.</summary>
    public static RateQuote? EcbRate(string json, string to, bool live, DateTime nowUtc)
    {
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(json);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
        if (Num(root?["rates"]?[to]) is not { } rate || rate <= 0)
            return null;
        var day = DateOnly.TryParseExact(Str(root!["date"]), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : (DateOnly?)null;
        return new RateQuote(rate, null, live ? null : day, RateSource.Ecb, nowUtc);
    }

    /// <summary>A chart from the ECB's answer over a span of days, a point a day; null with fewer than two.</summary>
    public static RateSeries? EcbSeries(string json, string to, DateTime nowUtc)
    {
        JsonObject? rates;
        try
        {
            rates = JsonNode.Parse(json)?["rates"] as JsonObject;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
        var points = ((IEnumerable<KeyValuePair<string, JsonNode?>>?)rates ?? [])
            .Select(p => (Day: DateOnly.TryParseExact(p.Key, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : (DateOnly?)null, Rate: Num(p.Value?[to])))
            .Where(p => p.Day != null && p.Rate is > 0)
            .OrderBy(p => p.Day)
            .Select(p => new RatePoint(p.Day!.Value.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc), p.Rate!.Value))
            .ToList();
        var thinned = Thin(points);
        return thinned.Count >= 2 ? new RateSeries(thinned, RateSource.Ecb, nowUtc) : null;
    }

    /// <summary>At most <see cref="MostPoints"/>, evenly kept, the last always among them: a chart has no use for more.</summary>
    public static IReadOnlyList<RatePoint> Thin(IReadOnlyList<RatePoint> points)
    {
        if (points.Count <= MostPoints)
            return points;
        var step = (double)(points.Count - 1) / (MostPoints - 1);
        return Enumerable.Range(0, MostPoints).Select(i => points[(int)Math.Round(i * step)]).ToList();
    }

    static JsonNode? Result(string json)
    {
        try
        {
            return JsonNode.Parse(json)?["chart"]?["result"]?[0];
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    static string? Str(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var s) ? s : null;

    static double? Num(JsonNode? node) => node is JsonValue value && value.TryGetValue<double>(out var d) ? d : null;
}

/// <summary>
/// Fetches rates: from Yahoo Finance first, which needs no key and has every pair live; from the ECB's reference rates
/// (Frankfurter) when Yahoo won't answer and the ECB has both currencies. Null when neither could.
/// </summary>
[Singleton]
public sealed class CurrencyRates
{
    const string Yahoo = "https://query1.finance.yahoo.com/v8/finance/chart/";
    const string Ecb = "https://api.frankfurter.dev/v1/";

    readonly TimeProvider time;
    HttpClient? http;

    public CurrencyRates(TimeProvider time) => this.time = time;

    /// <summary>Makes the handler rates are asked through: the system's here, a made-up one in the tests.</summary>
    internal Func<HttpMessageHandler> Handler { get; init; } = () => new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All };

    HttpClient Http => LazyInitializer.EnsureInitialized(ref this.http, () =>
    {
        var client = new HttpClient(this.Handler()) { Timeout = TimeSpan.FromSeconds(15) };
        // Yahoo turns away requests that don't look like a browser.
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Notcho/1.0");
        return client;
    });

    DateTime UtcNow => this.time.GetUtcNow().UtcDateTime;

    DateOnly Today => DateOnly.FromDateTime(this.UtcNow);

    /// <summary>One unit of <paramref name="from"/> in <paramref name="to"/> now.</summary>
    public async Task<RateQuote?> LiveAsync(string from, string to)
    {
        var yahoo = await this.GetAsync($"{Yahoo}{RateAnswers.YahooSymbol(from, to)}?range=1d&interval=1d").ConfigureAwait(true);
        if (yahoo != null && RateAnswers.YahooLive(yahoo, this.UtcNow) is { } quote)
            return quote;
        if (!BothEcb(from, to))
            return null;
        var ecb = await this.GetAsync($"{Ecb}latest?base={from}&symbols={to}").ConfigureAwait(true);
        return ecb == null ? null : RateAnswers.EcbRate(ecb, to, live: true, this.UtcNow);
    }

    /// <summary>One unit of <paramref name="from"/> in <paramref name="to"/> at the close of <paramref name="day"/>, or the last trading day before it.</summary>
    public async Task<RateQuote?> OnAsync(string from, string to, DateOnly day)
    {
        // A week either side of a holiday or a weekend: the bar wanted is the last on or before the day.
        var start = new DateTimeOffset(day.AddDays(-7).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).ToUnixTimeSeconds();
        var end = new DateTimeOffset(day.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).ToUnixTimeSeconds();
        var yahoo = await this.GetAsync($"{Yahoo}{RateAnswers.YahooSymbol(from, to)}?period1={start}&period2={end}&interval=1d").ConfigureAwait(true);
        if (yahoo != null && RateAnswers.YahooOn(yahoo, day, this.UtcNow) is { } quote)
            return quote;
        if (!BothEcb(from, to))
            return null;
        var ecb = await this.GetAsync($"{Ecb}{day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}?base={from}&symbols={to}").ConfigureAwait(true);
        return ecb == null ? null : RateAnswers.EcbRate(ecb, to, live: false, this.UtcNow);
    }

    /// <summary>The pair's chart over <paramref name="range"/>.</summary>
    public async Task<RateSeries?> SeriesAsync(string from, string to, ChartRange range)
    {
        var yahoo = await this.GetAsync($"{Yahoo}{RateAnswers.YahooSymbol(from, to)}?{RateAnswers.YahooRange(range)}").ConfigureAwait(true);
        if (yahoo != null && RateAnswers.YahooSeries(yahoo, this.UtcNow) is { } series)
            return series;
        if (!BothEcb(from, to))
            return null;
        var span = $"{RateAnswers.EcbStart(range, this.Today).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}..";
        var ecb = await this.GetAsync($"{Ecb}{span}?base={from}&symbols={to}").ConfigureAwait(true);
        return ecb == null ? null : RateAnswers.EcbSeries(ecb, to, this.UtcNow);
    }

    static bool BothEcb(string from, string to) => CurrencyCodes.Find(from)?.Ecb == true && CurrencyCodes.Find(to)?.Ecb == true;

    async Task<string?> GetAsync(string url)
    {
        try
        {
            return await this.Http.GetStringAsync(url).ConfigureAwait(true);
        }
        catch (HttpRequestException)
        {
            return null;
        }
        catch (TaskCanceledException)
        {
            return null;
        }
    }
}

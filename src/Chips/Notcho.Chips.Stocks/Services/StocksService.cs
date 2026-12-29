using System.Net;
using System.Text.Json.Nodes;
using Shiny;

namespace Notcho.Services;

/// <summary>A symbol's price now, against the last close, and the day so far for its sparkline.</summary>
/// <param name="Points">Today's prices every five minutes, oldest first.</param>
/// <param name="MarketOpen">Its exchange is in its regular session now.</param>
/// <param name="MarketTimeUtc">When its price was last traded, so a move is known to be today's and not the last session's.</param>
public sealed record StockQuote(
    string Symbol,
    string Name,
    string? Currency,
    string? Exchange,
    double Price,
    double PreviousClose,
    IReadOnlyList<double> Points,
    bool MarketOpen,
    DateTime FetchedUtc,
    DateTime? MarketTimeUtc = null
)
{
    public double Change => this.Price - this.PreviousClose;

    public double ChangePercent => this.PreviousClose == 0 ? 0 : this.Change / this.PreviousClose * 100;
}

/// <summary>
/// Prices for the symbols you add, from Yahoo Finance's chart data, which needs no key. Stocks, ETFs,
/// indexes (^GSPC), currencies (CAD=X) and crypto (BTC-USD), on any exchange Yahoo carries (SHOP.TO).
/// </summary>
/// <remarks>
/// Each symbol is fetched again after a minute while its market is open, and after fifteen while it's
/// closed, only while the tab shows; otherwise only the first, which the closed notch and the plate show.
/// </remarks>
[Singleton]
public sealed class StocksService
{
    /// <summary>Shown until changed in Settings: the three big U.S. indexes.</summary>
    public static readonly IReadOnlyList<string> Defaults = ["^GSPC", "^DJI", "^IXIC"];

    static readonly TimeSpan OpenStale = TimeSpan.FromMinutes(1);
    static readonly TimeSpan ClosedStale = TimeSpan.FromMinutes(15);
    static readonly TimeSpan FailedRetry = TimeSpan.FromMinutes(1);
    const string Chart = "https://query1.finance.yahoo.com/v8/finance/chart/";
    const string Search = "https://query2.finance.yahoo.com/v1/finance/search";

    readonly StocksSettings settings;
    readonly TimeProvider time;
    HttpClient? http;
    readonly StocksServiceLocalized l;
    readonly Dictionary<string, StockQuote> quotes = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>When a symbol last failed, so it's tried again after a minute rather than at once.</summary>
    readonly Dictionary<string, DateTime> failures = new(StringComparer.OrdinalIgnoreCase);
    bool refreshing;
    bool refreshQueued;
    /// <summary>What was asked for while a refresh ran included every symbol, not just the first.</summary>
    bool queuedAll;

    public StocksService(StocksSettings settings, TimeProvider time, Notcho.Services.StocksServiceLocalized l)
    {
        this.settings = settings;
        this.l = l;
        this.time = time;

        settings.Changed += (_, key) =>
        {
            if (key != nameof(StocksSettings.StockSymbols))
                return;
            this.Prune();
            this.Raise();
            // Changed in Settings, with the tab closed: only the first, in case it's a new one, for the notch and plate.
            _ = this.RefreshFirstAsync();
        };
    }

    /// <summary>Makes the handler prices are asked through: the system's here, a made-up one in the tests.</summary>
    internal Func<HttpMessageHandler> Handler { get; init; } = () => new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All };

    HttpClient Http => LazyInitializer.EnsureInitialized(ref this.http, () =>
    {
        var client = new HttpClient(this.Handler()) { Timeout = TimeSpan.FromSeconds(15) };
        // Yahoo turns away requests that don't look like a browser.
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Notcho/1.0");
        return client;
    });

    DateTime UtcNow => this.time.GetUtcNow().UtcDateTime;

    /// <summary>New prices arrived, or the symbols changed.</summary>
    public event EventHandler? Changed;

    public IReadOnlyList<string> Symbols => this.settings.StockSymbols;

    /// <summary>The symbol's last quote; null before its first answer.</summary>
    public StockQuote? Get(string symbol) => this.quotes.GetValueOrDefault(symbol);

    /// <summary>The symbol couldn't be read, last time it was asked for.</summary>
    public bool Failed(string symbol) => this.failures.ContainsKey(symbol);

    /// <summary>Fetches every stale symbol at once, for the tab; raises <see cref="Changed"/> once at the end when any changed.</summary>
    public Task RefreshAsync() => this.RefreshAsync(all: true);

    /// <summary>Fetches the first symbol if it's stale: all the closed notch and the plate show.</summary>
    public Task RefreshFirstAsync() => this.RefreshAsync(all: false);

    async Task RefreshAsync(bool all)
    {
        if (this.refreshing)
        {
            this.refreshQueued = true;
            this.queuedAll |= all;
            return;
        }

        this.refreshing = true;
        var changed = false;
        try
        {
            do
            {
                this.refreshQueued = false;
                var stale = (all ? this.Symbols : this.Symbols.Take(1)).Where(this.IsStale).ToList();
                var results = await Task.WhenAll(stale.Select(this.RefreshAsync)).ConfigureAwait(true);
                changed |= results.Any(r => r);
                all = this.queuedAll;
                this.queuedAll = false;
            }
            while (this.refreshQueued);
        }
        finally
        {
            this.refreshing = false;
        }

        if (changed)
            this.Raise();
    }

    bool IsStale(string symbol)
    {
        if (this.failures.TryGetValue(symbol, out var failedAt))
            return this.UtcNow - failedAt >= FailedRetry;
        var quote = this.quotes.GetValueOrDefault(symbol);
        return quote == null || this.UtcNow - quote.FetchedUtc >= (quote.MarketOpen ? OpenStale : ClosedStale);
    }

    async Task<bool> RefreshAsync(string symbol)
    {
        var fresh = await this.FetchAsync(symbol).ConfigureAwait(true);
        if (fresh == null)
        {
            var first = !this.failures.ContainsKey(symbol);
            this.failures[symbol] = this.UtcNow;
            return first;
        }

        this.failures.Remove(symbol);
        var old = this.quotes.GetValueOrDefault(symbol);
        this.quotes[symbol] = fresh;
        return old == null || old.Price != fresh.Price || old.Points.Count != fresh.Points.Count || old.MarketOpen != fresh.MarketOpen;
    }

    async Task<StockQuote?> FetchAsync(string symbol)
    {
        try
        {
            var text = await this.Http.GetStringAsync($"{Chart}{Uri.EscapeDataString(symbol)}?range=1d&interval=5m").ConfigureAwait(true);
            var result = JsonNode.Parse(text)?["chart"]?["result"]?[0];
            var meta = result?["meta"];
            if (meta == null || Num(meta["regularMarketPrice"]) is not { } price)
                return null;

            var previous = Num(meta["previousClose"]) ?? Num(meta["chartPreviousClose"]) ?? price;
            var points = (result!["indicators"]?["quote"]?[0]?["close"] as JsonArray ?? [])
                .Select(Num)
                .OfType<double>()
                .ToList();

            var regular = meta["currentTradingPeriod"]?["regular"];
            var now = this.time.GetUtcNow().ToUnixTimeSeconds();
            var open = Num(regular?["start"]) is { } start && Num(regular?["end"]) is { } end && now >= start && now < end;

            return new StockQuote(
                Str(meta["symbol"]) ?? symbol,
                Str(meta["shortName"]) ?? Str(meta["longName"]) ?? symbol,
                Str(meta["currency"]),
                Str(meta["fullExchangeName"]) ?? Str(meta["exchangeName"]),
                price,
                previous,
                points,
                open,
                this.UtcNow,
                Num(meta["regularMarketTime"]) is { } traded ? DateTimeOffset.FromUnixTimeSeconds((long)traded).UtcDateTime : null
            );
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Any symbol's price now, followed or not (for the Assistant): a followed one's last quote while it's fresh, else
    /// fetched, and kept when it's followed. Null when it can't be read. On the main thread, as the rest of the service is.
    /// </summary>
    public async Task<StockQuote?> QuoteAsync(string symbol)
    {
        var wanted = symbol.Trim().ToUpperInvariant();
        var followed = this.Symbols.FirstOrDefault(s => String.Equals(s, wanted, StringComparison.OrdinalIgnoreCase));
        if (followed != null && !this.IsStale(followed) && this.Get(followed) is { } kept)
            return kept;

        var fresh = await this.FetchAsync(wanted).ConfigureAwait(true);
        if (fresh != null && followed != null)
        {
            this.failures.Remove(followed);
            this.quotes[followed] = fresh;
            this.Raise();
        }
        return fresh;
    }

    /// <summary>
    /// Adds a symbol - typed as a symbol ("shop.to"), or as a name ("shopify"), which is looked up and its
    /// best match added. Null when added; otherwise why not.
    /// </summary>
    public async Task<string?> AddAsync(string typed)
    {
        var text = typed.Trim();
        if (text.Length == 0)
            return this.l.TypeSymbolFirst;

        var quote = await this.FetchAsync(text.ToUpperInvariant()).ConfigureAwait(true);
        if (quote == null && await this.LookUpAsync(text).ConfigureAwait(true) is { } found)
            quote = await this.FetchAsync(found).ConfigureAwait(true);
        if (quote == null)
            return this.l.SymbolNotFoundFormat(text);

        if (this.Symbols.Any(s => String.Equals(s, quote.Symbol, StringComparison.OrdinalIgnoreCase)))
            return this.l.AlreadyHereFormat(quote.Symbol);
        this.quotes[quote.Symbol] = quote;
        this.settings.StockSymbols = [.. this.Symbols, quote.Symbol];
        return null;
    }

    /// <summary>The best symbol for a name, from Yahoo's search; null when it finds none.</summary>
    async Task<string?> LookUpAsync(string text)
    {
        try
        {
            var json = await this.Http.GetStringAsync($"{Search}?q={Uri.EscapeDataString(text)}&quotesCount=5&newsCount=0").ConfigureAwait(true);
            return (JsonNode.Parse(json)?["quotes"] as JsonArray ?? [])
                .Select(q => Str(q?["symbol"]))
                .FirstOrDefault(s => s != null);
        }
        catch
        {
            return null;
        }
    }

    public void Remove(string symbol) => this.settings.StockSymbols = this.Symbols.Where(s => !String.Equals(s, symbol, StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>Moves a symbol one place up the list (or down, with a negative step).</summary>
    public void Move(string symbol, int step)
    {
        var symbols = this.Symbols.ToList();
        var from = symbols.FindIndex(s => String.Equals(s, symbol, StringComparison.OrdinalIgnoreCase));
        var to = from - step;
        if (from < 0 || to < 0 || to >= symbols.Count)
            return;
        (symbols[from], symbols[to]) = (symbols[to], symbols[from]);
        this.settings.StockSymbols = symbols;
    }

    void Raise() => this.Changed?.Invoke(this, EventArgs.Empty);

    /// <summary>Forgets quotes and failures for symbols no longer followed, so they don't pile up.</summary>
    void Prune()
    {
        var followed = new HashSet<string>(this.Symbols, StringComparer.OrdinalIgnoreCase);
        foreach (var gone in this.quotes.Keys.Where(k => !followed.Contains(k)).ToList())
            this.quotes.Remove(gone);
        foreach (var gone in this.failures.Keys.Where(k => !followed.Contains(k)).ToList())
            this.failures.Remove(gone);
    }

    static string? Str(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var s) ? s : null;

    static double? Num(JsonNode? node) => node is JsonValue value && value.TryGetValue<double>(out var d) ? d : null;
}

using System.Globalization;
using Notcho.Chips;
using Notcho.Views;

namespace Notcho.Services;

/// <summary>
/// The followed symbols that moved a lot today, for Today's Markets: each at least <see cref="StocksSettings.StocksTodayMove"/>
/// percent up or down since the last close, traded today, the biggest move first. Fetched as Today refreshes, so a symbol
/// the tab hasn't shown is known too; a quiet day, a weekend or a closed market shows nothing.
/// </summary>
/// <remarks>Registered by <c>chip.Today</c> alone: a <c>[Singleton]</c> as well would offer it twice.</remarks>
public sealed class StocksToday : ITodaySource
{
    /// <summary>The move Today starts with: enough to be news, not every wobble.</summary>
    public const double DefaultMove = 2;

    /// <summary>At most this many, so a rough day for everything doesn't push the rest of Today down.</summary>
    public const int MostShown = 5;

    readonly StocksService stocks;
    readonly StocksSettings settings;

    public StocksToday(StocksService stocks, StocksSettings settings)
    {
        this.stocks = stocks;
        this.settings = settings;
        stocks.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
        settings.Changed += (_, key) =>
        {
            if (key == nameof(StocksSettings.StocksTodayMove))
                this.Changed?.Invoke(this, EventArgs.Empty);
        };
    }

    public string Id => "stocks";

    public int Order => 70;

    public bool IsAvailable => this.settings.StocksTodayMove > 0;

    public event EventHandler? Changed;

    public IEnumerable<TodayEntry> Entries(DateOnly today, DateTime now)
    {
        var quotes = this.stocks.Symbols.Select(this.stocks.Get).OfType<StockQuote>();
        return Movers(quotes, this.settings.StocksTodayMove, today, TimeZoneInfo.Local).Select(q => Entry(q, today, CultureInfo.CurrentCulture));
    }

    /// <summary>Every followed symbol that's stale, as the tab would: only while Today's looking for movers.</summary>
    public Task RefreshAsync(CancellationToken ct) => this.settings.StocksTodayMove > 0 ? this.stocks.RefreshAsync() : Task.CompletedTask;

    /// <summary>
    /// The quotes that moved at least <paramref name="move"/> percent either way, last traded on <paramref name="today"/> in
    /// <paramref name="zone"/>, the biggest move first, at most <see cref="MostShown"/>. None when <paramref name="move"/> is 0.
    /// </summary>
    public static IReadOnlyList<StockQuote> Movers(IEnumerable<StockQuote> quotes, double move, DateOnly today, TimeZoneInfo zone)
    {
        if (move <= 0)
            return [];
        return quotes
            .Where(q => q.MarketTimeUtc is { } traded && DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(traded, zone)) == today)
            .Where(q => Math.Abs(q.ChangePercent) >= move)
            .OrderByDescending(q => Math.Abs(q.ChangePercent))
            .Take(MostShown)
            .ToList();
    }

    /// <summary>A mover on Today: its name, its symbol and price under it, and the move in green or red.</summary>
    public static TodayEntry Entry(StockQuote quote, DateOnly today, CultureInfo culture)
    {
        var up = quote.Change >= 0;
        var symbol = quote.Symbol.TrimStart('^');
        var price = quote.Price.ToString("#,0.##", culture) + (quote.Currency is { } currency ? " " + currency : "");
        return new TodayEntry("stock:" + quote.Symbol, TodayKind.Market, quote.Name, today, up ? "arrowtriangle.up.fill" : "arrowtriangle.down.fill", up ? Ui.Green : Ui.Red)
        {
            Detail = symbol + " · " + price,
            Figure = (up ? "+" : "") + quote.ChangePercent.ToString("0.0", culture) + "%",
            Tab = "Stocks"
        };
    }
}

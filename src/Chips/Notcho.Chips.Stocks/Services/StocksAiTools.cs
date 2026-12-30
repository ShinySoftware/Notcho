using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;
using Notcho.Chips;
using Notcho.Views;

namespace Notcho.Services;

/// <summary>
/// The Assistant's stock tools, which only read: the prices of the symbols the Stocks tab follows, and of any symbol
/// Yahoo Finance carries. A followed symbol's quote is used while it's fresh, so asking again doesn't fetch again.
/// </summary>
sealed class StocksAiTools(StocksService stocks, IDispatcher dispatcher, TimeProvider time, StocksAiToolsLocalized l) : IAiToolSource
{
    /// <summary>The most symbols one call fetches.</summary>
    internal const int MostSymbols = 10;

    public string Id => "stocks";
    public string Name => l.Name;
    public string Description => l.Description;
    public string Symbol => "chart.line.uptrend.xyaxis";
    public Color Tint => Ui.Green;
    public bool IsAvailable => true;
    public bool HasWriteTools => false;

    public string? Instructions =>
        "Prices come from Yahoo Finance and may be delayed; say when a market is closed. Symbols are Yahoo's: AAPL, " +
        "SHOP.TO for Toronto, ^GSPC for the S&P 500, BTC-USD for bitcoin. Times are the user's local time.";

    /// <summary>Its tools as Settings ▸ Assistant ▸ Tools lists them, each with a choice of its own.</summary>
    public IReadOnlyList<AiToolInfo> Describe() =>
    [
        new("stocks_quote", l.StocksQuoteTool, l.StocksQuoteToolAbout, Writes: false),
        new("stocks_followed", l.StocksFollowedTool, l.StocksFollowedToolAbout, Writes: false)
    ];

    public IEnumerable<AITool> GetTools(bool write)
    {
        yield return new HandMadeTool("stocks_quote",
            "Gives the price now of stocks, funds, indexes or crypto by their Yahoo Finance symbols, with the day's change.",
            """{"type":"object","properties":{"symbols":{"type":"array","items":{"type":"string"},"description":"Up to 10 symbols, such as AAPL or ^GSPC"}},"required":["symbols"]}""",
            (args, _) => dispatcher.DispatchAsync(() => this.QuoteAsync(ToolArgs.Texts(args, "symbols"))));
        yield return new HandMadeTool("stocks_followed",
            "Gives the symbols the user follows on the Stocks tab, in their order, with each one's price now and the day's change.",
            """{"type":"object","properties":{}}""",
            (_, _) => dispatcher.DispatchAsync(() => this.FollowedAsync()));
    }

    async Task<string> QuoteAsync(IReadOnlyList<string> symbols)
    {
        if (symbols.Count == 0)
            return "Give at least one symbol.";
        var wanted = symbols.Distinct(StringComparer.OrdinalIgnoreCase).Take(MostSymbols).ToList();
        var quotes = new List<JsonNode>();
        foreach (var symbol in wanted)
        {
            var quote = await stocks.QuoteAsync(symbol).ConfigureAwait(true);
            quotes.Add(quote == null ? new JsonObject { ["symbol"] = symbol, ["error"] = "Not found" } : this.Quote(quote));
        }
        return new JsonObject { ["quotes"] = new JsonArray(quotes.ToArray()) }.ToJsonString();
    }

    async Task<string> FollowedAsync()
    {
        await stocks.RefreshAsync().ConfigureAwait(true);
        var followed = stocks.Symbols.Select(symbol => stocks.Get(symbol) is { } quote
            ? this.Quote(quote)
            : new JsonObject { ["symbol"] = symbol, ["error"] = stocks.Failed(symbol) ? "Couldn't be read" : "No price yet" });
        return new JsonObject { ["followed"] = new JsonArray(followed.ToArray()) }.ToJsonString();
    }

    JsonNode Quote(StockQuote quote)
    {
        var item = new JsonObject
        {
            ["symbol"] = quote.Symbol,
            ["name"] = quote.Name,
            ["price"] = Math.Round(quote.Price, 4),
            ["previous_close"] = Math.Round(quote.PreviousClose, 4),
            ["change"] = Math.Round(quote.Change, 4),
            ["change_percent"] = Math.Round(quote.ChangePercent, 2),
            ["market_open"] = quote.MarketOpen
        };
        if (quote.Currency != null)
            item["currency"] = quote.Currency;
        if (quote.Exchange != null)
            item["exchange"] = quote.Exchange;
        if (quote.MarketTimeUtc is { } traded)
            item["traded"] = TimeZoneInfo.ConvertTime(new DateTimeOffset(traded, TimeSpan.Zero), time.LocalTimeZone).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        return item;
    }
}

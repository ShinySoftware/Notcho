using System.Globalization;
using Notcho.Chips;

namespace Notcho.Services;

/// <summary>Stocks's settings, under the names they always had.</summary>
public sealed class StocksSettings : ChipSettings
{

    /// <summary>The Stocks tab's symbols, as Yahoo Finance writes them ("AAPL", "SHOP.TO", "^GSPC"), in order.</summary>
    public IReadOnlyList<string> StockSymbols
    {
        get => this.List(nameof(this.StockSymbols)) ?? StocksService.Defaults;
        set => this.Set(nameof(this.StockSymbols), value.Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
    }

    /// <summary>How far a symbol has to move in a day, in percent either way, to be on Today; 0 for never.</summary>
    public double StocksTodayMove
    {
        get => this.Double(nameof(this.StocksTodayMove), StocksToday.DefaultMove);
        set => this.Set(nameof(this.StocksTodayMove), value);
    }
}

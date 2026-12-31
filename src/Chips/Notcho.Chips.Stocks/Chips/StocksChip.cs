using Notcho.Pages;
using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>Stocks: the symbols you follow; the first on the closed notch and the plate.</summary>
public sealed class StocksChip : NotchoChip
{
    public override string Id => "stocks";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddStocksChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<StocksSettings>();
        chip.Services.AddSingleton<StocksRefresh>();
        chip.Tab((sp, host) => new StocksTab(sp.GetRequiredService<StocksService>(), host.OpenSettings, sp.GetRequiredService<StocksTabLocalized>(), sp.GetRequiredService<ILauncher>()), t =>
        {
            t.Id = "Stocks";
            t.Symbol = "chart.line.uptrend.xyaxis";
            t.Name = sp => sp.GetRequiredService<StocksChipLocalized>().Stocks;
            t.Keywords = sp => sp.GetRequiredService<StocksChipLocalized>().StocksKeywords;
            t.About = sp => sp.GetRequiredService<StocksChipLocalized>().StocksAbout;
            t.Group = TabGroup.Info;
            t.GroupOrder = 0;
            t.RebuildOn<StocksService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
            t.OnOpen = sp => _ = sp.GetRequiredService<StocksService>().RefreshAsync();
            t.RefreshWhileShown<StocksRefresh>();
        });
        chip.SettingsPage<StocksPage>();
        chip.Item<StockItem>();
        chip.Today<StocksToday>();
        // The Assistant reads prices: the followed symbols' and any other's.
        chip.AiTools<StocksAiTools>();
    }
}

sealed class StocksRefresh(StocksService stocks) : IRefreshable
{
    public Task RefreshAsync(CancellationToken ct) => stocks.RefreshAsync();
}

/// <summary>The Stocks tab's first symbol: how it's moved today, on the closed notch; with its day's line on the plate.</summary>
sealed class StockItem : NotchItem
{
    readonly StocksService stocks;
    readonly StocksChipLocalized l;

    public StockItem(StocksService stocks, StocksChipLocalized l)
    {
        this.stocks = stocks;
        this.l = l;
        stocks.Changed += (_, _) => this.RaiseChanged();
    }

    public override string Id => "Stock";
    public override string Name => this.l.ItemStock;
    public override string Symbol => "chart.line.uptrend.xyaxis";
    public override Color Color => Ui.Green;
    public override string Tab => "Stocks";
    public override int? PeekSettingsOrder => 17;
    public override int PeekOrder => 140;
    public override int? PlateSettingsOrder => 17;
    public override string? PeekSettingsNote => this.l.PeekStockNote;
    public override string? PlateSettingsNote => this.l.PeekStockNote;

    StockQuote? Quote => this.stocks.Symbols.FirstOrDefault() is { } symbol ? this.stocks.Get(symbol) : null;

    public override string Key => this.Quote is { } q ? $"{q.Symbol}|{q.Price:0.00}|{q.ChangePercent:0.0}" : "";

    /// <summary>
    /// Whatever tab is open, but not twice while the Stocks tab itself is fetching; and only the symbol shown here,
    /// as the rest are fetched only while the tab shows.
    /// </summary>
    public override void Refresh(INotch? notch)
    {
        if (notch?.IsShowing("Stocks") != true)
            _ = this.stocks.RefreshFirstAsync();
    }

    public override PeekPart? Peek(PeekKit kit)
    {
        if (this.Quote is not { } quote)
            return null;
        var up = quote.Change >= 0;
        var text = $"{quote.Symbol.TrimStart('^')} {(up ? "+" : "")}{quote.ChangePercent:0.0}%";
        return PeekKit.BadgePart(up ? "arrowtriangle.up.fill" : "arrowtriangle.down.fill", up ? Ui.Green : Ui.Red, text, up ? Ui.Green : Ui.Red);
    }

    public override View? Plate(PlateKit kit)
    {
        if (this.Quote is not { } quote)
            return null;
        var up = quote.Change >= 0;
        var ink = up ? Ui.Green : Ui.Red;
        var name = kit.Main(quote.Symbol.TrimStart('^'));
        var change = kit.Sub($"{quote.Price:#,0.##}  {(up ? "+" : "")}{quote.ChangePercent:0.0}%", ink);
        var spark = new SparklineDrawable { Line = ink, Values = quote.Points };
        var body = new HorizontalStackLayout { Spacing = kit.M.Spacing, VerticalOptions = LayoutOptions.Center, Children = { kit.Lines(name, change), Drawing.View(spark, kit.M.Spark, kit.M.Tile * 0.5) } };
        if (!kit.M.TwoLines)
            body.Children.Insert(1, kit.Sub($"{(up ? "+" : "")}{quote.ChangePercent:0.0}%", ink));
        return kit.Tile(this, body);
    }
}

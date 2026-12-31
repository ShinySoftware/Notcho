using System.Globalization;
using Microsoft.Maui.Controls.Shapes;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// The Stocks tab: a row per symbol - its symbol and name, today's line against yesterday's close, the price
/// and the day's change, green or red. A click opens the symbol on Yahoo Finance.
/// </summary>
sealed class StocksTab : VerticalStackLayout
{
    readonly ILauncher launcher;
    const double ListHeight = 330;
    const double RowHeight = 44;
    static readonly Color Up = Color.FromArgb("#30D158");
    static readonly Color Down = Color.FromArgb("#FF453A");

    readonly StocksTabLocalized l;

    public StocksTab(StocksService stocks, Action openSettings, StocksTabLocalized l, ILauncher launcher)
    {
        this.launcher = launcher;
        this.l = l;
        this.Spacing = 10;

        var symbols = stocks.Symbols;
        if (symbols.Count == 0)
        {
            this.Children.Add(TabParts.Empty(
                "chart.line.uptrend.xyaxis",
                Up,
                l.Stocks,
                l.EmptyText,
                l.AddSymbolsInSettings,
                openSettings));
            return;
        }

        var anyOpen = symbols.Select(stocks.Get).Any(q => q?.MarketOpen == true);
        var header = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children =
            {
                new HorizontalStackLayout
                {
                    Spacing = 6,
                    VerticalOptions = LayoutOptions.Center,
                    Children =
                    {
                        Ui.Symbol("chart.line.uptrend.xyaxis", 13, Up),
                        Ui.Label(anyOpen ? l.MarketsOpen : l.MarketsClosed, 12, bold: true, color: anyOpen ? Up : Ui.Secondary),
                        Ui.Label(l.PricesFromYahoo, 11, color: Ui.Tertiary)
                    }
                }.At(column: 0),
                Ui.SymbolButton("square.and.pencil", openSettings, 13, Ui.Secondary, l.ChooseInSettings, Ui.Raised, new Thickness(7, 5)).At(column: 1)
            }
        };
        this.Children.Add(header);

        var rows = new VerticalStackLayout { Spacing = 2 };
        foreach (var symbol in symbols)
            rows.Children.Add(this.Row(symbol, stocks.Get(symbol), stocks.Failed(symbol)));
        var height = Math.Min(ListHeight, symbols.Count * (RowHeight + 14) + 12);
        this.Children.Add(Ui.Card(GrowingList.Attach(this, rows, height), new Thickness(6, 6)));
    }

    View Row(string symbol, StockQuote? quote, bool failed)
    {
        var names = new VerticalStackLayout
        {
            Spacing = 1,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                Ui.Label(Pretty(quote?.Symbol ?? symbol), 14, bold: true),
                Ui.Label(quote?.Name ?? (failed ? this.l.CouldNotLoadSymbol : this.l.Loading), 11, color: failed && quote == null ? Ui.Orange : Ui.Secondary)
            }
        };

        var grid = new Grid
        {
            ColumnSpacing = 12,
            HeightRequest = RowHeight,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(new GridLength(140)), new ColumnDefinition(new GridLength(130))],
            Children = { names.At(column: 0) }
        };

        if (quote != null)
        {
            var color = quote.Change >= 0 ? Up : Down;
            grid.Children.Add(Drawing.View(new StockLineDrawable(quote.Points, quote.PreviousClose, color), 140, 32).At(column: 1));

            var sign = quote.Change >= 0 ? "+" : "";
            var change = this.l.ChangeFormat(sign + quote.Change.ToString("N2", CultureInfo.CurrentCulture), sign + quote.ChangePercent.ToString("0.00", CultureInfo.CurrentCulture));
            var price = Ui.Label(Price(quote), 14, bold: true);
            price.HorizontalTextAlignment = TextAlignment.End;
            var pill = new Border
            {
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 5 },
                BackgroundColor = color.WithAlpha(0.22f),
                Padding = new Thickness(6, 1),
                HorizontalOptions = LayoutOptions.End,
                Content = Ui.Label(change, 10, bold: true, color: color)
            };
            grid.Children.Add(new VerticalStackLayout { Spacing = 3, VerticalOptions = LayoutOptions.Center, Children = { price, pill } }.At(column: 2));
        }

        var link = $"https://finance.yahoo.com/quote/{Uri.EscapeDataString(quote?.Symbol ?? symbol)}";
        var percent = Math.Abs(quote?.ChangePercent ?? 0).ToString("0.00", CultureInfo.CurrentCulture);
        var description = quote == null ? symbol
            : quote.Change >= 0 ? this.l.UpDescriptionFormat(quote.Name, Price(quote), percent)
            : this.l.DownDescriptionFormat(quote.Name, Price(quote), percent);
        return TabParts.Row(grid, () => TabParts.Open(this.launcher, link), description);
    }

    /// <summary>The price in its currency's usual places; an index has no currency sign.</summary>
    static string Price(StockQuote quote)
    {
        var places = quote.Price < 1 ? "N4" : "N2";
        var number = quote.Price.ToString(places, CultureInfo.CurrentCulture);
        return quote.Symbol.StartsWith('^') || quote.Currency == null ? number : $"{number} {quote.Currency}";
    }

    /// <summary>"^GSPC" means little to anyone; the big indexes go by their names.</summary>
    static string Pretty(string symbol) => symbol switch
    {
        "^GSPC" => "S&P 500",
        "^DJI" => "Dow Jones",
        "^IXIC" => "Nasdaq",
        "^GSPTSE" => "S&P/TSX",
        "^FTSE" => "FTSE 100",
        "^N225" => "Nikkei 225",
        "^RUT" => "Russell 2000",
        _ => symbol
    };
}

/// <summary>
/// The day's prices as a line, scaled to the day's range with the previous close taken in, over a dotted
/// line at that close - so a glance shows whether it's above or below where it started.
/// </summary>
sealed class StockLineDrawable(IReadOnlyList<double> points, double previousClose, Color color) : IDrawable
{
    public void Draw(ICanvas canvas, RectF rect)
    {
        if (points.Count < 2)
            return;

        var low = Math.Min(points.Min(), previousClose);
        var high = Math.Max(points.Max(), previousClose);
        var span = high - low;
        if (span <= 0)
            span = 1;
        float Y(double v) => rect.Bottom - 2 - (float)((v - low) / span) * (rect.Height - 4);
        var step = rect.Width / (points.Count - 1);

        canvas.StrokeColor = Ui.Tertiary;
        canvas.StrokeSize = 1;
        canvas.StrokeDashPattern = [2, 3];
        canvas.DrawLine(rect.Left, Y(previousClose), rect.Right, Y(previousClose));
        canvas.StrokeDashPattern = null;

        var line = new PathF();
        line.MoveTo(rect.Left, Y(points[0]));
        for (var i = 1; i < points.Count; i++)
            line.LineTo(rect.Left + i * step, Y(points[i]));

        var area = new PathF(line);
        area.LineTo(rect.Left + (points.Count - 1) * step, rect.Bottom);
        area.LineTo(rect.Left, rect.Bottom);
        area.Close();
        canvas.SetFillPaint(new LinearGradientPaint([new PaintGradientStop(0, color.WithAlpha(0.3f)), new PaintGradientStop(1, color.WithAlpha(0))], new Point(0, 0), new Point(0, 1)), rect);
        canvas.FillPath(area);

        canvas.StrokeColor = color;
        canvas.StrokeSize = 1.5f;
        canvas.StrokeLineJoin = LineJoin.Round;
        canvas.DrawPath(line);
    }
}

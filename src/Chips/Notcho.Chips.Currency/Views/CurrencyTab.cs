using System.Globalization;
using Microsoft.Maui.Controls.Shapes;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// The Currency tab. Down the left: the amount and what it's in, live or a past day, and what it comes to in each listed
/// currency, with the rate and how it's moved today; the picker of currencies takes the list's place while it shows.
/// Down the right: the chart of the listed currency picked, over the range picked, and the keys the amount is typed on,
/// as the notch can't be typed in everywhere. Typing redraws the numbers in place; anything else builds the tab again.
/// </summary>
sealed class CurrencyTab : Grid
{
    const double RightWidth = 236;
    const double LeftWidth = Ui.ContentWidth - RightWidth - 12;
    const double AmountHeight = 66;
    const double ChartHeight = 132;
    const double KeyHeight = 32;
    const double KeySpacing = 6;
    const double TabHeight = 392;
    const double RowHeight = 40;

    static readonly string[][] Keys =
    [
        ["7", "8", "9", "⌫"],
        ["4", "5", "6", "AC"],
        ["1", "2", "3", "swap"],
        ["00", "0", ".", "copy"]
    ];

    readonly CurrencyService currency;
    readonly CurrencyTabLocalized l;
    readonly CultureInfo culture = CultureInfo.CurrentCulture;
    readonly Label amount;
    readonly List<(string Code, Label Value)> values = [];

    public CurrencyTab(CurrencyService currency, CurrencyTabLocalized l)
    {
        this.currency = currency;
        this.l = l;
        this.ColumnSpacing = 12;
        this.ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(RightWidth)];

        this.amount = Ui.Label("", 28, bold: true);
        this.amount.HorizontalTextAlignment = TextAlignment.End;
        this.amount.VerticalOptions = LayoutOptions.Center;
        this.amount.LineBreakMode = LineBreakMode.HeadTruncation;

        var listHeight = TabHeight - AmountHeight - 26 - 18 - 3 * 8;
        var (list, listScroll) = this.List(listHeight);
        this.Children.Add(new VerticalStackLayout
        {
            Spacing = 8,
            Children = { this.AmountCard(), this.Days(), this.Status(), list }
        }.At(column: 0));

        var chart = Drawing.View(new BlankDrawable(), RightWidth - 20, ChartHeight);
        this.Children.Add(new VerticalStackLayout
        {
            Spacing = 8,
            Children = { this.ChartCard(chart), this.Keypad() }
        }.At(column: 1));

        // As tall as the panel leaves it: the list shows more and the chart gets taller.
        GrowingList.Attach(this, () => Double.MaxValue, extra =>
        {
            listScroll.HeightRequest = listHeight - 12 + extra;
            chart.HeightRequest = ChartHeight + extra;
            return extra;
        }, least: -Math.Min(80, listHeight - 2 * RowHeight));

        this.Refresh();
    }

    /// <summary>What it's converted from, a button that opens the picker, and the amount as typed.</summary>
    View AmountCard()
    {
        var from = CurrencyCodes.Find(this.currency.From);
        var picking = this.currency.Picking == CurrencyPicking.From;
        var code = new HorizontalStackLayout
        {
            Spacing = 4,
            Children =
            {
                Ui.Label(this.currency.From, 16, bold: true, color: picking ? Colors.Black : Ui.Text).CenteredVertically(),
                Ui.Symbol("chevron.down", 10, picking ? Colors.Black : Ui.Secondary).CenteredVertically()
            }
        };
        var button = new Border
        {
            AutomationId = "currency-from",
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 8 },
            BackgroundColor = picking ? Ui.Teal : Ui.Raised,
            Padding = new Thickness(10, 4),
            HorizontalOptions = LayoutOptions.Start,
            Content = code
        }.Pressable(() => this.currency.Pick(picking ? CurrencyPicking.None : CurrencyPicking.From));
        SemanticProperties.SetDescription(button, this.l.ConvertFrom);

        var name = Ui.Label(from?.Name ?? this.currency.From, 11, color: Ui.Secondary);
        name.LineBreakMode = LineBreakMode.TailTruncation;
        var left = new VerticalStackLayout { Spacing = 3, VerticalOptions = LayoutOptions.Center, Children = { button, name } };

        var card = Ui.Card(new Grid
        {
            ColumnSpacing = 10,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            Children = { left.At(column: 0), this.amount.At(column: 1) }
        }, new Thickness(10, 6, 14, 6));
        card.HeightRequest = AmountHeight;
        return card;
    }

    /// <summary>Live, or a day back: yesterday, a week, a month or a year ago.</summary>
    View Days()
    {
        var today = this.currency.Today;
        var day = this.currency.Day;
        (string Text, DateOnly? On)[] days =
        [
            (this.l.Live, null),
            (this.l.Yesterday, today.AddDays(-1)),
            (this.l.WeekAgo, today.AddDays(-7)),
            (this.l.MonthAgo, today.AddMonths(-1)),
            (this.l.YearAgo, today.AddYears(-1))
        ];
        // Sharing the row evenly: chips as wide as their words ran off its end in a longer language.
        var row = new Grid { ColumnSpacing = 4, HeightRequest = 26 };
        foreach (var (choice, i) in days.Select((d, i) => (d, i)))
        {
            row.ColumnDefinitions.Add(new ColumnDefinition(i == 1 ? new GridLength(1.3, GridUnitType.Star) : GridLength.Star));
            var selected = day == choice.On;
            var tint = choice.On == null ? Ui.Green : Ui.Blue;
            var button = new Border
            {
                AutomationId = $"currency-day-{i}",
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 13 },
                BackgroundColor = selected ? tint : Ui.Raised,
                Content = Ui.Label(choice.Text, 11, bold: true, color: selected ? Colors.Black : tint).Centered().CenteredVertically()
            }.Pressable(() => this.currency.On(choice.On));
            row.Children.Add(button.At(column: i));
        }
        return row;
    }

    /// <summary>The day the rates are for, a day earlier or later on either side of it, and where they came from.</summary>
    View Status()
    {
        var day = this.currency.Day;
        var quote = this.currency.Listed.Select(this.currency.Quote).FirstOrDefault(q => q != null);
        var source = quote?.Source == RateSource.Ecb ? this.l.FromEcb : this.l.FromYahoo;
        var said = day == null
            ? this.l.LiveRatesFormat(source)
            : this.l.ClosingRatesFormat(CurrencyFormat.Day(quote?.Day ?? day.Value, this.culture), source);
        var text = Ui.Label(said, 11, color: Ui.Secondary);
        text.LineBreakMode = LineBreakMode.TailTruncation;
        text.VerticalOptions = LayoutOptions.Center;

        var earlier = Ui.SymbolButton("chevron.left", () => this.currency.Step(-1), 10, Ui.Secondary, this.l.EarlierDay, padding: new Thickness(4, 2));
        var later = Ui.SymbolButton("chevron.right", () => this.currency.Step(1), 10, day == null ? Ui.Tertiary : Ui.Secondary, this.l.LaterDay, padding: new Thickness(4, 2));
        return new Grid
        {
            HeightRequest = 18,
            ColumnSpacing = 4,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            Children = { earlier.At(column: 0), later.At(column: 1), text.At(column: 2) }
        };
    }

    /// <summary>The listed currencies, or the picker in their place.</summary>
    (View Card, ScrollView Scroll) List(double height)
    {
        var rows = new VerticalStackLayout { Spacing = 2 };
        if (this.currency.Picking == CurrencyPicking.None)
            this.Rows(rows);
        else
            this.Picker(rows);
        var scroll = new ScrollView { Content = rows, HeightRequest = height - 12 };
        rows.Padding = new Thickness(0, 0, Ui.Platform.ScrollBarRoom, 0);
        scroll.SizeChanged += (_, _) => rows.Padding = new Thickness(0, 0, Ui.Platform.ScrollBarRoom, 0);
        return (Ui.Card(scroll, new Thickness(6, 6)), scroll);
    }

    void Rows(VerticalStackLayout rows)
    {
        var listed = this.currency.Listed;
        if (listed.Count == 0)
        {
            var empty = Ui.Label(this.l.EmptyList, 12, color: Ui.Secondary);
            empty.Margin = new Thickness(8, 8);
            rows.Children.Add(empty);
        }
        foreach (var code in listed)
            rows.Children.Add(this.Row(code));
        var add = Ui.Chip(this.l.AddOrRemove, () => this.currency.Pick(CurrencyPicking.List), tint: Ui.Blue, symbol: "plus.circle.fill", id: "currency-add");
        add.HorizontalOptions = LayoutOptions.Start;
        add.Margin = new Thickness(6, 6, 0, 2);
        rows.Children.Add(add);
    }

    View Row(string code)
    {
        var quote = this.currency.Quote(code);
        var charted = code == this.currency.Charted;
        var name = Ui.Label(CurrencyCodes.NameOf(code), 10, color: Ui.Secondary);
        name.LineBreakMode = LineBreakMode.TailTruncation;
        name.MaxLines = 1;
        var names = new VerticalStackLayout { Spacing = 0, VerticalOptions = LayoutOptions.Center, Children = { Ui.Label(code, 14, bold: true), name } };

        var value = Ui.Label("", 14, bold: true);
        value.HorizontalTextAlignment = TextAlignment.End;
        value.LineBreakMode = LineBreakMode.HeadTruncation;
        this.values.Add((code, value));
        var said = quote != null ? this.l.RateFormat(this.currency.From, CurrencyFormat.Rate(quote.Rate, this.culture), code)
            : this.currency.Failed(code) ? this.l.NoRate
            : this.l.GettingRates;
        var rate = Ui.Label(said, 10, color: this.currency.Failed(code) && quote == null ? Ui.Orange : Ui.Tertiary);
        rate.HorizontalTextAlignment = TextAlignment.End;
        rate.LineBreakMode = LineBreakMode.HeadTruncation;
        var numbers = new VerticalStackLayout { Spacing = 0, VerticalOptions = LayoutOptions.Center, Children = { value, rate } };

        var grid = new Grid
        {
            AutomationId = $"currency-{code}",
            ColumnSpacing = 8,
            HeightRequest = RowHeight - 12,
            ColumnDefinitions = [new ColumnDefinition(new GridLength(96)), new ColumnDefinition(GridLength.Star), new ColumnDefinition(new GridLength(58))],
            Children = { names.At(column: 0), numbers.At(column: 1) }
        };
        if (quote?.ChangePercent is { } change)
            grid.Children.Add(Pill(CurrencyFormat.Change(change, this.culture), change >= 0 ? Ui.Green : Ui.Red).At(column: 2));

        var row = TabParts.Row(grid, () => this.currency.ChartOf(code), this.l.RowDescriptionFormat(code, CurrencyCodes.NameOf(code)));
        row.Padding = new Thickness(8, 6);
        row.BackgroundColor = charted ? Ui.Raised : Colors.Transparent;
        return row;
    }

    /// <summary>Every currency as a chip: what to convert from, or which to list.</summary>
    void Picker(VerticalStackLayout rows)
    {
        var from = this.currency.Picking == CurrencyPicking.From;
        var listed = this.currency.Listed;
        var title = Ui.Label(from ? this.l.ConvertFrom : this.l.ConvertInto, 12, bold: true);
        title.VerticalOptions = LayoutOptions.Center;
        var done = Ui.Chip(this.l.Done, () => this.currency.Pick(CurrencyPicking.None), tint: Ui.Blue, id: "currency-done");
        rows.Children.Add(new Grid
        {
            Padding = new Thickness(6, 2),
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { title.At(column: 0), done.At(column: 1) }
        });

        var chips = CurrencyCodes.All
            .Where(c => from || c.Code != this.currency.From)
            .Select(c =>
            {
                var selected = from ? c.Code == this.currency.From : listed.Contains(c.Code);
                var chip = SettingsKit.Chip(c.Code, () =>
                {
                    if (from)
                        this.currency.ConvertFrom(c.Code);
                    else
                        this.currency.Toggle(c.Code);
                }, selected, Ui.Teal);
                SemanticProperties.SetDescription(chip, c.Name);
                return chip;
            });
        var grid = SettingsKit.ChipRows(chips, LeftWidth - 30);
        grid.Margin = new Thickness(6, 4);
        rows.Children.Add(grid);
    }

    /// <summary>The chart's card: the pair and how it moved, the ranges, the chart and its high and low.</summary>
    View ChartCard(GraphicsView chart)
    {
        var to = this.currency.Charted;
        var series = this.currency.Chart;
        var title = Ui.Label(to == null ? this.l.Chart : this.l.PairFormat(this.currency.From, to), 13, bold: true);
        title.VerticalOptions = LayoutOptions.Center;
        var header = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { title.At(column: 0) }
        };
        if (series != null)
            header.Children.Add(Pill(CurrencyFormat.Change(series.ChangePercent, this.culture), series.Last >= series.First ? Ui.Green : Ui.Red).At(column: 1));

        var ranges = new Grid { ColumnSpacing = 3 };
        var all = Enum.GetValues<ChartRange>();
        foreach (var (range, i) in all.Select((r, i) => (r, i)))
        {
            ranges.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            ranges.Children.Add(this.RangeButton(range).At(column: i));
        }

        View body;
        if (series != null)
        {
            chart.Drawable = new CurrencyChartDrawable(series, this.currency.Day);
            body = chart;
        }
        else
        {
            var waiting = Ui.Label(to == null ? "" : this.currency.ChartFailed ? this.l.NoChart : this.l.GettingChart, 11, color: Ui.Tertiary).Centered();
            waiting.VerticalOptions = LayoutOptions.Center;
            body = new Grid { HeightRequest = ChartHeight, Children = { chart, waiting } };
        }

        var stack = new VerticalStackLayout { Spacing = 6, Children = { header, ranges, body } };
        if (series != null)
        {
            var highLow = Ui.Label(this.l.HighLowFormat(CurrencyFormat.Rate(series.High, this.culture), CurrencyFormat.Rate(series.Low, this.culture)), 10, color: Ui.Tertiary);
            highLow.LineBreakMode = LineBreakMode.TailTruncation;
            stack.Children.Add(highLow);
        }
        return Ui.Card(stack, new Thickness(10, 8));
    }

    View RangeButton(ChartRange range)
    {
        var selected = range == this.currency.Range;
        var text = range switch
        {
            ChartRange.Day => this.l.RangeDay,
            ChartRange.Week => this.l.RangeWeek,
            ChartRange.Month => this.l.RangeMonth,
            ChartRange.Year => this.l.RangeYear,
            ChartRange.FiveYears => this.l.RangeFiveYears,
            _ => this.l.RangeAll
        };
        var button = new Border
        {
            AutomationId = $"currency-range-{range}",
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 6 },
            BackgroundColor = selected ? Ui.Teal : Ui.Raised,
            HeightRequest = 22,
            Content = Ui.Label(text, 10, bold: true, color: selected ? Colors.Black : Ui.Secondary).Centered().CenteredVertically()
        }.Pressable(() => this.currency.ChartOver(range));
        return button;
    }

    /// <summary>The amount's keys, with swap and copy.</summary>
    View Keypad()
    {
        var keypad = new Grid { RowSpacing = KeySpacing, ColumnSpacing = KeySpacing };
        foreach (var r in Enumerable.Range(0, Keys.Length))
        {
            keypad.RowDefinitions.Add(new RowDefinition(KeyHeight));
            foreach (var c in Enumerable.Range(0, Keys[r].Length))
            {
                if (r == 0)
                    keypad.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
                keypad.Children.Add(this.Key(Keys[r][c]).At(row: r, column: c));
            }
        }
        return keypad;
    }

    Border Key(string text)
    {
        var function = text is "AC" or "⌫" or "swap" or "copy";
        View face = text switch
        {
            "swap" => Ui.Symbol("arrow.left.arrow.right", 13, Ui.Teal),
            "copy" => Ui.Symbol("doc.on.doc", 13, Ui.Teal),
            "⌫" => Ui.Symbol("delete.left", 13, Ui.Text),
            _ => Ui.Label(text, 15, bold: function, color: Ui.Text).Centered()
        };
        face.HorizontalOptions = LayoutOptions.Center;
        face.VerticalOptions = LayoutOptions.Center;
        var key = new Border
        {
            AutomationId = $"currency-key-{text}",
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 9 },
            BackgroundColor = function ? Ui.Separator : Ui.Raised,
            Content = face
        }.Pressable(() => this.Press(text));
        SemanticProperties.SetDescription(key, text switch
        {
            "⌫" => this.l.Delete,
            "AC" => this.l.Clear,
            "swap" => this.l.Swap,
            "copy" => this.l.Copy,
            _ => text
        });
        return key;
    }

    void Press(string key)
    {
        switch (key)
        {
            case "swap":
                this.currency.Swap();
                break;
            case "copy":
                this.currency.Copy(this.currency.Charted ?? this.currency.From);
                break;
            default:
                this.currency.Press(key);
                this.Refresh();
                break;
        }
    }

    /// <summary>The amount and what it comes to in each currency, redrawn in place as it's typed.</summary>
    void Refresh()
    {
        this.amount.Text = AmountInput.Show(this.currency.Input, this.culture);
        foreach (var (code, value) in this.values)
        {
            var decimals = CurrencyCodes.Find(code)?.Decimals ?? 2;
            value.Text = this.currency.Converted(code) is { } converted ? CurrencyFormat.Money(converted, decimals, this.culture) : "–";
        }
    }

    static View Pill(string text, Color color) => new Border
    {
        StrokeThickness = 0,
        StrokeShape = new RoundRectangle { CornerRadius = 5 },
        BackgroundColor = color.WithAlpha(0.22f),
        Padding = new Thickness(5, 1),
        HorizontalOptions = LayoutOptions.End,
        VerticalOptions = LayoutOptions.Center,
        Content = Ui.Label(text, 10, bold: true, color: color)
    };

    /// <summary>Nothing, until the chart's points come.</summary>
    sealed class BlankDrawable : IDrawable
    {
        public void Draw(ICanvas canvas, RectF rect)
        {
        }
    }
}

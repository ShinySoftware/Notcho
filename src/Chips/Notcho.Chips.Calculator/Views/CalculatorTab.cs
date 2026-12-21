using Microsoft.Maui.Controls.Shapes;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// A pocket calculator: the display with the keypad under it, both as big as the panel has room for, and the tape of recent
/// sums, which opens and closes down the right-hand side. The notch window never takes the keyboard, so it's clicked rather
/// than typed. Keys redraw the display in place instead of rebuilding the panel; picking a sum on the tape brings its answer
/// back.
/// </summary>
sealed class CalculatorTab : Grid
{
    const double TapeRowHeight = 44;
    const double ScreenPadding = 14;

    static readonly string[][] Keys =
    [
        ["AC", "±", "%", "÷"],
        ["7", "8", "9", "×"],
        ["4", "5", "6", "−"],
        ["1", "2", "3", "+"],
        ["⌫", "0", ".", "="]
    ];

    readonly CalculatorService calculator;
    readonly CalculatorTabLocalized l;
    readonly Label expression;
    readonly Label display;
    readonly Label clear;
    readonly Border screen;
    readonly Grid keypad;
    readonly List<Label> keyLabels = [];
    readonly Dictionary<char, Border> operators = new();
    readonly VerticalStackLayout? tapeRows;

    public CalculatorTab(CalculatorService calculator, CalculatorSettings settings, CalculatorTabLocalized l)
    {
        this.calculator = calculator;
        this.l = l;
        this.ColumnSpacing = 10;
        this.ColumnDefinitions = [new ColumnDefinition(GridLength.Star)];

        // The display: copy and History along its top, the sum so far between them, and the number under it.
        this.expression = Ui.Label("", 14, color: Ui.Secondary);
        this.expression.HorizontalTextAlignment = TextAlignment.End;
        this.expression.VerticalOptions = LayoutOptions.Center;
        this.expression.LineBreakMode = LineBreakMode.HeadTruncation;
        this.display = Ui.Label("", 30, bold: true);
        this.display.HorizontalTextAlignment = TextAlignment.End;
        this.display.VerticalOptions = LayoutOptions.Center;
        this.display.LineBreakMode = LineBreakMode.HeadTruncation;
        var copy = Ui.SymbolButton("doc.on.doc", calculator.Copy, 14, Ui.Secondary, l.Copy, padding: new Thickness(4));
        copy.VerticalOptions = LayoutOptions.Center;
        var open = settings.CalculatorShowTape;
        var history = Ui.Chip(l.History, () => settings.CalculatorShowTape = !open, selected: open, tint: Ui.Blue, symbol: "clock.arrow.circlepath", id: "Calculator history");
        history.VerticalOptions = LayoutOptions.Center;
        this.screen = Ui.Card(new Grid
        {
            RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star)],
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            ColumnSpacing = 8,
            Children =
            {
                copy.At(row: 0, column: 0),
                this.expression.At(row: 0, column: 1),
                history.At(row: 0, column: 2),
                this.display.At(row: 1, columnSpan: 3)
            }
        }, new Thickness(ScreenPadding, 8, ScreenPadding, 4));

        this.keypad = new Grid { RowSpacing = CalculatorLayout.Spacing, ColumnSpacing = CalculatorLayout.Spacing };
        for (var r = 0; r < Keys.Length; r++)
        {
            this.keypad.RowDefinitions.Add(new RowDefinition(GridLength.Star));
            for (var c = 0; c < Keys[r].Length; c++)
            {
                if (r == 0)
                    this.keypad.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
                this.keypad.Children.Add(this.Key(Keys[r][c], out var label).At(row: r, column: c));
                this.keyLabels.Add(label);
                if (Keys[r][c] == "AC")
                    this.clear = label;
            }
        }
        this.clear ??= new Label();
        this.Children.Add(new VerticalStackLayout
        {
            Spacing = CalculatorLayout.Spacing,
            VerticalOptions = LayoutOptions.Start,
            Children = { this.screen, this.keypad }
        }.At(column: 0));

        ScrollView? tape = null;
        if (open)
        {
            this.ColumnDefinitions = [new ColumnDefinition(new GridLength(5, GridUnitType.Star)), new ColumnDefinition(new GridLength(3, GridUnitType.Star))];
            this.tapeRows = new VerticalStackLayout { Spacing = 0, Padding = new Thickness(0, 0, Ui.Platform.ScrollBarRoom, 0) };
            tape = new ScrollView { Content = this.tapeRows };
            // The system can settle on scroll bars that take room only once there's a scroller on screen: asked again then.
            tape.SizeChanged += (_, _) => this.tapeRows.Padding = new Thickness(0, 0, Ui.Platform.ScrollBarRoom, 0);
            this.Children.Add(Ui.Card(tape, new Thickness(6, 4)).At(column: 1));
        }

        // As tall as the panel leaves it, however short or tall that's dragged: it's all keys, so there's always a use for it.
        GrowingList.Attach(this, () => Double.MaxValue, extra =>
        {
            this.SetHeight(CalculatorLayout.Height + extra, tape);
            return extra;
        }, least: CalculatorLayout.LeastHeight - CalculatorLayout.Height);
        this.SetHeight(CalculatorLayout.Height, tape);
        this.keypad.SizeChanged += (_, _) => this.FitText();

        this.Refresh();
        this.RefreshTape();
    }

    /// <summary>Shares a height between the display and the keys, with the tape as tall as the two together.</summary>
    void SetHeight(double height, ScrollView? tape)
    {
        this.screen.HeightRequest = CalculatorLayout.Display(height);
        this.keypad.HeightRequest = CalculatorLayout.Keypad(height);
        // Less its card's padding.
        tape?.HeightRequest = height - 8;
        this.FitText();
    }

    /// <summary>The text as big as the keys and the display have room for.</summary>
    void FitText()
    {
        if (this.keypad.Width <= 0)
            return;
        var size = CalculatorLayout.KeyText(this.keypad.Width, this.keypad.HeightRequest);
        foreach (var label in this.keyLabels.Where(k => k.FontSize != size))
            label.FontSize = size;
        this.FitAnswer();
    }

    void FitAnswer()
    {
        if (this.keypad.Width > 0)
            this.display.FontSize = CalculatorLayout.Answer(this.keypad.Width - 2 * ScreenPadding, this.screen.HeightRequest, this.display.Text?.Length ?? 0);
    }

    /// <summary>A key: operators in orange, the functions along the top lighter, digits darker.</summary>
    Border Key(string text, out Label label)
    {
        var op = text is "÷" or "×" or "−" or "+" or "=";
        var function = text is "AC" or "±" or "%" or "⌫";
        label = Ui.Label(text, 18, bold: op || function, color: op ? Colors.White : Ui.Text).Centered();
        label.VerticalOptions = LayoutOptions.Center;

        var key = new Border
        {
            AutomationId = text,
            StrokeThickness = 0,
            Stroke = Colors.White,
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            BackgroundColor = op ? Ui.Orange : function ? Ui.Separator : Ui.Raised,
            Content = label
        }.Pressable(() =>
        {
            this.Press(text);
            this.Refresh();
        });
        SemanticProperties.SetDescription(key, text switch
        {
            "⌫" => this.l.Delete,
            "±" => this.l.ChangeSign,
            "AC" => this.l.Clear,
            _ => text
        });
        if (op && text != "=")
            this.operators[text[0]] = key;
        return key;
    }

    void Press(string key)
    {
        var c = this.calculator;
        switch (key)
        {
            case "AC": c.Clear(); break;
            case "±": c.Negate(); break;
            case "%": c.Percent(); break;
            case "⌫": c.Backspace(); break;
            case ".": c.Point(); break;
            case "=":
                c.Equal();
                this.RefreshTape();
                break;
            case [var digit] when Char.IsDigit(digit): c.Digit(digit); break;
            default: c.Operator(key[0]); break;
        }
    }

    /// <summary>The display, the clear key's name and the waiting operator's ring.</summary>
    void Refresh()
    {
        var c = this.calculator;
        this.expression.Text = c.Expression;
        var shown = c.Display;
        this.display.Text = shown;
        this.FitAnswer();
        this.clear.Text = c.ClearsAll ? "AC" : "C";
        foreach (var (op, key) in this.operators)
            key.StrokeThickness = c.PendingOperator == op ? 2 : 0;
    }

    /// <summary>The tape, latest first. Picking a sum brings its answer back to the display.</summary>
    void RefreshTape()
    {
        if (this.tapeRows == null)
            return;

        this.tapeRows.Children.Clear();
        var tape = this.calculator.Tape;
        var header = new Grid
        {
            HeightRequest = 28,
            Padding = new Thickness(6, 0, 0, 0),
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { Ui.Caption(this.l.History).CenteredVertically().At(column: 0) }
        };
        if (tape.Count > 0)
            header.Children.Add(Ui.SymbolButton("trash", this.calculator.ClearTape, 10, Ui.Tertiary, this.l.ClearHistory, padding: new Thickness(5)).At(column: 1));
        this.tapeRows.Children.Add(header);

        if (tape.Count == 0)
        {
            var empty = Ui.Label(this.l.TapeEmpty, 11, color: Ui.Tertiary);
            empty.LineBreakMode = LineBreakMode.WordWrap;
            empty.MaxLines = 4;
            empty.Margin = new Thickness(6, 0);
            this.tapeRows.Children.Add(empty);
            return;
        }

        foreach (var item in tape)
        {
            var sum = Ui.Label(item.Expression, 11, color: Ui.Tertiary);
            sum.LineBreakMode = LineBreakMode.HeadTruncation;
            sum.HorizontalTextAlignment = TextAlignment.End;
            var answer = Ui.Label("= " + this.calculator.Format(item.Result), 15, bold: true, color: Ui.Text);
            answer.HorizontalTextAlignment = TextAlignment.End;
            answer.LineBreakMode = LineBreakMode.TailTruncation;
            var row = new Border
            {
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 7 },
                BackgroundColor = Colors.Transparent,
                HeightRequest = TapeRowHeight,
                Padding = new Thickness(6, 0),
                Content = new VerticalStackLayout { Spacing = 0, VerticalOptions = LayoutOptions.Center, Children = { sum, answer } }
            }.Pressable(() =>
            {
                this.calculator.Use(item);
                this.Refresh();
            });
            SemanticProperties.SetDescription(row, this.l.UseFormat(this.calculator.Format(item.Result)));
            this.tapeRows.Children.Add(row);
        }
    }
}

using Microsoft.Maui.Controls.Shapes;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// Unit conversion: the quantities down the left, the number typed and what it is in every other unit in
/// the middle, a keypad on the right (the notch never takes the keyboard). Keys redraw the numbers in
/// place; picking a quantity or a unit builds the tab again, since its lists change.
/// </summary>
sealed class UnitsTab : Grid
{
    const double KeyWidth = 46;
    const double KeyHeight = 34;
    const double KeySpacing = 6;
    const double TabHeight = 5 * KeyHeight + 4 * KeySpacing;
    const double QuantityWidth = 126;
    const double DisplayHeight = 58;

    static readonly string[][] Keys =
    [
        ["AC", "⌫", "±"],
        ["7", "8", "9"],
        ["4", "5", "6"],
        ["1", "2", "3"],
        ["0", ".", "copy"]
    ];

    readonly UnitsService units;
    readonly UnitsTabLocalized l;
    readonly Label display;
    readonly List<(UnitChoice Unit, Label Value)> results = [];

    public UnitsTab(UnitsService units, UnitsTabLocalized l)
    {
        this.units = units;
        this.l = l;
        this.ColumnSpacing = 12;
        this.HeightRequest = TabHeight;
        this.ColumnDefinitions = [new ColumnDefinition(QuantityWidth), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)];

        // The quantities: a list that scrolls, the chosen one lit.
        var quantities = new VerticalStackLayout { Spacing = 2 };
        foreach (var quantity in UnitsService.Quantities)
            quantities.Children.Add(QuantityRow(quantity, quantity == units.Quantity));
        var quantityScroll = new ScrollView { Content = quantities, HeightRequest = TabHeight - 8 };
        this.Children.Add(Ui.Card(quantityScroll, new Thickness(4)).At(column: 0));

        // The number as typed, in its unit.
        this.display = Ui.Label("", 26, bold: true);
        this.display.HorizontalTextAlignment = TextAlignment.End;
        this.display.LineBreakMode = LineBreakMode.HeadTruncation;
        var from = Ui.Label(units.From.Name, 11, color: Ui.Teal);
        from.HorizontalTextAlignment = TextAlignment.End;
        var screen = Ui.Card(new VerticalStackLayout { Spacing = 0, Children = { from, this.display } }, new Thickness(10, 6, 12, 6));
        screen.HeightRequest = DisplayHeight;

        // Every other unit: picking one types in it instead, carrying the number across.
        var list = new VerticalStackLayout { Spacing = 0 };
        foreach (var unit in units.Units.Where(u => !u.Unit.Equals(units.From.Unit)))
            list.Children.Add(this.ResultRow(unit));
        var resultScroll = new ScrollView { Content = list, HeightRequest = TabHeight - DisplayHeight - 8 - 8 };
        var results = Ui.Card(resultScroll, new Thickness(6, 4));
        this.Grows((quantityScroll, quantities), (resultScroll, list));

        this.Children.Add(new VerticalStackLayout { Spacing = 8, Children = { screen, results } }.At(column: 1));

        var keypad = new Grid { RowSpacing = KeySpacing, ColumnSpacing = KeySpacing, VerticalOptions = LayoutOptions.Start };
        for (var r = 0; r < Keys.Length; r++)
        {
            keypad.RowDefinitions.Add(new RowDefinition(KeyHeight));
            for (var c = 0; c < Keys[r].Length; c++)
            {
                if (r == 0)
                    keypad.ColumnDefinitions.Add(new ColumnDefinition(KeyWidth));
                keypad.Children.Add(this.Key(Keys[r][c]).At(row: r, column: c));
            }
        }
        this.Children.Add(keypad.At(column: 2));

        this.Refresh();
    }

    /// <summary>
    /// When the panel is dragged taller the tab grows with it, and both lists by as much, so their cards stay
    /// level with each other: as far as the longer list has more to show.
    /// </summary>
    void Grows(params (ScrollView Scroll, View Content)[] lists)
    {
        var heights = lists.Select(l => l.Scroll.HeightRequest).ToArray();
        double Hidden(int i)
        {
            var (scroll, content) = lists[i];
            var width = scroll.Width > 0 ? scroll.Width : QuantityWidth;
            return Math.Ceiling(content.Measure(width, Double.PositiveInfinity).Height - heights[i]);
        }
        GrowingList.Attach(this, () => Enumerable.Range(0, lists.Length).Max(Hidden), extra =>
        {
            this.HeightRequest = TabHeight + extra;
            for (var i = 0; i < lists.Length; i++)
                lists[i].Scroll.HeightRequest = heights[i] + extra;
            return extra;
        }, scrolls: true);
    }

    View QuantityRow(UnitQuantity quantity, bool selected)
    {
        var ink = selected ? Colors.Black : Ui.Text;
        var row = new HorizontalStackLayout
        {
            Spacing = 7,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                Ui.Symbol(quantity.Symbol, 12, selected ? Colors.Black : Ui.Teal),
                Ui.Label(quantity.Title, 12, bold: selected, color: ink)
            }
        };
        foreach (var label in row.Children.OfType<View>())
            label.VerticalOptions = LayoutOptions.Center;
        return new Border
        {
            AutomationId = $"units-{quantity.Name}",
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 7 },
            BackgroundColor = selected ? Ui.Teal : Colors.Transparent,
            HeightRequest = 26,
            Padding = new Thickness(8, 0),
            Content = row
        }.Pressable(() => this.units.Choose(quantity));
    }

    View ResultRow(UnitChoice unit)
    {
        var value = Ui.Label("", 13, bold: true);
        value.HorizontalTextAlignment = TextAlignment.End;
        value.LineBreakMode = LineBreakMode.HeadTruncation;
        this.results.Add((unit, value));

        var name = Ui.Label(unit.Name, 11, color: Ui.Secondary);
        name.LineBreakMode = LineBreakMode.TailTruncation;
        name.MaxLines = 1;
        var abbreviation = Ui.Label(unit.Abbreviation, 11, color: Ui.Tertiary);

        var copy = Ui.SymbolButton("doc.on.doc", () => this.units.Copy(unit), 10, Ui.Tertiary, this.l.Copy, padding: new Thickness(4));
        var grid = new Grid
        {
            AutomationId = $"unit-{unit.Id}",
            ColumnSpacing = 6,
            HeightRequest = 24,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto)],
            Children =
            {
                name.At(column: 0),
                value.At(column: 1),
                abbreviation.At(column: 2),
                copy.At(column: 3)
            }
        };
        foreach (var child in grid.Children.OfType<View>())
            child.VerticalOptions = LayoutOptions.Center;
        return new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 6 },
            BackgroundColor = Colors.Transparent,
            Padding = new Thickness(6, 0, 0, 0),
            Content = grid
        }.Pressable(() => this.units.Choose(unit));
    }

    Border Key(string text)
    {
        var function = text is "AC" or "⌫" or "±";
        View face = text == "copy"
            ? Ui.Symbol("doc.on.doc", 14, Colors.White)
            : Ui.Label(text, 15, bold: function, color: Ui.Text).Centered();
        face.HorizontalOptions = LayoutOptions.Center;
        face.VerticalOptions = LayoutOptions.Center;

        var key = new Border
        {
            AutomationId = text,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 9 },
            BackgroundColor = text == "copy" ? Ui.Teal.WithAlpha(0.55f) : function ? Ui.Separator : Ui.Raised,
            Content = face
        }.Pressable(() =>
        {
            if (text == "copy")
                this.units.Copy(this.units.From);
            else
                this.units.Press(text);
            this.Refresh();
        });
        SemanticProperties.SetDescription(key, text switch
        {
            "⌫" => this.l.Delete,
            "±" => this.l.ChangeSign,
            "AC" => this.l.Clear,
            "copy" => this.l.Copy,

            _ => text
        });
        return key;
    }

    /// <summary>The numbers, redrawn in place.</summary>
    void Refresh()
    {
        this.display.Text = this.units.Input;
        foreach (var (unit, value) in this.results)
            value.Text = this.units.Show(unit);
    }
}

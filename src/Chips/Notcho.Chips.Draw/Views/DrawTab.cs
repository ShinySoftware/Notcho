using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// The Draw tab: a button for each tool turned on in Settings, in its own colour (the notch folds away and the next drag
/// draws with it, until a right click or Esc), then Clear, each with its key beneath it. With nothing turned on, a way to
/// Settings to turn some on.
/// </summary>
/// <remarks>Built again whole whenever the tool drawing, what's drawn or the tools change.</remarks>
sealed class DrawTab : VerticalStackLayout
{
    /// <summary>The colours Settings offers for a tool, bright enough to read on a slide whatever's on it, with black and white.</summary>
    public static readonly IReadOnlyList<(string Name, Color Color)> Swatches =
    [
        ("Red", Color.FromArgb("#FF3B30")),
        ("Orange", Color.FromArgb("#FF9F0A")),
        ("Yellow", Color.FromArgb("#FFD60A")),
        ("Green", Color.FromArgb("#30D158")),
        ("Blue", Color.FromArgb("#0A84FF")),
        ("Pink", Color.FromArgb("#FF375F")),
        ("White", Colors.White),
        ("Black", Colors.Black)
    ];

    /// <summary>Tiles to a row; more tools wrap onto another.</summary>
    const int Columns = 5;

    readonly DrawService draw;
    readonly ChipTabHost host;
    readonly DrawTabLocalized l;

    public DrawTab(DrawService draw, ChipTabHost host, DrawTabLocalized l)
    {
        this.draw = draw;
        this.host = host;
        this.l = l;
        this.Spacing = 10;

        var tiles = draw.ToolsOn.Select(this.ToolButton).ToList();
        if (draw.ClearOn)
            tiles.Add(this.ClearButton());
        if (tiles.Count == 0)
        {
            this.Children.Add(TabParts.Empty("scribble.variable", Ui.Pink, l.Title, l.NoTools, l.ChooseTools, host.OpenSettings));
            return;
        }

        this.Children.Add(Grid(tiles));
        this.Children.Add(this.Footer());
    }

    static Grid Grid(IReadOnlyList<Border> tiles)
    {
        var grid = new Grid { ColumnSpacing = 8, RowSpacing = 8 };
        for (var c = 0; c < Columns; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        for (var r = 0; r < (tiles.Count + Columns - 1) / Columns; r++)
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (var i = 0; i < tiles.Count; i++)
            grid.Children.Add(tiles[i].At(row: i / Columns, column: i % Columns));
        return grid;
    }

    Border ToolButton(DrawToolEntry tool)
    {
        var active = this.draw.Active == tool.Id;
        var ink = active ? Contrast(tool.Colour) : Ui.Text;
        var name = this.draw.NameOf(tool, this.KindName);
        var button = this.Tile($"Draw {tool.Id}", Symbol(tool.Type), name, DrawService.KeyOwner(tool.Id), active ? tool.Colour : Ui.Raised, ink, active ? ink : tool.Colour, active ? ink : Ui.Tertiary);
        ToolTipProperties.SetText(button, active ? this.l.StopHint : this.l.StartHint);
        return button.Pressable(() =>
        {
            // The notch would sit under the overlay: it folds away so the drag starts on whatever's being shown.
            if (this.draw.Active != tool.Id)
                this.host.FoldAway();
            this.draw.Toggle(tool.Id);
        });
    }

    /// <summary>Clear, red while there's something to take away.</summary>
    Border ClearButton()
    {
        var drawn = this.draw.HasDrawing;
        var button = this.Tile("Draw Clear", "trash", this.l.Clear, DrawService.ClearOwner, Ui.Raised, drawn ? Ui.Text : Ui.Secondary, drawn ? Ui.Red : Ui.Tertiary, Ui.Tertiary);
        ToolTipProperties.SetText(button, this.l.ClearHint);
        return button.Pressable(this.draw.Clear);
    }

    /// <summary>A tile: a symbol over a name, and the owner's key beneath (blank when it has none, so the tiles line up).</summary>
    Border Tile(string id, string symbolName, string text, string owner, Color background, Color ink, Color symbolColour, Color keyColour)
    {
        var binding = KeyBinding.Find(this.draw.KeyFor(owner));
        var name = Ui.Label(text, 12, bold: true, color: ink).Centered();
        name.LineBreakMode = LineBreakMode.TailTruncation;
        name.MaxLines = 1;
        var key = Ui.Label(binding?.DisplayName(OperatingSystem.IsMacOS()) ?? " ", 10, color: keyColour).Centered();
        var symbol = Ui.Symbol(symbolName, 22, symbolColour);
        symbol.HorizontalOptions = LayoutOptions.Center;
        var tile = new Border
        {
            AutomationId = id,
            StrokeThickness = 0,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 12 },
            BackgroundColor = background,
            Padding = new Thickness(4, 10, 4, 8),
            Content = new VerticalStackLayout { Spacing = 4, Children = { symbol, name, key } }
        };
        SemanticProperties.SetDescription(tile, text);
        return tile;
    }

    View Footer()
    {
        // Plain text, wrapped: a caption is one upper case line, and the hint is a sentence or two.
        var hint = Ui.Label(this.draw.Active != null ? this.l.DrawingHint : this.l.Hint, 11, color: Ui.Secondary);
        hint.LineBreakMode = LineBreakMode.WordWrap;
        hint.MaxLines = 3;
        hint.VerticalOptions = LayoutOptions.Center;
        var gear = Ui.SymbolButton("gearshape.fill", () => this.host.OpenSettings(), 13, Ui.Secondary, this.l.Settings, Ui.Raised, new Thickness(7, 5));
        return new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { hint.At(column: 0), gear.At(column: 1) }
        };
    }

    string KindName(DrawTool tool) => tool switch
    {
        DrawTool.Arrow => this.l.Arrow,
        DrawTool.Pen => this.l.Pen,
        DrawTool.Circle => this.l.Circle,
        _ => this.l.Rectangle
    };

    public static string Symbol(DrawTool tool) => tool switch
    {
        DrawTool.Arrow => "arrow.up.right",
        DrawTool.Pen => "scribble",
        DrawTool.Circle => "circle",
        _ => "rectangle"
    };

    /// <summary>Black on a light colour, white on a dark one: the selected tool's name stays readable on its colour.</summary>
    static Color Contrast(Color colour) => 0.2126 * colour.Red + 0.7152 * colour.Green + 0.0722 * colour.Blue > 0.6 ? Colors.Black : Colors.White;
}

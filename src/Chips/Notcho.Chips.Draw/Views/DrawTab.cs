using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// The Draw tab: a button for each tool turned on in Settings, in its own colour (the notch folds away and the next drag
/// draws with it or, for the ruler, measures; or a pointer tool follows the pointer, until a right click or Esc), then Clear, each with its key beneath
/// it, and showing keys and clicks. With no tool turned on, the hint beneath says to turn some on in Settings; anything a
/// tool needs allowed (the magnifier's Screen Recording, Accessibility for keys) is said above it, with a way to allow it.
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
        // Showing keys and clicks is always there to turn on; with no tool on, the hint beneath says where they are.
        tiles.Add(this.ShowInputButton());

        this.Children.Add(Grid(tiles));
        if (draw.MagnifierNeedsAccess)
            this.Children.Add(this.Warning(draw.OnlyBlurNeedsAccess ? l.BlurAccess : l.MagnifierAccess, l.Allow, () => _ = draw.RequestMagnifierAccessAsync()));
        if (draw.ShowInputOn && draw.HasKeys && !draw.IsShowingKeys)
            this.Children.Add(this.Warning(l.KeysNeedAccess, l.Allow, draw.RequestTrust));
        this.Children.Add(this.Footer(tiles.Count == 1));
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
        // A spotlight or magnifier shows no colour of its own: it's lit in the tab's blue.
        var colour = tool.Type.HasColour() ? tool.Colour : Ui.Blue;
        var ink = active ? Contrast(colour) : Ui.Text;
        var name = this.draw.NameOf(tool, this.KindName);
        var button = this.Tile($"Draw {tool.Id}", Symbol(tool.Type), name, DrawService.KeyOwner(tool.Id), active ? colour : Ui.Raised, ink, active ? ink : colour, active ? ink : Ui.Tertiary);
        ToolTipProperties.SetText(button, active ? this.l.StopHint : this.l.StartHint);
        return button.Pressable(() =>
        {
            // A magnifier that can't see the screen asks to, rather than folding the notch away for nothing.
            if (tool.Type.SeesScreen() && !this.draw.CanMagnify)
            {
                _ = this.draw.RequestMagnifierAccessAsync();
                return;
            }
            // The notch would sit under the overlay: it folds away so the drag starts on whatever's being shown.
            if (this.draw.Active != tool.Id)
                this.host.FoldAway();
            this.draw.Toggle(tool.Id);
        });
    }

    /// <summary>Showing keys and clicks: lit while it's on. Not a tool, so it has no key beneath.</summary>
    Border ShowInputButton()
    {
        var on = this.draw.ShowInputOn;
        var ink = on ? Contrast(Ui.Pink) : Ui.Text;
        var button = this.Tile("Draw ShowInput", "keyboard", this.l.ShowInput, null, on ? Ui.Pink : Ui.Raised, ink, on ? ink : Ui.Pink, Ui.Tertiary);
        ToolTipProperties.SetText(button, on ? this.l.HideInputHint : this.l.ShowInputHint);
        return button.Pressable(() => this.draw.SetShowInput(!this.draw.ShowInputOn));
    }

    /// <summary>Something a tool needs that isn't allowed yet, with the way to allow it.</summary>
    View Warning(string text, string action, Action tapped)
    {
        var label = Ui.Label(text, 11, color: Ui.Secondary);
        label.LineBreakMode = LineBreakMode.WordWrap;
        label.MaxLines = 3;
        label.VerticalOptions = LayoutOptions.Center;
        var icon = Ui.Symbol("lock.fill", 12, Ui.Orange);
        icon.VerticalOptions = LayoutOptions.Center;
        return new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { icon.At(column: 0), label.At(column: 1), Ui.Chip(action, tapped, selected: true).At(column: 2) }
        };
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
    Border Tile(string id, string symbolName, string text, string? owner, Color background, Color ink, Color symbolColour, Color keyColour)
    {
        var binding = owner == null ? null : KeyBinding.Find(this.draw.KeyFor(owner));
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

    /// <summary>What to do now (or, with no tool on, where to turn some on), and the way to Settings.</summary>
    View Footer(bool noTools)
    {
        var active = this.draw.Active is { } id ? this.draw.Find(id) : null;
        var modifier = OperatingSystem.IsMacOS() ? "⌥" : "Ctrl";
        var text = active switch
        {
            { Type: DrawTool.Magnifier } when this.draw.IsPinned => this.l.PinnedHint,
            { Type: DrawTool.Magnifier } => this.l.MagnifyingHintFormat(modifier),
            { Type: DrawTool.Ruler } => this.l.MeasuringHint,
            { FollowsPointer: true } => this.l.PointingHint,
            not null => this.l.DrawingHint,
            _ when noTools => this.l.NoTools,
            _ => this.l.Hint
        };
        // Plain text, wrapped: a caption is one upper case line, and the hint is a sentence or two.
        var hint = Ui.Label(text, 11, color: Ui.Secondary);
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
        DrawTool.Spotlight => this.l.Spotlight,
        DrawTool.Magnifier => this.l.Magnifier,
        DrawTool.Laser => this.l.Laser,
        DrawTool.Ruler => this.l.Ruler,
        DrawTool.Locate => this.l.Locate,
        DrawTool.Highlighter => this.l.Highlighter,
        DrawTool.Steps => this.l.Steps,
        DrawTool.Blur => this.l.Blur,
        DrawTool.Text => this.l.Text,
        DrawTool.Confetti => this.l.Confetti,
        DrawTool.Nachos => this.l.Nachos,
        DrawTool.Fireworks => this.l.Fireworks,
        _ => this.l.Rectangle
    };

    public static string Symbol(DrawTool tool) => tool switch
    {
        DrawTool.Arrow => "arrow.up.right",
        DrawTool.Pen => "scribble",
        DrawTool.Circle => "circle",
        DrawTool.Spotlight => "flashlight.on.fill",
        DrawTool.Magnifier => "plus.magnifyingglass",
        DrawTool.Laser => "laser.burst",
        DrawTool.Ruler => "ruler",
        DrawTool.Locate => "scope",
        DrawTool.Highlighter => "highlighter",
        DrawTool.Steps => "list.number",
        DrawTool.Blur => "eye.slash",
        DrawTool.Text => "textformat",
        DrawTool.Confetti => "sparkles",
        DrawTool.Nachos => "triangle.fill",
        DrawTool.Fireworks => "fireworks",
        _ => "rectangle"
    };

    /// <summary>Black on a light colour, white on a dark one: the selected tool's name stays readable on its colour.</summary>
    static Color Contrast(Color colour) => 0.2126 * colour.Red + 0.7152 * colour.Green + 0.0722 * colour.Blue > 0.6 ? Colors.Black : Colors.White;
}

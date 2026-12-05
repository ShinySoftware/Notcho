using Microsoft.Maui.Controls.Shapes;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// What a <see cref="NotchItem"/> builds its part of the closed notch with: the notch's sizes and pieces, so every
/// chip's parts look alike, and the texts it updates in place every second.
/// </summary>
public sealed class PeekKit
{
    public const double RightTextSize = 12;
    public const double RightSpacing = 4;
    public const double WingSpacing = 8;
    public const double BadgeSymbolSize = 11;
    public const double ReadingTagSize = 9;
    public const double ReadingSymbolSize = 10;
    public const double ReadingSpacing = 3;
    /// <summary>
    /// Room past a text's measured width: a native label pads its text a little (AppKit's line fragment padding), so
    /// one sized to the bare measure cuts off its last letter.
    /// </summary>
    const double TextSlack = 4;

    readonly List<Action> ticks = [];
    readonly List<Action> follows = [];

    /// <param name="pressed">A button on the notch was clicked, before it acts: so the notch can tell it from a click on itself.</param>
    /// <param name="clickToOpen">The notch opens on a click (Settings): only then are buttons shown on it.</param>
    public PeekKit(Action pressed, bool clickToOpen)
    {
        this.Pressed = pressed;
        this.ClickToOpen = clickToOpen;
    }

    /// <summary>The notch opens on a click rather than a hover, as asked in Settings: only then do parts carry buttons.</summary>
    public bool ClickToOpen { get; }

    /// <summary>Call before a button on a part acts (the music buttons), so the click isn't also taken as one on the notch.</summary>
    public Action Pressed { get; }

    /// <summary>What the part updates every second, in place (see <see cref="Tick(Label, Func{string})"/>).</summary>
    public IReadOnlyList<Action> Ticks => this.ticks;

    /// <summary>The label's text read again every second: a length, a speed, a reading.</summary>
    public void Tick(Label label, Func<string> text) => this.ticks.Add(() => label.Text = text());

    /// <summary>Something done every second while the part shows.</summary>
    public void Tick(Action tick) => this.ticks.Add(tick);

    /// <summary>
    /// What the part updates whenever the notch's clock ticks, without asking it to tick every second: a meeting's
    /// minutes to go. A countdown's seconds come from its chip saying it needs seconds.
    /// </summary>
    public IReadOnlyList<Action> Follows => this.follows;

    /// <summary>Something done whenever the notch's clock ticks, every second or every minute.</summary>
    public void Follow(Action follow) => this.follows.Add(follow);

    /// <summary>A symbol alone, as a part.</summary>
    public static Image Glyph(string symbol, Color color)
    {
        var image = Ui.Symbol(symbol, BadgeSymbolSize, color);
        image.VerticalOptions = LayoutOptions.Center;
        return image;
    }

    /// <summary>A symbol alone, as a part with its width.</summary>
    public static PeekPart GlyphPart(string symbol, Color color) => new(Glyph(symbol, color), Ui.SymbolBox(BadgeSymbolSize));

    public static View Badge(string symbol, Color color, string text, Color ink, out double width, string? widest = null)
        => Badge(symbol, color, text, ink, out width, out _, widest);

    /// <summary>
    /// A symbol and a short text after it ("3", "85%"). <paramref name="widest"/> is the widest the text can grow to
    /// while ticking in place, which doesn't rebuild the wing.
    /// </summary>
    public static View Badge(string symbol, Color color, string text, Color ink, out double width, out Label label, string? widest = null)
    {
        var textWidth = TextWidth(widest ?? text);
        label = Text(text, RightTextSize, ink, textWidth);
        label.VerticalOptions = LayoutOptions.Center;
        width = Ui.SymbolBox(BadgeSymbolSize) + RightSpacing + textWidth;
        return new HorizontalStackLayout { Spacing = RightSpacing, VerticalOptions = LayoutOptions.Center, Children = { Glyph(symbol, color), label } };
    }

    /// <summary>A badge as a part.</summary>
    public static PeekPart BadgePart(string symbol, Color color, string text, Color ink, string? widest = null)
    {
        var view = Badge(symbol, color, text, ink, out var width, widest);
        return new PeekPart(view, width);
    }

    /// <summary>A badge as a part, its text read again every second.</summary>
    public PeekPart TickingBadge(string symbol, Color color, Func<string> text, Color ink, string? widest = null)
    {
        var view = Badge(symbol, color, text(), ink, out var width, out var label, widest);
        this.Tick(label, text);
        return new PeekPart(view, width);
    }

    /// <summary>A symbol (multicoloured, or tinted) and a text after it: what the right end of the wing shows.</summary>
    public static PeekPart RightEnd(string symbol, bool multicolor, string text, Color color, out Label label)
    {
        label = Text(text, RightTextSize, color, TextWidth(text));
        var part = new HorizontalStackLayout
        {
            Spacing = RightSpacing,
            VerticalOptions = LayoutOptions.Center,
            Children = { multicolor ? Ui.Symbol(symbol, 12, multicolor: true) : Ui.Symbol(symbol, 11, color), label }
        };
        return new PeekPart(part, RightTextSize + RightSpacing + label.WidthRequest);
    }

    /// <summary>A count for a badge: 99+ past 99, so it stays small.</summary>
    public static string Badged(int n) => n > 99 ? "99+" : n.ToString();

    /// <summary>
    /// The room a wing's bold text needs as the platform will draw it. Every digit is measured as an 8, the widest,
    /// so a text ticking in place (which doesn't rebuild the wing) never outgrows the width it was given.
    /// </summary>
    public static double TextWidth(string text, double size = RightTextSize)
    {
        var widest = new string(text.Select(c => char.IsAsciiDigit(c) ? '8' : c).ToArray());
        return Math.Ceiling(Ui.Platform.TextWidth(widest, size, bold: true)) + TextSlack;
    }

    /// <summary>A wing's bold text at the width it was measured to. Never cut short with an ellipsis.</summary>
    public static Label Text(string text, double size, Color color, double width)
    {
        var label = Ui.Label(text, size, bold: true, color: color, width: width);
        label.LineBreakMode = LineBreakMode.NoWrap;
        return label;
    }

    /// <summary>"4.1 MB/s": a speed, short.</summary>
    public static string Speed(double bytesPerSecond)
    {
        string[] units = ["B/s", "KB/s", "MB/s", "GB/s"];
        var value = bytesPerSecond;
        var unit = 0;
        while (value >= 1000 && unit < units.Length - 1)
        {
            value /= 1000;
            unit++;
        }
        return unit == 0 ? $"{value:0} {units[0]}" : value >= 100 ? $"{value:0} {units[unit]}" : $"{value:0.#} {units[unit]}";
    }
}

/// <summary>The sizes a plate's parts are drawn at, for the plate's size.</summary>
public sealed record PlateMetrics(double Height, double Tile, double Art, double Title, double Sub, double Symbol, double Spacing, double Radius, double Corner, double Spark)
{
    /// <summary>A second line under a tile's main text (an artist, a high and low): room for it from Medium up.</summary>
    public bool TwoLines => this.Tile >= 44;

    /// <summary>The padding round the tiles, inside the plate.</summary>
    public double Inset => (this.Height - this.Tile) / 2;
}

/// <summary>
/// What a <see cref="NotchItem"/> builds its plate tile with: the plate's sizes and pieces, so every chip's tiles look
/// alike, and what it updates in place every second.
/// </summary>
public sealed class PlateKit
{
    readonly List<Action> ticks = [];
    readonly Action<string, View> openTab;

    /// <param name="openTab">Opens a tab from a tile (the notch, or a window by the plate), from where the tile is.</param>
    public PlateKit(PlateMetrics metrics, bool tileBackgrounds, Action<string, View> openTab, Action openSettings)
    {
        this.M = metrics;
        this.TileBackgrounds = tileBackgrounds;
        this.openTab = openTab;
        this.OpenSettings = openSettings;
    }

    public PlateMetrics M { get; }

    public bool TileBackgrounds { get; }

    public Action OpenSettings { get; }

    public IReadOnlyList<Action> Ticks => this.ticks;

    /// <summary>Something done every second while the tile shows.</summary>
    public void Tick(Action tick) => this.ticks.Add(tick);

    public void OpenTab(string tab, View from) => this.openTab(tab, from);

    /// <summary>How wide a title may run before it's cut short.</summary>
    public double TitleWidth => this.M.Tile >= 60 ? 200 : this.M.TwoLines ? 160 : 120;

    /// <summary>A tile for <paramref name="item"/>, opening its tab when clicked unless <paramref name="tap"/> says otherwise.</summary>
    public Border Tile(NotchItem item, View body, Action? tap = null, params View[] buttons)
        => this.Tile(item.Id, item.Name, item.Tab, body, tap, buttons);

    /// <summary>
    /// A tile: a rounded card (or bare, with tile backgrounds off) holding the part that's clicked and, after it, any
    /// buttons of its own, which are clicked apart from the tile.
    /// </summary>
    public Border Tile(string id, string name, string? tab, View body, Action? tap = null, params View[] buttons)
    {
        var face = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = this.M.Radius - 2 },
            BackgroundColor = Colors.Transparent,
            Padding = new Thickness(4, 0),
            VerticalOptions = LayoutOptions.Fill,
            Content = body
        };
        var opens = tap ?? (tab is { } t ? () => this.openTab(t, face) : null);
        if (opens != null)
            face.Pressable(opens);

        View content = face;
        if (buttons.Length > 0)
        {
            var stack = new HorizontalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center, Children = { face } };
            foreach (var button in buttons)
                stack.Children.Add(button);
            content = stack;
        }

        var tile = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = this.M.Radius },
            BackgroundColor = this.TileBackgrounds ? Colors.White.WithAlpha(0.08f) : Colors.Transparent,
            HeightRequest = this.M.Tile,
            Padding = new Thickness(this.TileBackgrounds ? 6 : 2, 0),
            VerticalOptions = LayoutOptions.Center,
            Content = content
        };
        ToolTipProperties.SetText(tile, name);
        SemanticProperties.SetDescription(tile, name);
        tile.AutomationId = $"Plate-{id}";
        return tile;
    }

    /// <summary>A main text with a smaller one under it (from Medium up), stacked and centred.</summary>
    public View Lines(Label main, Label? sub)
    {
        var stack = new VerticalStackLayout { Spacing = 0, VerticalOptions = LayoutOptions.Center, Children = { main } };
        if (sub != null && this.M.TwoLines)
            stack.Children.Add(sub);
        return stack;
    }

    public Label Main(string text, Color? color = null, double width = -1)
    {
        var label = Ui.Label(text, this.M.Title, bold: true, color: color ?? Ui.Text, width: width);
        label.LineBreakMode = LineBreakMode.TailTruncation;
        label.MaxLines = 1;
        return label;
    }

    public Label Sub(string text, Color? color = null, double width = -1)
    {
        var label = Ui.Label(text, this.M.Sub, color: color ?? Ui.Secondary, width: width);
        label.LineBreakMode = LineBreakMode.TailTruncation;
        label.MaxLines = 1;
        return label;
    }

    /// <summary>A symbol, then text: the shape most tiles take.</summary>
    public View Row(View lead, View text) => new HorizontalStackLayout { Spacing = this.M.Spacing, VerticalOptions = LayoutOptions.Center, Children = { lead, text } };

    public Image Symbol(string symbol, Color color, bool multicolor = false) => Ui.Symbol(symbol, this.M.Symbol, color, multicolor);

    /// <summary>The widest a text that ticks in place can grow to, so the tile never outgrows the room it was given.</summary>
    public double Widest(string sample, double size, bool bold = true)
    {
        var widest = new string(sample.Select(ch => char.IsAsciiDigit(ch) ? '8' : ch).ToArray());
        return Math.Ceiling(Ui.Platform.TextWidth(widest, size, bold)) + 4;
    }

    public static View Centre(View view)
    {
        view.HorizontalOptions = LayoutOptions.Center;
        return view;
    }
}

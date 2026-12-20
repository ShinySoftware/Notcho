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
    /// <summary>Between the pieces of a part that aren't an icon and its text (a team's logo and the score).</summary>
    public const double RightSpacing = 4;
    /// <summary>
    /// Between a part's icon and its text: the icon's box has a little air round its glyph already, so this reads
    /// as the same gap as <see cref="RightSpacing"/>.
    /// </summary>
    public const double IconSpacing = 2;
    public const double WingSpacing = 8;
    /// <summary>
    /// Every icon on the closed notch is drawn at this one size, the same as its text, so icons and numbers share a
    /// height and a weight across every part.
    /// </summary>
    public const double IconSize = RightTextSize;
    /// <summary>A reading's short name ("CPU") in its pill.</summary>
    public const double TagSize = 8;
    /// <summary>The pill round a reading's short name: as tall as an icon's glyph.</summary>
    const double TagHeight = 13;
    /// <summary>Either side of a reading's short name, inside its pill.</summary>
    const double TagPadding = 3;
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

    /// <summary>The room an icon takes along the notch.</summary>
    public static double IconWidth => Ui.SymbolBox(IconSize);

    /// <summary>
    /// An icon, drawn the one way every part's are: at <see cref="IconSize"/>, every layer at full strength, so none
    /// turns to murk against black, a colour or glass. A filled shape with a glyph cut into it
    /// (<c>arrow.down.circle.fill</c>, <c>arrow.up.doc.fill</c>, <c>exclamationmark.triangle.fill</c>) is the tint with
    /// the glyph in white, or in black on a light tint; anything else is flat in the tint.
    /// <paramref name="multicolor"/> draws the symbol's own colours instead (the weather's).
    /// </summary>
    public static Image Icon(string symbol, Color tint, bool multicolor = false)
    {
        var box = IconWidth;
        var image = new Image { WidthRequest = box, HeightRequest = box, Aspect = Aspect.AspectFit, VerticalOptions = LayoutOptions.Center };
        SetIcon(image, symbol, tint, multicolor);
        return image;
    }

    /// <summary>Swaps an <see cref="Icon"/>'s symbol or tint in place, doing nothing when it already shows them.</summary>
    public static void SetIcon(Image image, string symbol, Color tint, bool multicolor = false)
    {
        var key = $"peek|{symbol}|{tint.ToArgbHex(true)}|{multicolor}";
        if (image.StyleId == key)
            return;
        image.StyleId = key;
        image.Source = multicolor
            ? Ui.SymbolSource(symbol, IconSize, tint, multicolor: true)
            : Ui.PaletteSource(symbol, IconSize, HasCutOut(symbol) ? CutOutInk(tint) : tint, tint);
    }

    /// <summary>
    /// Whether a symbol is a filled shape with a glyph cut into it, by SF Symbols' naming: the glyph, then the shape
    /// (<c>circle</c>, <c>square</c>, <c>doc</c>, <c>triangle</c>, <c>shield</c>), then <c>fill</c>.
    /// </summary>
    public static bool HasCutOut(string symbol)
        => symbol.EndsWith(".circle.fill", StringComparison.Ordinal)
            || symbol.EndsWith(".square.fill", StringComparison.Ordinal)
            || symbol.EndsWith(".doc.fill", StringComparison.Ordinal)
            || symbol.EndsWith(".triangle.fill", StringComparison.Ordinal)
            || symbol.EndsWith(".shield.fill", StringComparison.Ordinal);

    /// <summary>
    /// The glyph cut into a tinted shape: white, or black where the tint is too light for white to show (the yellow,
    /// the teal), by the tint's relative luminance.
    /// </summary>
    public static Color CutOutInk(Color tint) => IsLight(tint) ? Colors.Black : Colors.White;

    static bool IsLight(Color tint) => 0.2126 * Linear(tint.Red) + 0.7152 * Linear(tint.Green) + 0.0722 * Linear(tint.Blue) > 0.5;

    /// <summary>An sRGB channel in linear light, as relative luminance is reckoned.</summary>
    static double Linear(float c) => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);

    /// <summary>An icon alone, as a part.</summary>
    public static PeekPart GlyphPart(string symbol, Color color) => new(Icon(symbol, color), IconWidth);

    public static View Badge(string symbol, Color color, string text, Color ink, out double width, string? widest = null)
        => Badge(symbol, color, text, ink, out width, out _, widest);

    /// <summary>
    /// An icon and a short text after it ("3", "85%"). <paramref name="widest"/> is the widest the text can grow to
    /// while ticking in place, which doesn't rebuild the wing.
    /// </summary>
    public static View Badge(string symbol, Color color, string text, Color ink, out double width, out Label label, string? widest = null)
        => Row(Icon(symbol, color), text, ink, out width, out label, widest);

    /// <summary>
    /// A lead (an <see cref="Icon"/>, a <see cref="Tag"/>) and a short text after it, hard by it: the room for a wider
    /// text trails after it, not between them.
    /// </summary>
    public static View Row(View lead, string text, Color ink, out double width, out Label label, string? widest = null)
    {
        var textWidth = TextWidth(widest ?? text);
        label = Text(text, RightTextSize, ink, textWidth);
        label.VerticalOptions = LayoutOptions.Center;
        width = (lead.WidthRequest > 0 ? lead.WidthRequest : IconWidth) + IconSpacing + textWidth;
        return new HorizontalStackLayout { Spacing = IconSpacing, VerticalOptions = LayoutOptions.Center, Children = { lead, label } };
    }

    /// <summary>The text after a part's main one, where there's room for more: a size smaller and quieter.</summary>
    public const double MoreTextSize = 11;

    /// <summary>A part with more after it: the high and low, a song's name. Cut short past <paramref name="most"/>.</summary>
    public static PeekPart More(PeekPart part, string text, out Label label, double most = 150, string? widest = null)
    {
        var width = Math.Min(TextWidth(widest ?? text, MoreTextSize), most);
        label = Ui.Label(text, MoreTextSize, bold: true, color: Ui.Secondary, width: width);
        label.LineBreakMode = LineBreakMode.TailTruncation;
        label.VerticalOptions = LayoutOptions.Center;
        return Beside(part, new PeekPart(label, width));
    }

    /// <summary>Two parts as one, side by side.</summary>
    public static PeekPart Beside(PeekPart first, PeekPart second)
    {
        var row = new HorizontalStackLayout { Spacing = RightSpacing, VerticalOptions = LayoutOptions.Center, Children = { first.View, second.View } };
        return new PeekPart(row, first.Width + RightSpacing + second.Width);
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

    /// <summary>An icon (multicoloured, or tinted) and a text after it: what the right end of the wing shows.</summary>
    /// <remarks>The text is white whatever the icon's tint: the colour is the icon's to carry.</remarks>
    public static PeekPart RightEnd(string symbol, bool multicolor, string text, Color color, out Label label)
    {
        var view = Row(Icon(symbol, color, multicolor), text, Ui.Text, out var width, out label);
        return new PeekPart(view, width);
    }

    /// <summary>
    /// A reading's short name ("CPU") where an icon would be: dark letters on a pill of its tint, as tall as an icon's
    /// glyph, so it weighs the same as the icons beside it.
    /// </summary>
    public static Border Tag(string text, Color tint)
    {
        var width = Math.Ceiling(Ui.Platform.TextWidth(text, TagSize, bold: true)) + 2 * TagPadding;
        return new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 3.5 },
            BackgroundColor = tint,
            Padding = 0,
            WidthRequest = width,
            HeightRequest = TagHeight,
            VerticalOptions = LayoutOptions.Center,
            Content = new Label
            {
                Text = text,
                FontSize = TagSize,
                FontAttributes = FontAttributes.Bold,
                TextColor = IsLight(tint) ? Color.FromRgba(0, 0, 0, 0.85) : Colors.White,
                HorizontalTextAlignment = TextAlignment.Center,
                VerticalTextAlignment = TextAlignment.Center,
                HorizontalOptions = LayoutOptions.Fill,
                VerticalOptions = LayoutOptions.Center,
                LineBreakMode = LineBreakMode.NoWrap
            }
        };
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

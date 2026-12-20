using Notcho.Chips;
using Microsoft.Maui.Controls.Shapes;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>The sizes a plate's parts are drawn at, for each <see cref="PlateSize"/>.</summary>
static class PlateSizes
{
    public static PlateMetrics For(PlateSize size) => size switch
    {
        PlateSize.Small => new(PlateLayout.Height(size), 36, 26, 12, 10, 14, 6, 9, 14, 34),
        PlateSize.Large => new(PlateLayout.Height(size), 62, 48, 15, 12, 22, 10, 14, 22, 64),
        _ => new(PlateLayout.Height(size), 48, 36, 13, 11, 18, 8, 12, 18, 48)
    };
}

/// <summary>What the plate is built from: its items, what it does when clicked, and how it looks.</summary>
/// <param name="Items">The tiles turned on, in Settings' order.</param>
/// <param name="Badges">What the notch shows whatever's turned on, which the plate shows after its tiles.</param>
/// <param name="StandIns">Items that fill in for a tile with nothing to show (the next meeting, for the timer).</param>
/// <param name="Vertical">On the left or right edge: the tiles stack down rather than running across.</param>
/// <param name="OpenTab">Opens a tile's tab, from where the tile is.</param>
public sealed record PlateContext(
    PlateSize Size,
    bool Floating,
    bool Vertical,
    NotchFill Fill,
    bool TileBackgrounds,
    IReadOnlyList<NotchItem> Items,
    IReadOnlyList<NotchItem> Badges,
    IReadOnlyList<NotchItem> StandIns,
    Action<string, View> OpenTab,
    Action OpenSettings,
    IDrawable? Cap = null,
    string CapKey = "");

/// <summary>
/// The Notcho Plate: a rounded bar of tiles, each a closed-notch item with room to say more, in the order set in
/// Settings ▸ Plate, then the badges the notch shows whatever's turned on, then a gear. The tiles run across along the
/// bottom or top of the screen, and stack down, each as wide as the widest, on the left or right. Built whole when what it
/// shows changes shape (see <see cref="Key"/>), and ticked in place every second otherwise.
/// </summary>
sealed class PlateView : ContentView, ILiveView
{
    static readonly PlateViewLocalized L = new(Strings.For<PlateView>());

    readonly PlateContext c;
    readonly PlateMetrics m;
    readonly PlateKit kit;
    readonly StackBase row;

    PlateView(PlateContext context)
    {
        this.c = context;
        this.m = PlateSizes.For(context.Size);
        this.kit = new PlateKit(this.m, context.TileBackgrounds, context.OpenTab, context.OpenSettings);
        this.row = context.Vertical
            ? new VerticalStackLayout { Spacing = this.m.Spacing, VerticalOptions = LayoutOptions.Center, HorizontalOptions = LayoutOptions.Fill }
            : new HorizontalStackLayout { Spacing = this.m.Spacing, VerticalOptions = LayoutOptions.Center, HorizontalOptions = LayoutOptions.Center };

        this.Build();

        this.Plate = new Border
        {
            StrokeThickness = 0,
            // Windows rounds the window itself, to its own radius: a rounder plate inside it left the backdrop showing at the corners.
            StrokeShape = new RoundRectangle { CornerRadius = OperatingSystem.IsWindows() ? 0 : this.m.Corner },
            Padding = context.Vertical ? new Thickness(this.m.Inset) : new Thickness(this.m.Inset, 0),
            Content = this.Capped(context)
        };
        // Across, the plate is as tall as its size; stacked down, it's as tall as its tiles and the window sets its width.
        if (!context.Vertical)
            this.Plate.HeightRequest = this.m.Height;
        Ui.Paint(this.Plate, context.Fill);
        this.Content = this.Plate;
    }

    /// <summary>
    /// The row, with what the plate wears along its top (see <see cref="INotchDressing.PlateCap"/>) under it: drawn once,
    /// taking no clicks, out past the padding to the plate's ends. Only across: a plate down a side wears nothing.
    /// </summary>
    View Capped(PlateContext context)
    {
        if (context.Cap is not { } cap || context.Vertical)
            return this.row;
        var grid = new Grid();
        grid.Children.Add(new GraphicsView
        {
            Drawable = cap,
            HeightRequest = CapDepth,
            VerticalOptions = LayoutOptions.Start,
            Margin = new Thickness(-this.m.Inset, 0),
            InputTransparent = true,
            BackgroundColor = Colors.Transparent
        });
        grid.Children.Add(this.row);
        return grid;
    }

    /// <summary>How deep a cap may be: the room above the tiles.</summary>
    const double CapDepth = 6;

    /// <summary>The plate's surface.</summary>
    public Border Plate { get; }

    /// <summary>What a floating plate is dragged by: a grip at its left end (its top, stacked down). Null when it isn't floating.</summary>
    public View? Grip { get; private set; }

    /// <summary>The row (or column) of tiles, measured for the plate's size.</summary>
    public View Tiles => this.row;

    /// <summary>The size the tiles want, padding included: the width across, or the width and height stacked down.</summary>
    /// <remarks>
    /// With room for the native labels' own padding, which the measure leaves out (AppKit's line fragment padding): a few
    /// points a tile, which over a row of them cut off the gear at the end. Stacked down, the tiles sit side by side
    /// with nothing, so it's room for one.
    /// </remarks>
    public Size WantedSize
    {
        get
        {
            if (!this.c.Vertical)
                return new Size(Math.Ceiling(this.row.Measure(double.PositiveInfinity, this.m.Height).Width + 2 * this.m.Inset + LabelSlack * this.row.Children.Count), this.m.Height);
            var column = this.row.Measure(double.PositiveInfinity, double.PositiveInfinity);
            return new Size(Math.Ceiling(column.Width + 2 * this.m.Inset + LabelSlack), Math.Ceiling(column.Height + 2 * this.m.Inset));
        }
    }

    /// <summary>Room a tile's labels need past their measure (see <see cref="WantedWidth"/>).</summary>
    const double LabelSlack = 6;

    public static PlateView Create(PlateContext context) => new(context);

    /// <summary>Everything a rebuild depends on. What ticks in place (a length, a reading, the clock) isn't in it.</summary>
    public static string Key(PlateContext c)
        => String.Join('|',
            c.Size, c.Floating, c.Vertical, c.Fill.Serialize(), c.TileBackgrounds, c.CapKey,
            String.Join(',', c.Items.Select(i => i.Id)), String.Join('|', c.Items.Select(i => i.Key)),
            String.Join(',', c.Badges.Select(i => i.Id)), String.Join('|', c.Badges.Select(i => i.Key)), String.Join('|', c.StandIns.Select(i => i.Key)));

    public void Tick()
    {
        foreach (var tick in this.kit.Ticks)
            tick();
    }

    void Build()
    {
        if (this.c.Floating)
        {
            var grip = Ui.Symbol("line.3.horizontal", this.m.Symbol * 0.7, Ui.Tertiary);
            this.Grip = this.c.Vertical
                ? new Grid { BackgroundColor = Colors.Transparent, HeightRequest = this.m.Symbol, HorizontalOptions = LayoutOptions.Fill, Children = { grip } }
                : new Grid { BackgroundColor = Colors.Transparent, WidthRequest = this.m.Symbol, HeightRequest = this.m.Tile, VerticalOptions = LayoutOptions.Center, Children = { grip } };
            ToolTipProperties.SetText(this.Grip, L.Drag);
            this.row.Children.Add(this.Grip);
        }

        var tiles = this.c.Items.Select(i => i.Plate(this.kit) ?? this.c.StandIns.Where(s => s.PlateStandsInFor == i.Id).Select(s => s.Plate(this.kit)).OfType<View>().FirstOrDefault()).OfType<View>().ToList();
        foreach (var tile in tiles)
            this.row.Children.Add(tile);
        var shown = tiles.Count;

        // What the notch shows whatever's turned on, as the notch does: the Deck's Remote, a model downloading, AirPlay.
        foreach (var badge in this.c.Badges.Select(i => i.Plate(this.kit)).OfType<View>())
            this.row.Children.Add(badge);

        if (shown == 0)
        {
            var empty = Ui.Label(L.Empty, this.m.Sub + 1, color: Ui.Secondary);
            empty.VerticalOptions = LayoutOptions.Center;
            empty.Margin = new Thickness(8, 0);
            this.row.Children.Add(empty);
        }

        var gear = Ui.SymbolButton("gearshape.fill", this.c.OpenSettings, this.m.Symbol * 0.7, Ui.Tertiary, L.Settings, padding: new Thickness(6));
        ToolTipProperties.SetText(gear, L.Settings);
        if (this.c.Vertical)
            gear.HorizontalOptions = LayoutOptions.Center;
        this.row.Children.Add(gear);
    }

}

using Notcho.Views;
using Notcho.Platform;

namespace Notcho.Pages;

/// <summary>
/// The arrangement in Settings ▸ Keyboard and Mouse: this computer's displays in the middle, at about the size they look,
/// and each other computer as a tile at its size, beside the edge it's put against. A tile is dragged onto a side (and
/// along it) to put the computer there; computers not put anywhere wait in a row underneath, to be dragged up. The side is
/// also a choice in the list under it, for anyone who'd rather not drag.
/// </summary>
sealed class KvmArrangement : AbsoluteLayout
{
    /// <summary>The height of the picture, and of the row of computers not put anywhere under it.</summary>
    const double PictureHeight = 220;
    const double WaitingHeight = 44;
    const double WaitingTile = 100;
    /// <summary>Kept clear around the picture, in the view's points.</summary>
    const double Margin = 12;
    /// <summary>The least two edges overlap by, in points, so a tile dragged half off still meets this computer.</summary>
    const double Overlap = 60;

    readonly KvmScreens home;
    readonly IReadOnlyList<Tile> tiles;
    readonly Action<string, KvmPlacement?> placed;
    readonly double width;
    double scale;
    Point origin;

    /// <summary>Another computer as the picture shows it: its id, its name, its size in points, and where it's put (null: nowhere).</summary>
    public sealed record Tile(string Id, string Name, Size Size, KvmPlacement? Place, bool Known);

    public KvmArrangement(KvmScreens home, IReadOnlyList<Tile> tiles, double width, string homeName, Action<string, KvmPlacement?> placed)
    {
        this.home = home;
        this.tiles = tiles;
        this.width = width;
        this.placed = placed;
        this.WidthRequest = width;
        this.HeightRequest = PictureHeight + (tiles.Any(t => t.Place == null) ? WaitingHeight : 0);
        this.Fit();
        this.Build(homeName);
    }

    /// <summary>Where each placed tile sits, in points, from this computer's bounds.</summary>
    Rect Placed(Tile tile) => KvmLayout.Beside(this.home, tile.Place!, new KvmScreens([new Rect(0, 0, tile.Size.Width, tile.Size.Height)]));

    /// <summary>The scale and origin that fit this computer and every placed tile in the picture.</summary>
    void Fit()
    {
        var all = this.tiles.Where(t => t.Place != null).Select(this.Placed).Aggregate(this.home.BoundsInPoints, (a, r) => a.Union(r));
        // Room for a tile beside any edge, so there's somewhere to drag one to.
        var widest = this.tiles.Select(t => Math.Max(t.Size.Width, t.Size.Height)).DefaultIfEmpty(0).Max() * 0.6;
        all = all.Union(this.home.BoundsInPoints.Inflate(widest, widest * 0.6));
        this.scale = Math.Min((this.width - Margin * 2) / all.Width, (PictureHeight - Margin * 2) / all.Height);
        this.origin = new Point(
            Margin + (this.width - Margin * 2 - all.Width * this.scale) / 2 - all.Left * this.scale,
            Margin + (PictureHeight - Margin * 2 - all.Height * this.scale) / 2 - all.Top * this.scale);
    }

    Rect ToView(Rect points) => new(this.origin.X + points.X * this.scale, this.origin.Y + points.Y * this.scale, points.Width * this.scale, points.Height * this.scale);

    Point ToPoints(Point view) => new((view.X - this.origin.X) / this.scale, (view.Y - this.origin.Y) / this.scale);

    void Build(string homeName)
    {
        var unitsPerPoint = this.home.UnitsPerPoint > 0 ? this.home.UnitsPerPoint : 1;
        foreach (var display in this.home.Displays)
        {
            var r = this.ToView(new Rect(display.X / unitsPerPoint, display.Y / unitsPerPoint, display.Width / unitsPerPoint, display.Height / unitsPerPoint));
            var screen = new Border
            {
                StrokeThickness = 1,
                Stroke = Ui.Separator,
                BackgroundColor = Ui.Raised,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 4 }
            };
            this.Add(screen, r);
        }
        var bounds = this.ToView(this.home.BoundsInPoints);
        var name = Ui.Label(homeName, 12, bold: true, color: Ui.Text).Centered();
        name.VerticalTextAlignment = TextAlignment.Center;
        this.Add(name, bounds);

        var waiting = 0;
        foreach (var tile in this.tiles)
        {
            Rect at;
            if (tile.Place != null)
            {
                at = this.ToView(this.Placed(tile));
            }
            else
            {
                at = new Rect(Margin + waiting * (WaitingTile + 8), PictureHeight + 6, WaitingTile, WaitingHeight - 12);
                waiting++;
            }
            this.Add(this.TileView(tile), at);
        }
    }

    void Add(View view, Rect at)
    {
        SetLayoutBounds((BindableObject)view, at);
        this.Children.Add(view);
    }

    View TileView(Tile tile)
    {
        var label = Ui.Label(tile.Name, 11, bold: true, color: Colors.White).Centered();
        label.VerticalTextAlignment = TextAlignment.Center;
        label.LineBreakMode = LineBreakMode.TailTruncation;
        var view = new Border
        {
            Content = label,
            StrokeThickness = 1,
            Stroke = tile.Known ? Ui.Blue : Ui.Secondary,
            BackgroundColor = tile.Known ? Ui.Blue.WithAlpha(0.55f) : Ui.Secondary.WithAlpha(0.3f),
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 4 },
            Padding = new Thickness(4, 0)
        };
        var pan = new PanGestureRecognizer();
        pan.PanUpdated += (_, e) => this.Dragged(view, tile, e);
        view.GestureRecognizers.Add(pan);
        return view;
    }

    void Dragged(View view, Tile tile, PanUpdatedEventArgs e)
    {
        switch (e.StatusType)
        {
            case GestureStatus.Running:
                view.TranslationX = e.TotalX;
                view.TranslationY = e.TotalY;
                break;
            case GestureStatus.Completed:
                var bounds = GetLayoutBounds((BindableObject)view);
                var dropped = new Rect(bounds.X + view.TranslationX, bounds.Y + view.TranslationY, bounds.Width, bounds.Height);
                this.placed(tile.Id, this.Drop(tile, dropped));
                break;
            case GestureStatus.Canceled:
                view.TranslationX = 0;
                view.TranslationY = 0;
                break;
        }
    }

    /// <summary>
    /// Where a tile dropped at <paramref name="dropped"/> (the view's points) goes: against the side of this computer its
    /// middle is furthest out past, at the place along it the tile's edge is, kept overlapping by a little. Dropped back
    /// in the row underneath, it's put nowhere.
    /// </summary>
    KvmPlacement? Drop(Tile tile, Rect dropped)
    {
        if (dropped.Center.Y > PictureHeight)
            return null;
        var h = this.home.BoundsInPoints;
        var middle = this.ToPoints(dropped.Center);
        var topLeft = this.ToPoints(dropped.Location);
        // How far past each side the middle is, as a share of this computer's size that way.
        var outX = middle.X < h.Center.X ? (h.Left - middle.X) / h.Width : (middle.X - h.Right) / h.Width;
        var outY = middle.Y < h.Center.Y ? (h.Top - middle.Y) / h.Height : (middle.Y - h.Bottom) / h.Height;
        var edge = outX >= outY
            ? middle.X < h.Center.X ? KvmEdge.Left : KvmEdge.Right
            : middle.Y < h.Center.Y ? KvmEdge.Top : KvmEdge.Bottom;
        var offset = edge.IsUpright()
            ? Math.Clamp(topLeft.Y - h.Top, Overlap - tile.Size.Height, h.Height - Overlap)
            : Math.Clamp(topLeft.X - h.Left, Overlap - tile.Size.Width, h.Width - Overlap);
        return new KvmPlacement(tile.Id, edge, offset);
    }

    /// <summary>A computer put on a side from the list: lined up with this computer's middle along it.</summary>
    public static KvmPlacement Centred(KvmScreens home, string id, Size size, KvmEdge edge)
    {
        var h = home.BoundsInPoints;
        var offset = edge.IsUpright() ? (h.Height - size.Height) / 2 : (h.Width - size.Width) / 2;
        return new KvmPlacement(id, edge, offset);
    }
}

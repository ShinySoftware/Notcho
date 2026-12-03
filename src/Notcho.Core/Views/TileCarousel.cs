using Microsoft.Maui.Layouts;

namespace Notcho.Views;

/// <summary>
/// Tiles of one width in columns, top to bottom then left to right, for a sideways-scrolling carousel.
/// How many rows, and how tall the tiles are, follow the height it's given: in a panel that grows to fit
/// its content (no height to fill) it's <see cref="DefaultRows"/> rows of <see cref="DefaultTileHeight"/>;
/// given a height, as many rows as fit, stretched to fill it, up to <see cref="MaxRows"/>.
/// </summary>
/// <remarks>The tiles are only measured and placed: nothing is rebuilt when the height changes.</remarks>
sealed class TileCarousel : Layout
{
    public double TileWidth { get; init; } = 140;
    public double DefaultTileHeight { get; init; } = 100;
    public double MinTileHeight { get; init; } = 72;
    public double MaxTileHeight { get; init; } = 140;
    public int DefaultRows { get; init; } = 2;
    public int MaxRows { get; init; } = 3;
    public double Spacing { get; init; } = 8;

    /// <summary>Columns that fit across without scrolling: tiles that fit in fewer rows than that take fewer.</summary>
    public int ColumnsShown { get; init; } = 4;

    /// <summary>The rows last laid out.</summary>
    public int Rows { get; private set; }

    /// <summary>The tile height last laid out.</summary>
    public double TileHeight { get; private set; }

    /// <summary>The rows or tile height changed with the height given: for tiles that fit more lines in a taller tile.</summary>
    public event EventHandler? Fitted;

    /// <summary>The width a column takes, with the gap after it: what a page of columns scrolls by.</summary>
    public double ColumnStep => this.TileWidth + this.Spacing;

    protected override ILayoutManager CreateLayoutManager() => new Manager(this);

    /// <summary>The rows and tile height for <paramref name="height"/> of room.</summary>
    public (int Rows, double TileHeight) Fit(double height, int count)
    {
        int rows;
        double tile;
        if (Double.IsInfinity(height) || Double.IsNaN(height) || height <= 0)
        {
            rows = this.DefaultRows;
            tile = this.DefaultTileHeight;
        }
        else
        {
            rows = Math.Clamp((int)Math.Floor((height + this.Spacing) / (this.MinTileHeight + this.Spacing)), 1, this.MaxRows);
            tile = Math.Clamp((height - (rows - 1) * this.Spacing) / rows, this.MinTileHeight, this.MaxTileHeight);
        }
        // A few tiles sit side by side rather than in a column: only as many rows as they need to fit
        // across without scrolling.
        if (count > 0)
            rows = Math.Min(rows, (count + this.ColumnsShown - 1) / Math.Max(1, this.ColumnsShown));
        return (rows, tile);
    }

    void Fitting(int rows, double tile)
    {
        if (rows == this.Rows && Math.Abs(tile - this.TileHeight) < 0.5)
            return;
        this.Rows = rows;
        this.TileHeight = tile;
        // After this layout pass: a tile changing what it shows mid-pass would measure everything again.
        this.Dispatcher.Dispatch(() => this.Fitted?.Invoke(this, EventArgs.Empty));
    }

    sealed class Manager(TileCarousel carousel) : ILayoutManager
    {
        IReadOnlyList<IView> Tiles => carousel.Children.Where(c => c.Visibility != Visibility.Collapsed).ToList();

        public Size Measure(double widthConstraint, double heightConstraint)
        {
            var tiles = this.Tiles;
            var padding = carousel.Padding;
            var (rows, tile) = carousel.Fit(heightConstraint - padding.VerticalThickness, tiles.Count);
            foreach (var view in tiles)
                view.Measure(carousel.TileWidth, tile);

            var columns = Math.Max(1, (tiles.Count + rows - 1) / rows);
            return new Size(
                columns * carousel.TileWidth + (columns - 1) * carousel.Spacing + padding.HorizontalThickness,
                rows * tile + (rows - 1) * carousel.Spacing + padding.VerticalThickness);
        }

        public Size ArrangeChildren(Rect bounds)
        {
            var tiles = this.Tiles;
            var padding = carousel.Padding;
            var (rows, tile) = carousel.Fit(bounds.Height - padding.VerticalThickness, tiles.Count);
            carousel.Fitting(rows, tile);
            for (var i = 0; i < tiles.Count; i++)
            {
                var column = i / rows;
                var row = i % rows;
                var x = bounds.X + padding.Left + column * carousel.ColumnStep;
                var y = bounds.Y + padding.Top + row * (tile + carousel.Spacing);
                tiles[i].Arrange(new Rect(x, y, carousel.TileWidth, tile));
            }

            var columns = Math.Max(1, (tiles.Count + rows - 1) / rows);
            return new Size(columns * carousel.TileWidth + (columns - 1) * carousel.Spacing + padding.HorizontalThickness, bounds.Height);
        }
    }
}

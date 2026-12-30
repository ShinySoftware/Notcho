namespace Notcho.Services;

/// <summary>A block of the treemap, in the drawing's own units.</summary>
public readonly record struct MapRect(double X, double Y, double Width, double Height)
{
    public double Area => this.Width * this.Height;

    public double Right => this.X + this.Width;

    public double Bottom => this.Y + this.Height;
}

/// <summary>
/// The squarified treemap: a block for each value, its area its share of the whole, laid in rows along the shorter side
/// so the blocks stay as near square as they can (each row grows while that makes its worst block squarer, then the
/// next row starts in what's left). Plain arithmetic, tested; the tab draws what it says once per folder shown.
/// </summary>
public static class Treemap
{
    /// <summary>
    /// A block for each of <paramref name="values"/> in <paramref name="bounds"/>, in the same order: biggest first gives
    /// the squarest blocks. A value of 0 or less has an empty block.
    /// </summary>
    public static IReadOnlyList<MapRect> Layout(IReadOnlyList<double> values, MapRect bounds)
    {
        var blocks = new MapRect[values.Count];
        var total = values.Where(v => v > 0).Sum();
        if (total <= 0 || bounds.Width <= 0 || bounds.Height <= 0)
            return blocks;

        // Each value as the area it gets.
        var scale = bounds.Area / total;
        var order = Enumerable.Range(0, values.Count).Where(i => values[i] > 0).ToList();
        var areas = order.Select(i => values[i] * scale).ToList();

        var left = bounds;
        var row = new List<int>();
        var at = 0;
        while (at < order.Count)
        {
            var side = Math.Min(left.Width, left.Height);
            var grown = row.Append(at).ToList();
            if (row.Count == 0 || Worst(grown, areas, side) <= Worst(row, areas, side))
            {
                row = grown;
                at++;
            }
            else
            {
                left = Place(row, areas, order, left, blocks);
                row = [];
            }
        }
        if (row.Count > 0)
            Place(row, areas, order, left, blocks);
        return blocks;
    }

    /// <summary>How far from square the row's worst block would be, laid along a side of <paramref name="side"/>.</summary>
    static double Worst(List<int> row, List<double> areas, double side)
    {
        var sum = row.Sum(i => areas[i]);
        var biggest = row.Max(i => areas[i]);
        var smallest = row.Min(i => areas[i]);
        var squared = side * side;
        return Math.Max(squared * biggest / (sum * sum), sum * sum / (squared * smallest));
    }

    /// <summary>Lays a row along the shorter side of what's left, and gives back what's left after it.</summary>
    static MapRect Place(List<int> row, List<double> areas, List<int> order, MapRect left, MapRect[] blocks)
    {
        var sum = row.Sum(i => areas[i]);
        if (left.Width >= left.Height)
        {
            // A column down the left.
            var width = sum / left.Height;
            var y = left.Y;
            foreach (var i in row)
            {
                var height = areas[i] / width;
                blocks[order[i]] = new MapRect(left.X, y, width, height);
                y += height;
            }
            return new MapRect(left.X + width, left.Y, Math.Max(0, left.Width - width), left.Height);
        }
        // A row along the top.
        var rowHeight = sum / left.Width;
        var x = left.X;
        foreach (var i in row)
        {
            var width = areas[i] / rowHeight;
            blocks[order[i]] = new MapRect(x, left.Y, width, rowHeight);
            x += width;
        }
        return new MapRect(left.X, left.Y + rowHeight, left.Width, Math.Max(0, left.Height - rowHeight));
    }
}

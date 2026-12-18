namespace Notcho.Platform;

/// <summary>A rectangle in points, y counted down from the top: a display's area, the captions' region or their box.</summary>
public readonly record struct CaptionBox(double X, double Y, double Width, double Height)
{
    public double Right => this.X + this.Width;

    public double Bottom => this.Y + this.Height;
}

/// <summary>
/// Live captions' arithmetic, shared by every head so it's tested once: the words wrapped to a width with a head's own
/// measuring, the last lines kept, and where the region and the box behind the words sit for each of the nine places.
/// </summary>
/// <remarks>
/// A head's overlay window is the <see cref="Region"/>, the size of the most lines that can show, so it doesn't move or
/// resize as words come; the <see cref="Box"/> behind the words is drawn inside it, as wide as the widest line, against
/// the region's side its place names (the bottom for the bottom row, the left for the left column).
/// </remarks>
public static class CaptionLayout
{
    /// <summary>The column of a place: 0 left, 1 centre, 2 right.</summary>
    public static int Column(CaptionPosition position) => (int)position % 3;

    /// <summary>The row of a place: 0 top, 1 middle, 2 bottom.</summary>
    public static int Row(CaptionPosition position) => (int)position / 3;

    /// <summary>
    /// The place in a row and a column: what Settings' two choices make. Out of range is taken as the nearest.
    /// </summary>
    public static CaptionPosition At(int row, int column) => (CaptionPosition)(Math.Clamp(row, 0, 2) * 3 + Math.Clamp(column, 0, 2));

    /// <summary>
    /// The text in lines no wider than <paramref name="width"/>, a word at a time, as <paramref name="measure"/> (the
    /// head's own, at the captions' font) reckons a line's width. A word wider than a line on its own is broken where it
    /// has to be, so nothing is ever drawn past the edge.
    /// </summary>
    public static IReadOnlyList<string> Wrap(string text, double width, Func<string, double> measure)
    {
        var lines = new List<string>();
        var line = "";
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(w => w.Length > 0))
        {
            var longer = line.Length == 0 ? word : line + " " + word;
            if (measure(longer) <= width)
            {
                line = longer;
            }
            else
            {
                if (line.Length > 0)
                    lines.Add(line);
                line = word;
                // A word too wide for a line of its own: as much of it as fits on each line.
                while (line.Length > 1 && measure(line) > width)
                {
                    var fits = Fitting(line, width, measure);
                    lines.Add(line[..fits]);
                    line = line[fits..];
                }
            }
        }
        if (line.Length > 0)
            lines.Add(line);
        return lines;
    }

    /// <summary>How many of a word's first characters fit in <paramref name="width"/>: at least one, so a line always moves on.</summary>
    static int Fitting(string word, double width, Func<string, double> measure)
    {
        var low = 1;
        var high = word.Length - 1;
        while (low < high)
        {
            var middle = (low + high + 1) / 2;
            if (measure(word[..middle]) <= width)
                low = middle;
            else
                high = middle - 1;
        }
        return low;
    }

    /// <summary>
    /// The lines to show: the phrases said and the one being said, run together as one paragraph and wrapped, of which
    /// the last <paramref name="maxLines"/> (at least one). The phrase being said is last, so it changes in place and
    /// pushes older lines up and off as it grows.
    /// </summary>
    public static IReadOnlyList<string> Lines(IReadOnlyList<string> phrases, string partial, double width, int maxLines, Func<string, double> measure)
    {
        var text = String.Join(' ', phrases.Append(partial).Select(p => p.Trim()).Where(p => p.Length > 0));
        var wrapped = Wrap(text, width, measure);
        var keep = Math.Max(1, maxLines);
        return wrapped.Count <= keep ? wrapped : wrapped.Skip(wrapped.Count - keep).ToList();
    }

    /// <summary>
    /// Where something <paramref name="width"/> by <paramref name="height"/> sits in <paramref name="area"/> at a place,
    /// <paramref name="margin"/> in from the sides it's against (centred ignores it). Never past the area's edges.
    /// </summary>
    public static CaptionBox Place(CaptionPosition position, CaptionBox area, double width, double height, double margin)
    {
        width = Math.Min(width, area.Width);
        height = Math.Min(height, area.Height);
        var x = Column(position) switch
        {
            0 => area.X + margin,
            1 => area.X + (area.Width - width) / 2,
            _ => area.Right - margin - width
        };
        var y = Row(position) switch
        {
            0 => area.Y + margin,
            1 => area.Y + (area.Height - height) / 2,
            _ => area.Bottom - margin - height
        };
        x = Math.Clamp(x, area.X, area.Right - width);
        y = Math.Clamp(y, area.Y, area.Bottom - height);
        return new CaptionBox(x, y, width, height);
    }

    /// <summary>
    /// The overlay's region on a display: <see cref="CaptionStyle.WidthShare"/> of its width, as high as the most lines
    /// the style shows with its padding, at the style's place and margin.
    /// </summary>
    /// <param name="area">The display's frame, in points.</param>
    /// <param name="lineHeight">One line's height at the style's font, as the head measures it.</param>
    public static CaptionBox Region(CaptionStyle style, CaptionBox area, double lineHeight)
    {
        var width = Math.Floor(area.Width * CaptionStyle.WidthShare);
        var height = Math.Ceiling(Math.Max(1, style.MaxLines) * lineHeight + style.Padding * 2);
        return Place(style.Position, area, width, height, style.Margin);
    }

    /// <summary>How wide a line of words may be inside a region: its width less the padding at each side.</summary>
    public static double TextWidth(CaptionStyle style, CaptionBox region) => Math.Max(1, region.Width - style.Padding * 2);

    /// <summary>
    /// The box behind the lines inside the region: as wide as the widest line and as high as the lines, with the padding
    /// round them, against the region's sides that the place names. Empty when there are no lines.
    /// </summary>
    public static CaptionBox Box(CaptionStyle style, CaptionBox region, IReadOnlyList<double> lineWidths, double lineHeight)
    {
        if (lineWidths.Count == 0)
            return new CaptionBox(region.X, region.Y, 0, 0);
        var width = Math.Ceiling(lineWidths.Max() + style.Padding * 2);
        var height = Math.Ceiling(lineWidths.Count * lineHeight + style.Padding * 2);
        return Place(style.Position, region, width, height, 0);
    }

    /// <summary>Where a line starts in the box: against its left or right padding, or centred, as the place's column says.</summary>
    public static double LineX(CaptionStyle style, CaptionBox box, double lineWidth) => Column(style.Position) switch
    {
        0 => box.X + style.Padding,
        1 => box.X + (box.Width - lineWidth) / 2,
        _ => box.Right - style.Padding - lineWidth
    };

    /// <summary>The top of a line in the box, the first at the top padding.</summary>
    public static double LineY(CaptionStyle style, CaptionBox box, int line, double lineHeight) => box.Y + style.Padding + line * lineHeight;
}

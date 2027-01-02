namespace Notcho.Platform;

/// <summary>
/// Whether the screen changed between two pictures of it, as the Assistant's Screen watches it while it works: each
/// picture shrunk to a thumbnail of <see cref="Columns"/> by <see cref="Rows"/> grey cells (<see cref="Thumbnail"/>), and
/// two thumbnails compared cell by cell (<see cref="Changed"/>). A cell is the average of its pixels, so a caret
/// blinking or the pointer's few pixels move it too little to count, while a menu opening, a page scrolling or a
/// dialog coming up moves many cells far. Plain arithmetic over the pixels, so each head only decodes its picture.
/// </summary>
public static class FrameDiff
{
    /// <summary>The thumbnail's width in cells: 32, with <see cref="Rows"/> a 16:9 screen's shape.</summary>
    public const int Columns = 32;

    /// <summary>The thumbnail's height in cells.</summary>
    public const int Rows = 18;

    /// <summary>How far a cell's grey (0 to 255) moves before it counts as changed: a caret's blink stays under it.</summary>
    public const int CellLevel = 10;

    /// <summary>How many cells have to change for the screen to have changed: one cell is a clock's seconds.</summary>
    public const int CellsChanged = 2;

    /// <summary>
    /// A picture's thumbnail: <see cref="Columns"/> × <see cref="Rows"/> greys, row by row, each the average of the
    /// pixels in its cell. <paramref name="pixels"/> is four bytes a pixel (BGRA or RGBA alike: the grey weighs the
    /// three colours the same), <paramref name="stride"/> bytes a row. A picture smaller than the thumbnail gives each
    /// cell the pixel nearest it.
    /// </summary>
    public static byte[] Thumbnail(ReadOnlySpan<byte> pixels, int width, int height, int stride)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (stride < width * 4 || pixels.Length < (long)stride * (height - 1) + width * 4)
            throw new ArgumentException("The pixels don't cover the picture.", nameof(pixels));
        var cells = new byte[Columns * Rows];
        for (var row = 0; row < Rows; row++)
        {
            var top = row * height / Rows;
            var bottom = Math.Max(top + 1, (row + 1) * height / Rows);
            for (var column = 0; column < Columns; column++)
            {
                var left = column * width / Columns;
                var right = Math.Max(left + 1, (column + 1) * width / Columns);
                long sum = 0;
                for (var y = Math.Min(top, height - 1); y < Math.Min(bottom, height); y++)
                {
                    var line = pixels.Slice(y * stride);
                    for (var x = Math.Min(left, width - 1); x < Math.Min(right, width); x++)
                        sum += line[x * 4] + line[x * 4 + 1] + line[x * 4 + 2];
                }
                var count = (Math.Min(bottom, height) - Math.Min(top, height - 1)) * (Math.Min(right, width) - Math.Min(left, width - 1));
                cells[row * Columns + column] = (byte)(sum / (3L * count));
            }
        }
        return cells;
    }

    /// <summary>How many cells moved by more than <see cref="CellLevel"/> between two thumbnails.</summary>
    public static int Difference(ReadOnlySpan<byte> before, ReadOnlySpan<byte> after)
    {
        if (before.Length != after.Length)
            return Columns * Rows;
        var changed = 0;
        for (var i = 0; i < before.Length; i++)
            changed += Math.Abs(before[i] - after[i]) > CellLevel ? 1 : 0;
        return changed;
    }

    /// <summary>
    /// The screen changed between two thumbnails: at least <see cref="CellsChanged"/> cells moved. A missing one (no
    /// picture yet) is a change.
    /// </summary>
    public static bool Changed(byte[]? before, byte[]? after)
        => before == null || after == null || Difference(before, after) >= CellsChanged;
}

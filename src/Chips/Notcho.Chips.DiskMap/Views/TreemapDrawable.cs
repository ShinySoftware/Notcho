using Notcho.Services;

namespace Notcho.Views;

/// <summary>A block of the treemap: its value, its colour (its row's) and the name written in it where there's room.</summary>
sealed record TreemapBlock(double Value, Color Color, string Name);

/// <summary>
/// The folder shown as a treemap: a block for each thing in it, its area its share, laid out by <see cref="Treemap"/>.
/// Drawn only when the view is laid out (once per folder shown, as the tab is built for it), never animated; the layout is
/// kept for the size it was worked out for.
/// </summary>
sealed class TreemapDrawable(IReadOnlyList<TreemapBlock> blocks) : IDrawable
{
    /// <summary>Room a name needs inside its block to be written.</summary>
    const float NameWidth = 44, NameHeight = 16;

    IReadOnlyList<MapRect>? laidOut;
    SizeF laidOutFor;

    public void Draw(ICanvas canvas, RectF rect)
    {
        if (this.laidOut == null || this.laidOutFor != rect.Size)
        {
            this.laidOut = Treemap.Layout(blocks.Select(b => b.Value).ToList(), new MapRect(0, 0, rect.Width, rect.Height));
            this.laidOutFor = rect.Size;
        }
        canvas.FontSize = 10;
        foreach (var (block, place) in blocks.Zip(this.laidOut).Where(p => p.Second.Width >= 2 && p.Second.Height >= 2))
        {
            var box = new RectF(rect.X + (float)place.X + 1, rect.Y + (float)place.Y + 1, (float)place.Width - 2, (float)place.Height - 2);
            canvas.FillColor = block.Color.WithAlpha(0.85f);
            canvas.FillRoundedRectangle(box, Math.Min(4, Math.Min(box.Width, box.Height) / 3));
            if (block.Name.Length > 0 && box.Width >= NameWidth && box.Height >= NameHeight)
            {
                canvas.FontColor = Colors.Black.WithAlpha(0.75f);
                canvas.DrawString(block.Name, box.X + 4, box.Y + 2, box.Width - 8, 14, HorizontalAlignment.Left, VerticalAlignment.Top, TextFlow.ClipBounds);
            }
        }
    }
}

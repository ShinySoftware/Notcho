namespace Notcho.Platform;

/// <summary>How joined windows share the room they're given. Stored by name: never renamed.</summary>
public enum JoinLayout
{
    /// <summary>Side by side, each as tall as the room.</summary>
    Columns,

    /// <summary>Rows and columns, as square as the count allows.</summary>
    Grid,

    /// <summary>The first window on the left, the rest stacked on the right.</summary>
    MainStack,

    /// <summary>The first window large on the left, the rest in a grid of two beside it.</summary>
    Bento
}

/// <summary>
/// The arithmetic of joined windows, with no windows or clock so it's tested: where each goes in an arrangement, how the
/// others follow one that was moved or resized, and when a window dragged onto another joins it.
/// </summary>
public static class JoinRules
{
    /// <summary>How near two edges are to count as shared, in the head's units.</summary>
    public const double Touching = 3;

    /// <summary>How deep the band along a window's top is that a dragged window is let go of in to join it.</summary>
    public const double TitleBand = 44;

    /// <summary>How long the pointer rests in that band, the button held, before letting go joins.</summary>
    public static readonly TimeSpan JoinHold = TimeSpan.FromMilliseconds(500);

    /// <summary>A gap left between joined windows.</summary>
    public const double Gap = 0;

    /// <summary>Every window's frame for <paramref name="count"/> windows arranged in <paramref name="room"/>, in their order.</summary>
    public static IReadOnlyList<Rect> Arrange(JoinLayout layout, Rect room, int count)
    {
        if (count <= 0)
            return [];
        if (count == 1)
            return [room];
        return layout switch
        {
            JoinLayout.Grid => Grid(room, count),
            JoinLayout.MainStack => MainAnd(room, count, 0.6, columns: 1),
            JoinLayout.Bento => count == 2 ? MainAnd(room, count, 0.62, columns: 1) : MainAnd(room, count, 0.55, columns: 2),
            _ => Columns(room, count)
        };
    }

    static IReadOnlyList<Rect> Columns(Rect room, int count)
    {
        var width = room.Width / count;
        return Enumerable.Range(0, count).Select(i => new Rect(room.X + i * width, room.Y, width, room.Height)).ToList();
    }

    static IReadOnlyList<Rect> Grid(Rect room, int count)
    {
        var columns = (int)Math.Ceiling(Math.Sqrt(count));
        var rows = (int)Math.Ceiling(count / (double)columns);
        var frames = new List<Rect>();
        for (var i = 0; i < count; i++)
        {
            var row = i / columns;
            // The last row's windows share its width between them, so nothing is left empty.
            var inRow = row == rows - 1 ? count - row * columns : columns;
            var column = i % columns;
            var width = room.Width / inRow;
            var height = room.Height / rows;
            frames.Add(new Rect(room.X + column * width, room.Y + row * height, width, height));
        }
        return frames;
    }

    /// <summary>The first window a share of the width on the left, the rest beside it in a grid of so many columns.</summary>
    static IReadOnlyList<Rect> MainAnd(Rect room, int count, double share, int columns)
    {
        var mainWidth = room.Width * share;
        var frames = new List<Rect> { new(room.X, room.Y, mainWidth, room.Height) };
        var rest = new Rect(room.X + mainWidth, room.Y, room.Width - mainWidth, room.Height);
        var others = count - 1;
        var used = Math.Min(columns, others);
        var rows = (int)Math.Ceiling(others / (double)used);
        for (var i = 0; i < others; i++)
        {
            var row = i / used;
            var inRow = row == rows - 1 ? others - row * used : used;
            var width = rest.Width / inRow;
            var height = rest.Height / rows;
            frames.Add(new Rect(rest.X + (i % used) * width, rest.Y + row * height, width, height));
        }
        return frames;
    }

    /// <summary>The room a set of frames takes together.</summary>
    public static Rect Room(IEnumerable<Rect> frames) => frames.Aggregate((a, b) => a.Union(b));

    /// <summary>
    /// Where the other windows of a joined set go after one of them, <paramref name="moved"/>, went from
    /// <paramref name="before"/> to <paramref name="after"/>. Moved whole (the same size), they all move by as much; resized,
    /// each edge of another window that met one of its edges as it was, or lined up with it, goes where that edge went, so a
    /// shared edge stays shared and the set stays square. Only the windows that change are given.
    /// </summary>
    public static IReadOnlyDictionary<string, Rect> Follow(IReadOnlyDictionary<string, Rect> frames, string moved, Rect before, Rect after)
    {
        var result = new Dictionary<string, Rect>();
        var sameSize = Math.Abs(before.Width - after.Width) < 1 && Math.Abs(before.Height - after.Height) < 1;
        foreach (var (id, frame) in frames.Where(f => f.Key != moved))
        {
            Rect next;
            if (sameSize)
            {
                next = new Rect(frame.X + after.X - before.X, frame.Y + after.Y - before.Y, frame.Width, frame.Height);
            }
            else
            {
                var left = Edge(frame.Left, before, after);
                var right = Edge(frame.Right, before, after);
                var top = Edge(frame.Top, before, after, vertical: true);
                var bottom = Edge(frame.Bottom, before, after, vertical: true);
                next = new Rect(left, top, Math.Max(1, right - left), Math.Max(1, bottom - top));
            }
            if (!Near(next, frame))
                result[id] = next;
        }
        return result;
    }

    /// <summary>An edge that met one of the moved window's edges (either side of it) goes where that edge went; else it stays.</summary>
    static double Edge(double edge, Rect before, Rect after, bool vertical = false)
    {
        var (from1, to1, from2, to2) = vertical ? (before.Top, after.Top, before.Bottom, after.Bottom) : (before.Left, after.Left, before.Right, after.Right);
        if (Math.Abs(edge - from1) <= Touching && Math.Abs(from1 - to1) > 0.5)
            return to1;
        if (Math.Abs(edge - from2) <= Touching && Math.Abs(from2 - to2) > 0.5)
            return to2;
        return edge;
    }

    static bool Near(Rect a, Rect b) => Math.Abs(a.X - b.X) < 0.5 && Math.Abs(a.Y - b.Y) < 0.5 && Math.Abs(a.Width - b.Width) < 0.5 && Math.Abs(a.Height - b.Height) < 0.5;

    /// <summary>
    /// The window a dragged one joins as it's let go: the front-most other window whose title band (its top
    /// <see cref="TitleBand"/>) the pointer is in; null when it's over none.
    /// </summary>
    /// <param name="windows">Front to back, as the head lists them.</param>
    public static string? JoinTarget(IReadOnlyList<(string Id, Rect Frame)> windows, string dragged, Point pointer)
        => windows
            .Where(w => w.Id != dragged)
            .FirstOrDefault(w => pointer.X >= w.Frame.Left && pointer.X <= w.Frame.Right && pointer.Y >= w.Frame.Top && pointer.Y <= w.Frame.Top + TitleBand)
            .Id;
}

using Notcho.Services;

namespace Notcho.Decor;

/// <summary>
/// What the closed notch wears for each theme, along its bottom edge and inside its black, drawn once each time the
/// notch is built: a Santa hat's fur and bobble, melted cheese, gold tinsel, candy corn, a cap of snow, little hearts,
/// confetti.
/// </summary>
static class NotchDresses
{
    public static IDrawable For(DecorTheme theme) => theme switch
    {
        DecorTheme.Notcho => new Drawn(Cheese),
        DecorTheme.NewYear => new Drawn(Tinsel),
        DecorTheme.Spooky => new Drawn(CandyCorn),
        DecorTheme.Winter => new Drawn(SnowCap),
        DecorTheme.Hearts => new Drawn(Hearts),
        DecorTheme.Party => new Drawn(Sprinkles),
        _ => new Drawn(Fur)
    };

    /// <summary>The same for the plate beside the notch: a hat's fur goes on along it, but there's one bobble.</summary>
    public static IDrawable ForPlate(DecorTheme theme) => For(theme) is Drawn drawn && drawn.Draws != Fur ? drawn : new Drawn(Trim);

    sealed class Drawn(Action<ICanvas, RectF> draw) : IDrawable
    {
        public Action<ICanvas, RectF> Draws => draw;

        public void Draw(ICanvas canvas, RectF dirtyRect) => draw(canvas, dirtyRect);
    }

    /// <summary>Points along the bottom edge, <paramref name="every"/> apart and centred.</summary>
    static IEnumerable<float> Along(RectF r, float every, float margin)
    {
        var room = r.Width - margin * 2;
        if (room <= 0)
            yield break;
        var count = (int)(room / every) + 1;
        var start = r.Left + margin + (room - (count - 1) * every) / 2;
        for (var i = 0; i < count; i++)
            yield return start + i * every;
    }

    /// <summary>A Santa hat's white fur, fluffed along the bottom, and its bobble at the right.</summary>
    static void Fur(ICanvas canvas, RectF r)
    {
        Trim(canvas, r);
        var bobble = new PointF(r.Right - 14, r.Bottom - 6);
        canvas.FillColor = Color.FromArgb("#E9EDF2");
        canvas.FillCircle(bobble, 4.6f);
        canvas.FillColor = Colors.White;
        canvas.FillCircle(bobble.X - 1, bobble.Y - 1, 3.2f);
    }

    /// <summary>The fur alone.</summary>
    static void Trim(ICanvas canvas, RectF r)
    {
        var y = r.Bottom - 3.5f;
        canvas.FillColor = Color.FromArgb("#E9EDF2");
        canvas.FillRectangle(r.Left, y - 1, r.Width, r.Bottom - y + 1);
        foreach (var x in Along(r, 5, 2))
            canvas.FillCircle(x, y, 2.6f);
        canvas.FillColor = Colors.White;
        foreach (var x in Along(r, 5, 4.5f))
            canvas.FillCircle(x, y - 0.6f, 1.6f);
    }

    /// <summary>Melted cheese along the bottom, running down in drips to the edge.</summary>
    static void Cheese(ICanvas canvas, RectF r)
    {
        var y = r.Bottom - 5.5f;
        var cheese = Color.FromArgb("#F7B526");
        canvas.FillColor = Color.FromArgb("#DB8E12");
        canvas.FillRectangle(r.Left, y + 0.8f, r.Width, 3);
        canvas.FillColor = cheese;
        canvas.FillRectangle(r.Left, y, r.Width, 3);
        var i = 0;
        foreach (var x in Along(r, 11, 6))
        {
            var reach = (i++ % 3) switch { 0 => 4.5f, 1 => 2.5f, _ => 3.5f };
            canvas.FillColor = cheese;
            canvas.FillRoundedRectangle(x - 2, y + 1, 4, reach + 1, 2);
            canvas.FillCircle(x, y + reach + 0.5f, 2.3f);
        }
        canvas.FillColor = Color.FromArgb("#FFE6A0");
        canvas.FillRectangle(r.Left + 4, y + 0.6f, r.Width - 8, 0.8f);
    }

    /// <summary>A twist of gold tinsel, and a sparkle here and there.</summary>
    static void Tinsel(ICanvas canvas, RectF r)
    {
        var y = r.Bottom - 3.5f;
        canvas.StrokeSize = 1.6f;
        canvas.StrokeColor = Color.FromArgb("#FFC53D");
        using var path = new PathF();
        path.MoveTo(r.Left, y);
        var up = true;
        for (var x = r.Left + 3; x <= r.Right; x += 3)
        {
            path.LineTo(x, up ? y - 1.5f : y + 1.5f);
            up = !up;
        }
        canvas.DrawPath(path);
        canvas.FillColor = Colors.White;
        foreach (var x in Along(r, 23, 10))
        {
            canvas.FillRectangle(x - 0.5f, y - 3, 1, 6);
            canvas.FillRectangle(x - 3, y - 0.5f, 6, 1);
        }
    }

    /// <summary>A row of candy corn along the bottom.</summary>
    static void CandyCorn(ICanvas canvas, RectF r)
    {
        foreach (var x in Along(r, 9, 8))
        {
            void Band(float from, float to, string colour)
            {
                using var piece = new PathF();
                // The kernel narrows to its tip at the top: each band is the triangle cut between two heights.
                var (top, bottom) = (r.Bottom - 8f, r.Bottom - 1f);
                float HalfAt(float h) => 3.2f * (h - top) / (bottom - top);
                piece.MoveTo(x - HalfAt(from), from);
                piece.LineTo(x + HalfAt(from), from);
                piece.LineTo(x + HalfAt(to), to);
                piece.LineTo(x - HalfAt(to), to);
                piece.Close();
                canvas.FillColor = Color.FromArgb(colour);
                canvas.FillPath(piece);
            }
            Band(r.Bottom - 8f, r.Bottom - 5.5f, "#FFF6E0");
            Band(r.Bottom - 5.5f, r.Bottom - 3f, "#FF8A1E");
            Band(r.Bottom - 3f, r.Bottom - 1f, "#FFC93C");
        }
    }

    /// <summary>A lumpy cap of snow along the bottom.</summary>
    static void SnowCap(ICanvas canvas, RectF r)
    {
        var y = r.Bottom - 3f;
        canvas.FillColor = Color.FromArgb("#C9D8EA");
        foreach (var x in Along(r, 6, 2))
            canvas.FillCircle(x, y + 0.8f, 3f);
        canvas.FillColor = Color.FromArgb("#F7FBFF");
        canvas.FillRectangle(r.Left, y, r.Width, r.Bottom - y);
        foreach (var x in Along(r, 6, 2))
            canvas.FillCircle(x, y, 2.8f);
    }

    /// <summary>
    /// Snow settled along the top of a plate that isn't the notch's, for the snowy themes; null for the rest, which leave
    /// those plates bare. A ridge a few points deep, its bumps hanging down from the plate's top edge.
    /// </summary>
    public static IDrawable? Settled(DecorTheme theme) => theme is DecorTheme.Holiday or DecorTheme.Winter ? new Drawn(Settled) : null;

    static void Settled(ICanvas canvas, RectF r)
    {
        var y = r.Top + 2.4f;
        canvas.FillColor = Color.FromArgb("#C9D8EA");
        foreach (var x in Along(r, 8, 4))
            canvas.FillCircle(x, y + 1f, 3f);
        canvas.FillColor = Color.FromArgb("#F7FBFF");
        canvas.FillRectangle(r.Left, r.Top, r.Width, y - r.Top);
        foreach (var x in Along(r, 8, 4))
            canvas.FillCircle(x, y, 2.8f);
    }

    /// <summary>Little hearts along the bottom.</summary>
    static void Hearts(ICanvas canvas, RectF r)
    {
        var i = 0;
        foreach (var x in Along(r, 14, 10))
        {
            canvas.FillColor = Color.FromArgb(i++ % 2 == 0 ? "#E63950" : "#FF8FB1");
            var y = r.Bottom - 5;
            canvas.FillCircle(x - 1.4f, y - 0.8f, 1.7f);
            canvas.FillCircle(x + 1.4f, y - 0.8f, 1.7f);
            using var tip = new PathF();
            tip.MoveTo(x - 3f, y - 0.2f);
            tip.LineTo(x + 3f, y - 0.2f);
            tip.LineTo(x, y + 3.2f);
            tip.Close();
            canvas.FillPath(tip);
        }
    }

    /// <summary>Confetti sprinkled along the bottom.</summary>
    static void Sprinkles(ICanvas canvas, RectF r)
    {
        string[] colours = ["#FF5A5F", "#FFA62B", "#FFD93D", "#6BCB77", "#4D96FF", "#9B5DE5"];
        var i = 0;
        foreach (var x in Along(r, 7, 4))
        {
            canvas.FillColor = Color.FromArgb(colours[i % colours.Length]);
            var y = r.Bottom - 2.5f - (i * 7 % 5);
            canvas.FillRoundedRectangle(x - 1.2f, y - 1.2f, i % 2 == 0 ? 2.4f : 3.6f, 1.6f, 0.6f);
            i++;
        }
    }
}

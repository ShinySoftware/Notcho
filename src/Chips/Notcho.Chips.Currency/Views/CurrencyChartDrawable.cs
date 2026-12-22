using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// A pair's rates over the range picked, scaled to their own high and low: a line with a fade under it, green when it ended
/// higher than it started and red when lower, over a dotted line at where it started, so a glance says which way it went.
/// A past day picked within the range is marked with a line down the chart.
/// </summary>
sealed class CurrencyChartDrawable(RateSeries series, DateOnly? marked) : IDrawable
{
    public void Draw(ICanvas canvas, RectF rect)
    {
        var points = series.Points;
        if (points.Count < 2)
            return;

        var color = series.Last >= series.First ? Ui.Green : Ui.Red;
        var low = series.Low;
        var span = series.High - low;
        if (span <= 0)
            span = Math.Max(1e-9, Math.Abs(low) * 0.001);
        const float inset = 3;
        var step = (rect.Width - 2 * inset) / (points.Count - 1);
        float X(int i) => rect.Left + inset + i * step;
        float Y(double rate) => rect.Bottom - inset - (float)((rate - low) / span) * (rect.Height - 2 * inset);

        canvas.StrokeColor = Ui.Tertiary;
        canvas.StrokeSize = 1;
        canvas.StrokeDashPattern = [2, 3];
        canvas.DrawLine(rect.Left, Y(series.First), rect.Right, Y(series.First));
        canvas.StrokeDashPattern = null;

        // The day picked, where the chart has it: the first point on or after it.
        if (marked is { } day && points[0].Utc.Date <= day.ToDateTime(TimeOnly.MinValue) && day.ToDateTime(TimeOnly.MinValue) <= points[^1].Utc.Date)
        {
            var at = Enumerable.Range(0, points.Count).First(i => DateOnly.FromDateTime(points[i].Utc) >= day || i == points.Count - 1);
            canvas.StrokeColor = Ui.Blue;
            canvas.StrokeSize = 1.5f;
            canvas.DrawLine(X(at), rect.Top, X(at), rect.Bottom);
        }

        var line = new PathF();
        line.MoveTo(X(0), Y(points[0].Rate));
        foreach (var i in Enumerable.Range(1, points.Count - 1))
            line.LineTo(X(i), Y(points[i].Rate));

        var area = new PathF(line);
        area.LineTo(X(points.Count - 1), rect.Bottom);
        area.LineTo(X(0), rect.Bottom);
        area.Close();
        canvas.SetFillPaint(new LinearGradientPaint([new PaintGradientStop(0, color.WithAlpha(0.3f)), new PaintGradientStop(1, color.WithAlpha(0))], new Point(0, 0), new Point(0, 1)), rect);
        canvas.FillPath(area);

        canvas.StrokeColor = color;
        canvas.StrokeSize = 1.5f;
        canvas.StrokeLineJoin = LineJoin.Round;
        canvas.DrawPath(line);
    }
}

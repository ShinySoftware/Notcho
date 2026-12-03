namespace Shiny.MovieConvert.Internals;

/// <summary>
/// Which frames to keep, and how long each shows, when an animated GIF is made again at a lower frame rate or trimmed.
/// Pure - unit tested without a GIF.
/// </summary>
static class GifFrames
{
    /// <summary>Browsers show a frame shorter than this for a tenth of a second instead, so no frame is made shorter.</summary>
    public const double ShortestDelay = 0.02;

    /// <summary>What a frame with no delay (or one browsers won't honour) shows for: a tenth of a second, as browsers do.</summary>
    public const double FallbackDelay = 0.1;

    /// <summary>A source frame's delay as players show it.</summary>
    public static double Normalise(double seconds) => seconds < 0.011 || !Double.IsFinite(seconds) ? FallbackDelay : seconds;

    /// <summary>
    /// The frames to keep, by index into <paramref name="delays"/>, and how long each shows for. A frame is kept when it
    /// starts at or after the next tick of <paramref name="frameRate"/> (every frame without one), and shows until the
    /// next kept frame starts, so the animation keeps its speed.
    /// </summary>
    /// <param name="delays">Each source frame's delay in seconds, already normalised.</param>
    public static IReadOnlyList<(int Index, double Delay)> Sample(IReadOnlyList<double> delays, double? frameRate, TimeSpan? start = null, TimeSpan? duration = null)
    {
        var total = delays.Sum();
        var from = Math.Clamp(start?.TotalSeconds ?? 0, 0, total);
        var to = duration is { } d ? Math.Min(total, from + d.TotalSeconds) : total;
        var step = frameRate is > 0 ? 1 / frameRate.Value : 0;

        var kept = new List<(int Index, double Start)>();
        var at = 0.0;
        var next = from;
        for (var i = 0; i < delays.Count; i++)
        {
            var end = at + delays[i];
            var shows = end > from && at < to;
            if (shows && (kept.Count == 0 || at >= next - 1e-6))
            {
                var shown = Math.Max(at, from);
                kept.Add((i, shown));
                next = shown + step;
            }
            at = end;
        }

        if (kept.Count == 0 && delays.Count > 0)
            return [(0, Math.Max(ShortestDelay, delays[0]))];

        return kept
            .Select((frame, n) => (frame.Index, Delay: Math.Max(ShortestDelay, (n + 1 < kept.Count ? kept[n + 1].Start : to) - frame.Start)))
            .ToList();
    }

    /// <summary>How many frames a GIF made from <paramref name="seconds"/> of movie at <paramref name="frameRate"/> has: one at least.</summary>
    public static int Count(double seconds, double frameRate) => Math.Max(1, (int)Math.Ceiling(Math.Round(seconds * frameRate, 6)));
}

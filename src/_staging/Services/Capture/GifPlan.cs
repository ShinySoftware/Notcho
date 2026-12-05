namespace Notcho.Services;

/// <summary>
/// How big a GIF of a recording gets: a GIF stores every frame whole, in 256 colours, so its frame rate and size are
/// what keep it reasonable. A longer clip gets fewer frames a second and a smaller size. Pure, and unit tested.
/// </summary>
public static class GifPlan
{
    /// <summary>The longest side of a GIF of a short clip, in pixels: sharp enough to read text in a window.</summary>
    public const int MaxEdge = 960;

    /// <summary>
    /// Frames a second: 15 for high quality, 12 for medium and 10 for low; no more than 10 past half a minute, and 8
    /// past a minute.
    /// </summary>
    public static double FrameRate(TimeSpan length, ConvertQuality quality = ConvertQuality.High)
    {
        double rate = quality switch
        {
            ConvertQuality.Medium => 12,
            ConvertQuality.Low => 10,
            _ => 15
        };
        if (length > TimeSpan.FromMinutes(1))
            return Math.Min(rate, 8);
        if (length > TimeSpan.FromSeconds(30))
            return Math.Min(rate, 10);
        return rate;
    }

    /// <summary>The longest side for a clip this long: <see cref="MaxEdge"/>, 800 past half a minute, 640 past a minute.</summary>
    public static int EdgeLimit(TimeSpan length)
        => length > TimeSpan.FromMinutes(1) ? 640
            : length > TimeSpan.FromSeconds(30) ? 800
            : MaxEdge;

    /// <summary>
    /// The longest side to make a GIF of a <paramref name="width"/> × <paramref name="height"/> clip at: its own, or the
    /// limit for its length when that's smaller. Null when it's already small enough to keep its size.
    /// </summary>
    public static int? Edge(int width, int height, TimeSpan length)
    {
        var longest = Math.Max(width, height);
        var limit = EdgeLimit(length);
        return longest > limit ? limit : null;
    }
}

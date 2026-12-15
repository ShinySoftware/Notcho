namespace Notcho.Pixels;

/// <summary>
/// The sky by the hour on this computer's clock: blue by day, warm at dawn and dusk, dark with stars and the moon at
/// night, in bands rather than a smooth fade.
/// </summary>
static class Sky
{
    const uint NightTop = 0xFF0B1030;
    const uint NightBottom = 0xFF1E2A5A;
    const uint DayTop = 0xFF4E9BE0;
    const uint DayBottom = 0xFFA6D8F2;
    const uint GlowTop = 0xFF5A5FA8;
    const uint GlowBottom = 0xFFF29C6B;

    /// <summary>The night the whole scene is pulled towards after dark.</summary>
    public const uint Night = 0xFF0E1330;

    /// <summary>How light it is, from 0 (night) to 1 (day): first light at five, full day by eight, dusk from five to eight.</summary>
    public static double Daylight(double hour)
    {
        double Ease(double t) => t * t * (3 - 2 * t);
        if (hour < 5 || hour >= 20)
            return 0;
        if (hour < 8)
            return Ease((hour - 5) / 3);
        if (hour < 17)
            return 1;
        return Ease(1 - (hour - 17) / 3);
    }

    /// <summary>How much of the dawn's or dusk's warm glow there is, from 0 to 1: most at half past six, morning and evening.</summary>
    public static double Twilight(double hour)
    {
        var fromDawn = Math.Abs(hour - 6.5);
        var fromDusk = Math.Abs(hour - 18.5);
        return Math.Clamp(1 - Math.Min(fromDawn, fromDusk) / 1.75, 0, 1);
    }

    /// <summary>The sky's colour <paramref name="height"/> of the way down it (0 at the top, 1 at the horizon).</summary>
    public static uint At(double hour, double height)
    {
        var day = Daylight(hour);
        var glow = Twilight(hour);
        var top = Ink.Mix(Ink.Mix(NightTop, DayTop, day), GlowTop, glow * 0.6);
        var bottom = Ink.Mix(Ink.Mix(NightBottom, DayBottom, day), GlowBottom, glow * 0.8);
        return Ink.Mix(top, bottom, height);
    }

    /// <summary>A patch of sky, in five bands dithered where they meet.</summary>
    public static void Fill(PixelCanvas canvas, int x, int y, int width, int height, double hour)
    {
        const int bands = 5;
        for (var row = 0; row < height; row++)
        {
            var exact = row / (double)Math.Max(1, height - 1) * (bands - 1);
            var band = (int)exact;
            var between = exact - band;
            for (var column = 0; column < width; column++)
            {
                // Half way into the next band, every other pixel is already the next one: a checkerboard dither.
                var next = between > 0.5 && (column + row) % 2 == 0;
                canvas.Set(x + column, y + row, At(hour, Math.Min(bands - 1, band + (next ? 1 : 0)) / (double)(bands - 1)));
            }
        }
    }

    /// <summary>
    /// The sun crossing the patch by day, and the moon by night, left to right with the hours. Only what falls in the
    /// patch is drawn: a window shows the part of the sky behind it.
    /// </summary>
    public static void Bodies(PixelCanvas canvas, int x, int y, int width, int height, double hour, int skyWidth)
    {
        var isDay = hour >= 6 && hour < 19;
        var through = isDay ? (hour - 6) / 13 : ((hour + 24 - 19) % 24) / 11;
        var cx = (int)Math.Round(through * skyWidth);
        var cy = y + 2 + (int)Math.Round(Math.Pow(Math.Abs(through - 0.5) * 2, 2) * Math.Max(0, height - 8));
        void Dot(int dx, int dy, uint colour)
        {
            var px = cx + dx;
            var py = cy + dy;
            if (px >= x && px < x + width && py >= y && py < y + height)
                canvas.Set(px, py, colour);
        }
        foreach (var (dx, dy) in Disc)
            Dot(dx, dy, isDay ? 0xFFFFE27A : 0xFFE8E6D8);
        if (!isDay)
        {
            // A crescent: the moon's right side cut away by the night.
            foreach (var (dx, dy) in Disc.Where(p => p.X >= 1))
                Dot(dx, dy, At(hour, (cy - y) / (double)Math.Max(1, height)));
        }
    }

    static readonly (int X, int Y)[] Disc =
    [
        (-1, -2), (0, -2), (1, -2),
        (-2, -1), (-1, -1), (0, -1), (1, -1), (2, -1),
        (-2, 0), (-1, 0), (0, 0), (1, 0), (2, 0),
        (-2, 1), (-1, 1), (0, 1), (1, 1), (2, 1),
        (-1, 2), (0, 2), (1, 2)
    ];

    /// <summary>Stars over a patch after dark, each in the same place every night, twinkling now and then.</summary>
    public static void Stars(PixelCanvas canvas, int x, int y, int width, int height, double hour, double time)
    {
        var dark = 1 - Daylight(hour);
        if (dark < 0.4)
            return;
        for (var row = 0; row < height; row++)
        {
            for (var column = 0; column < width; column++)
            {
                var hash = Hash(x + column, y + row);
                if (hash % 37 == 0)
                {
                    var twinkle = Math.Sin(time * 1.7 + hash % 11) > 0.6;
                    canvas.Set(x + column, y + row, twinkle ? 0xFFFFF6C8 : Ink.Mix(Night, 0xFFE8E6D8, dark * 0.7));
                }
            }
        }
    }

    /// <summary>A number that's always the same for a pixel and looks random from one to the next.</summary>
    public static int Hash(int x, int y)
    {
        unchecked
        {
            var h = x * 374761393 + y * 668265263;
            h = (h ^ (h >> 13)) * 1274126177;
            return (h ^ (h >> 16)) & 0x7FFFFFFF;
        }
    }
}

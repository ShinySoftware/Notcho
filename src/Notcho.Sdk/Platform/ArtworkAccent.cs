namespace Notcho.Platform;

/// <summary>The colour the Now Playing views tint with, picked out of a track's artwork.</summary>
public static class ArtworkAccent
{
    /// <summary>The pixels the artwork is shrunk to, a side, before averaging.</summary>
    public const int SampleSize = 12;

    /// <summary>
    /// The artwork's colour: shrunk to a few pixels and averaged, weighted towards the saturated ones so a
    /// grey border or a dark background doesn't wash it out, then lifted to read on the black notch.
    /// </summary>
    public static Color? From(IPlatformUi ui, byte[] artwork)
    {
        try
        {
            return ui.Pixels(artwork, SampleSize) is { } pixels ? FromPixels(pixels) : null;
        }
        catch
        {
            return null;
        }
    }

    /// <param name="rgba">RGBA, 8 bits a channel, in any order of pixels.</param>
    public static Color? FromPixels(byte[] rgba)
    {
        double r = 0, g = 0, b = 0, total = 0;
        for (var i = 0; i + 3 < rgba.Length; i += 4)
        {
            double pr = rgba[i] / 255d, pg = rgba[i + 1] / 255d, pb = rgba[i + 2] / 255d;
            var max = Math.Max(pr, Math.Max(pg, pb));
            var min = Math.Min(pr, Math.Min(pg, pb));
            var saturation = max == 0 ? 0 : (max - min) / max;
            var weight = saturation * saturation * max + 0.02;
            r += pr * weight;
            g += pg * weight;
            b += pb * weight;
            total += weight;
        }
        if (total == 0)
            return null;

        Color.FromRgb(r / total, g / total, b / total).ToHsl(out var h, out var s, out var l);
        return Color.FromHsla(h, Math.Min(1, s * 1.15), Math.Clamp(l, 0.6, 0.75));
    }
    /// <summary>
    /// A few colours of the artwork for lights to show, the most present first: its pixels sorted by hue into twelve
    /// buckets, each weighted by how vivid its pixels are, and the strongest buckets' average colours, made fully
    /// saturated and bright (a light shows a colour, not a shade). Empty for artwork that's grey all over.
    /// </summary>
    /// <param name="rgba">RGBA, 8 bits a channel, in any order of pixels.</param>
    public static IReadOnlyList<ScreenColour> Palette(byte[] rgba, int count = 4)
    {
        const int buckets = 12;
        var weight = new double[buckets];
        var hues = new double[buckets];
        var saturations = new double[buckets];
        double total = 0;
        for (var i = 0; i + 3 < rgba.Length; i += 4)
        {
            var colour = new ScreenColour(rgba[i], rgba[i + 1], rgba[i + 2]);
            var (h, sat, light) = colour.Hsl;
            // Near grey, near black and near white say nothing about the artwork's colours.
            if (sat < 20 || light < 12 || light > 92)
                continue;
            var w = sat / 100.0 * (1 - Math.Abs(light - 50) / 50.0);
            var b = h * buckets / 360 % buckets;
            weight[b] += w;
            hues[b] += h * w;
            saturations[b] += sat * w;
            total += w;
        }
        if (total <= 0)
            return [];
        return Enumerable.Range(0, buckets)
            .Where(b => weight[b] > total * 0.04)
            .OrderByDescending(b => weight[b])
            .Take(count)
            .Select(b => Vivid(hues[b] / weight[b], saturations[b] / weight[b]))
            .ToList();
    }

    /// <summary>A hue at a light's brightness: saturated, at half lightness.</summary>
    static ScreenColour Vivid(double hue, double saturation)
    {
        Color.FromHsla(hue / 360, Math.Clamp(saturation / 100 * 1.3, 0.75, 1), 0.5).ToRgb(out var r, out var g, out var b);
        return new ScreenColour(r, g, b);
    }
}

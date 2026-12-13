namespace Notcho.Lighting.Hue;

/// <summary>A point in the CIE 1931 color space, as the Hue bridge expects.</summary>
public readonly record struct HueXy(double X, double Y);

/// <summary>Conversions between sRGB and the color spaces the Hue bridge speaks.</summary>
public static class HueColor
{
    /// <summary>
    /// sRGB → CIE xy, following Philips' published gamma-correction + wide-gamut
    /// conversion. The bridge clamps to each bulb's own gamut.
    /// </summary>
    public static HueXy FromRgb(RgbColor color)
    {
        var r = Gamma(color.R / 255.0);
        var g = Gamma(color.G / 255.0);
        var b = Gamma(color.B / 255.0);

        var bigX = r * 0.649926 + g * 0.103455 + b * 0.197109;
        var bigY = r * 0.234327 + g * 0.743075 + b * 0.022598;
        var bigZ = r * 0.000000 + g * 0.053077 + b * 1.035763;

        var sum = bigX + bigY + bigZ;
        return sum <= 0 ? new HueXy(0, 0) : new HueXy(bigX / sum, bigY / sum);
    }

    public static HueXy FromHex(string hex) => FromRgb(RgbColor.FromHex(hex));

    /// <summary>CIE xy → approximate sRGB at full brightness (for display only; restores use native xy).</summary>
    public static RgbColor ToRgb(HueXy xy)
    {
        if (xy.Y <= 0)
            return RgbColor.Black;

        var z = 1.0 - xy.X - xy.Y;
        var bigX = xy.X / xy.Y;
        var bigZ = z / xy.Y;

        var r = bigX * 1.656492 - 0.354851 - bigZ * 0.255038;
        var g = -bigX * 0.707196 + 1.655397 + bigZ * 0.036152;
        var b = bigX * 0.051713 - 0.121364 + bigZ * 1.011530;

        var max = Math.Max(r, Math.Max(g, b));
        if (max > 1)
        {
            r /= max;
            g /= max;
            b /= max;
        }

        return new RgbColor(ToByte(InverseGamma(r)), ToByte(InverseGamma(g)), ToByte(InverseGamma(b)));
    }

    /// <summary>Hue's hue (0–65535) + sat (0–254) → sRGB at full value.</summary>
    public static RgbColor FromHueSat(int hue, int sat)
    {
        var h = hue / 65535.0 * 6.0;
        var s = Math.Clamp(sat / 254.0, 0, 1);
        var i = (int)Math.Floor(h) % 6;
        var f = h - Math.Floor(h);
        double p = 1 - s, q = 1 - s * f, t = 1 - s * (1 - f);

        var (r, g, b) = i switch
        {
            0 => (1.0, t, p),
            1 => (q, 1.0, p),
            2 => (p, 1.0, t),
            3 => (p, q, 1.0),
            4 => (t, p, 1.0),
            _ => (1.0, p, q)
        };
        return new RgbColor(ToByte(r), ToByte(g), ToByte(b));
    }

    /// <summary>Kelvin → mireds, clamped to the range Hue white-ambiance bulbs accept.</summary>
    public static int ToMired(int kelvin) => Math.Clamp((int)Math.Round(1_000_000.0 / Math.Max(1, kelvin)), 153, 500);

    public static int ToKelvin(int mired) => (int)Math.Round(1_000_000.0 / Math.Max(1, mired));

    static double Gamma(double c) =>
        c > 0.04045 ? Math.Pow((c + 0.055) / 1.055, 2.4) : c / 12.92;

    static double InverseGamma(double c) =>
        c <= 0.0031308 ? 12.92 * c : 1.055 * Math.Pow(c, 1.0 / 2.4) - 0.055;

    static byte ToByte(double c) => (byte)Math.Clamp(Math.Round(c * 255), 0, 255);
}

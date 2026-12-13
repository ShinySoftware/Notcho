using System.Globalization;

namespace Notcho.Lighting;

/// <summary>
/// An sRGB color. This is the lingua franca between effects and providers —
/// each provider converts it to whatever its hardware speaks (CIE xy for Hue,
/// raw RGB for Govee).
/// </summary>
public readonly record struct RgbColor(byte R, byte G, byte B)
{
    public static RgbColor White => new(255, 255, 255);
    public static RgbColor Black => new(0, 0, 0);
    public static RgbColor Red => new(255, 0, 0);
    public static RgbColor Green => new(0, 255, 0);
    public static RgbColor Blue => new(0, 0, 255);

    /// <summary>Parses "#RRGGBB" or "RRGGBB".</summary>
    public static RgbColor FromHex(string hex) =>
        TryFromHex(hex, out var color) ? color : throw new FormatException($"Invalid hex color '{hex}'");

    public static bool TryFromHex(string? hex, out RgbColor color)
    {
        color = default;
        var s = hex?.Trim().TrimStart('#');
        if (s is not { Length: 6 } || !int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
            return false;

        color = new RgbColor((byte)(value >> 16), (byte)(value >> 8), (byte)value);
        return true;
    }

    /// <summary>
    /// Approximates the color of a black-body light source (Tanner Helland's
    /// fit), for lights that take color but not a native white temperature.
    /// </summary>
    public static RgbColor FromKelvin(int kelvin)
    {
        var t = Math.Clamp(kelvin, 1000, 40000) / 100.0;

        double r = t <= 66 ? 255 : 329.698727446 * Math.Pow(t - 60, -0.1332047592);
        double g = t <= 66
            ? 99.4708025861 * Math.Log(t) - 161.1195681661
            : 288.1221695283 * Math.Pow(t - 60, -0.0755148492);
        double b = t >= 66 ? 255 : t <= 19 ? 0 : 138.5177312231 * Math.Log(t - 10) - 305.0447927307;

        return new RgbColor(Clamp(r), Clamp(g), Clamp(b));
    }

    /// <summary>Linear blend toward <paramref name="to"/>; <paramref name="t"/> is 0–1.</summary>
    public RgbColor Lerp(RgbColor to, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return new RgbColor(
            Clamp(R + (to.R - R) * t),
            Clamp(G + (to.G - G) * t),
            Clamp(B + (to.B - B) * t));
    }

    /// <summary>
    /// The same hue at full intensity, for showing on a bulb: dark brand
    /// colours (navy, forest green) barely register on a light at their real
    /// value, so this lifts brightness to the top and keeps them from washing
    /// out to pastel. Greys and black come back as white / unchanged black.
    /// </summary>
    public RgbColor Vivid(double minSaturation = 0.85)
    {
        var max = Math.Max(R, Math.Max(G, B));
        var min = Math.Min(R, Math.Min(G, B));
        if (max == 0)
            return this;

        var saturation = (double)(max - min) / max;
        if (saturation < 0.2)
            return White; // greys and silvers read as white on a bulb anyway

        // Scale each channel's distance below the max so the result has the
        // target saturation, then lift the max to 255.
        var target = Math.Max(saturation, minSaturation);
        double Channel(byte c) => 255 * (1 - (double)(max - c) / (max - min) * target);
        return new RgbColor(Clamp(Channel(R)), Clamp(Channel(G)), Clamp(Channel(B)));
    }

    public string ToHex() => $"#{R:X2}{G:X2}{B:X2}";

    public override string ToString() => ToHex();

    static byte Clamp(double v) => (byte)Math.Clamp(Math.Round(v), 0, 255);
}

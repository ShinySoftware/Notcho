using System.Globalization;

namespace Notcho.Platform;

/// <summary>
/// A colour picked off the screen, in sRGB: what the heads' colour pickers hand back, and what Capture copies and keeps
/// as swatches. Opaque, as everything on screen is.
/// </summary>
public readonly record struct ScreenColour(byte Red, byte Green, byte Blue)
{
    /// <summary>"#1E90FF": how a colour is stored among the swatches, and the loupe's readout.</summary>
    public string Hex => $"#{this.Red:X2}{this.Green:X2}{this.Blue:X2}";

    /// <summary>A colour from "#RRGGBB" or "RRGGBB" (either case); false for anything else.</summary>
    public static bool TryParse(string? text, out ScreenColour colour)
    {
        colour = default;
        var hex = (text ?? "").Trim().TrimStart('#');
        if (hex.Length != 6 || !UInt32.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
            return false;
        colour = new ScreenColour((byte)(value >> 16), (byte)(value >> 8), (byte)value);
        return true;
    }

    /// <summary>
    /// Hue (0 to 359), saturation and lightness (0 to 100), rounded as CSS writes them, so <c>hsl()</c> reads as people
    /// expect: pure blue is 240, 100%, 50%.
    /// </summary>
    public (int Hue, int Saturation, int Lightness) Hsl
    {
        get
        {
            var r = this.Red / 255.0;
            var g = this.Green / 255.0;
            var b = this.Blue / 255.0;
            var max = Math.Max(r, Math.Max(g, b));
            var min = Math.Min(r, Math.Min(g, b));
            var lightness = (max + min) / 2;
            var delta = max - min;
            if (delta == 0)
                return (0, 0, (int)Math.Round(lightness * 100, MidpointRounding.AwayFromZero));

            var saturation = delta / (1 - Math.Abs(2 * lightness - 1));
            double hue;
            if (max == r)
                hue = 60 * (((g - b) / delta) % 6);
            else if (max == g)
                hue = 60 * ((b - r) / delta + 2);
            else
                hue = 60 * ((r - g) / delta + 4);
            if (hue < 0)
                hue += 360;
            var rounded = (int)Math.Round(hue, MidpointRounding.AwayFromZero) % 360;
            return (rounded, (int)Math.Round(saturation * 100, MidpointRounding.AwayFromZero), (int)Math.Round(lightness * 100, MidpointRounding.AwayFromZero));
        }
    }

    /// <summary>
    /// Light enough that black reads better on it than white: the loupe's and the swatches' text picks its ink by this.
    /// Relative luminance, as WCAG weighs the channels.
    /// </summary>
    public bool IsLight => (0.2126 * this.Red + 0.7152 * this.Green + 0.0722 * this.Blue) / 255 > 0.55;
}

/// <summary>How a picked colour is written when it's copied: Settings ▸ Capture chooses.</summary>
public enum ColourFormat
{
    /// <summary>#1E90FF, as CSS and most design tools write it.</summary>
    Hex,
    /// <summary>rgb(30, 144, 255).</summary>
    Rgb,
    /// <summary>hsl(210, 100%, 56%).</summary>
    Hsl,
    /// <summary>Color(red: 0.118, green: 0.565, blue: 1.0), for SwiftUI.</summary>
    SwiftUI,
    /// <summary>#FF1E90FF: alpha first, as XAML and .NET MAUI read a colour.</summary>
    Xaml,
    /// <summary>Color.FromArgb(255, 30, 144, 255), for System.Drawing and WinForms.</summary>
    DotNet
}

/// <summary>Writing a colour in each <see cref="ColourFormat"/>, and the short list of recent ones the Capture tab keeps.</summary>
public static class ColourFormats
{
    /// <summary>How many picked colours the Capture tab keeps as swatches.</summary>
    public const int Kept = 8;

    /// <summary>
    /// The colour as code in <paramref name="format"/>. Always with a full stop for decimals and no grouping, whatever
    /// language Notcho is in: it's pasted into code.
    /// </summary>
    public static string Format(ScreenColour colour, ColourFormat format)
    {
        var c = CultureInfo.InvariantCulture;
        switch (format)
        {
            case ColourFormat.Rgb:
                return String.Create(c, $"rgb({colour.Red}, {colour.Green}, {colour.Blue})");
            case ColourFormat.Hsl:
                var (h, s, l) = colour.Hsl;
                return String.Create(c, $"hsl({h}, {s}%, {l}%)");
            case ColourFormat.SwiftUI:
                return String.Create(c, $"Color(red: {Unit(colour.Red)}, green: {Unit(colour.Green)}, blue: {Unit(colour.Blue)})");
            case ColourFormat.Xaml:
                return $"#FF{colour.Red:X2}{colour.Green:X2}{colour.Blue:X2}";
            case ColourFormat.DotNet:
                return String.Create(c, $"Color.FromArgb(255, {colour.Red}, {colour.Green}, {colour.Blue})");
            default:
                return colour.Hex;
        }
    }

    /// <summary>A channel from 0 to 1, to three places and never fewer than one (1.0, 0.565, 0.0), as Swift's literals read.</summary>
    static string Unit(byte channel) => (channel / 255.0).ToString("0.0##", CultureInfo.InvariantCulture);

    /// <summary>A format by its stored name; <see cref="ColourFormat.Hex"/> for anything unknown.</summary>
    public static ColourFormat Parse(string? name)
        => Enum.TryParse<ColourFormat>(name, out var format) && Enum.IsDefined(format) ? format : ColourFormat.Hex;

    /// <summary>The swatches as stored: hex colours, newest first, comma separated. Anything unreadable is dropped.</summary>
    public static IReadOnlyList<ScreenColour> ReadSwatches(string? stored)
        => (stored ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => ScreenColour.TryParse(s, out var colour) ? colour : (ScreenColour?)null)
            .OfType<ScreenColour>()
            .Distinct()
            .Take(Kept)
            .ToList();

    /// <summary>
    /// The swatches with <paramref name="picked"/> at the front: picked again, it moves there rather than showing twice,
    /// and the oldest goes once there are more than <see cref="Kept"/>.
    /// </summary>
    public static string Remember(string? stored, ScreenColour picked)
        => String.Join(",", ReadSwatches(stored).Where(c => c != picked).Prepend(picked).Take(Kept).Select(c => c.Hex));
}

/// <summary>
/// The arithmetic of the colour picker's loupe, shared by both heads: which pixel is under the pointer on a display of
/// any scale, the square of pixels around it that's magnified, and where the loupe sits so it stays on the display.
/// </summary>
public static class ColourLoupe
{
    /// <summary>Pixels either side of the one under the pointer: the loupe shows a square of 2 × this + 1.</summary>
    public const int Reach = 6;

    /// <summary>How many points wide each magnified pixel is drawn.</summary>
    public const double Zoom = 9;

    /// <summary>The gap between the pointer and the loupe, in points.</summary>
    public const double Gap = 24;

    /// <summary>The loupe's side in points: every pixel it shows, magnified.</summary>
    public static double Side => (2 * Reach + 1) * Zoom;

    /// <summary>
    /// The pixel under a point on a display (points from its top-left) whose picture is <paramref name="width"/> by
    /// <paramref name="height"/> pixels at <paramref name="scale"/> pixels a point. Kept inside the picture, so the
    /// very edge of the display still reads.
    /// </summary>
    public static (int X, int Y) Pixel(double x, double y, double scale, int width, int height)
    {
        var s = scale > 0 ? scale : 1;
        var px = (int)Math.Floor(x * s);
        var py = (int)Math.Floor(y * s);
        return (Math.Clamp(px, 0, Math.Max(0, width - 1)), Math.Clamp(py, 0, Math.Max(0, height - 1)));
    }

    /// <summary>
    /// The square of pixels around <paramref name="x"/>, <paramref name="y"/> the loupe magnifies, as a left, top and
    /// side. Near an edge it's cut to what's on the picture; the centre pixel stays where it is in the loupe because
    /// the loupe draws each pixel at its offset from the centre, not from this square's corner.
    /// </summary>
    public static (int Left, int Top, int Right, int Bottom) Square(int x, int y, int width, int height)
        => (Math.Max(0, x - Reach), Math.Max(0, y - Reach), Math.Min(width, x + Reach + 1), Math.Min(height, y + Reach + 1));

    /// <summary>
    /// Where the loupe's top-left goes: below and to the right of the pointer, or to the other side where that would run
    /// off <paramref name="bounds"/> (all in points). <paramref name="height"/> is the loupe with its readout under it.
    /// </summary>
    public static (double X, double Y) Place(double pointerX, double pointerY, double width, double height, CaptureRect bounds)
    {
        var x = pointerX + Gap;
        if (x + width > bounds.Right)
            x = pointerX - Gap - width;
        var y = pointerY + Gap;
        if (y + height > bounds.Bottom)
            y = pointerY - Gap - height;
        return (Math.Max(bounds.X, x), Math.Max(bounds.Y, y));
    }
}

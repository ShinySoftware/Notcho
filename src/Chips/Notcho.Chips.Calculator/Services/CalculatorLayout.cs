namespace Notcho.Services;

/// <summary>
/// How big the calculator's parts are in the room it's given: the display above, five rows of keys under it, and text as big
/// as each has space for. Only sums, so they're tested.
/// </summary>
public static class CalculatorLayout
{
    /// <summary>The rows of keys.</summary>
    public const int Rows = 5;
    /// <summary>Between the keys, and between them and the display.</summary>
    public const double Spacing = 8;
    /// <summary>Its height where nothing asks for another (a desktop widget), and the least it's squeezed to.</summary>
    public const double Height = 400;
    public const double LeastHeight = 200;

    /// <summary>A digit's width in the display's bold font, as a share of its size, with a little to spare.</summary>
    const double DigitWidth = 0.64;

    /// <summary>The display's height: a good quarter of it all.</summary>
    public static double Display(double height) => Math.Round(height * 0.27);

    /// <summary>The keypad's height: what the display leaves.</summary>
    public static double Keypad(double height) => Math.Max(0, height - Display(height) - Spacing);

    /// <summary>The size of a key's text in a keypad this big: by the height of a key, or its width where that's less.</summary>
    public static double KeyText(double width, double keypad)
    {
        var tall = (keypad - (Rows - 1) * Spacing) / Rows;
        var wide = (width - 3 * Spacing) / 4;
        return Math.Round(Math.Clamp(Math.Min(tall, wide) * 0.42, 12, 40));
    }

    /// <summary>The size of the answer: as tall as the display allows, and smaller for a long number rather than losing its first digits.</summary>
    public static double Answer(double width, double display, int length)
        => Math.Round(Math.Clamp(Math.Min((display - 44) * 0.78, width / (Math.Max(1, length) * DigitWidth)), 14, 84));
}

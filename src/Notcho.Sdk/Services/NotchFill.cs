namespace Notcho.Services;

public enum NotchFillKind
{
    /// <summary>Black, like the camera cut-out it grows out of. The default.</summary>
    Black,
    Color,
    /// <summary>From one colour at the top to another at the bottom.</summary>
    Gradient,
    /// <summary>
    /// Frosted glass: what's behind the notch, blurred, under a see-through tint of <see cref="NotchFill.From"/>.
    /// Only a head that can blur behind its window (<see cref="Platform.IPlatformUi.CanFrost"/>) blurs; the
    /// others show the tint, more solid so the text over it stays readable.
    /// </summary>
    Glass,
    /// <summary>
    /// Liquid Glass: the system's own glass (macOS 26 and later), lensing what's behind the notch under a light tint of
    /// <see cref="NotchFill.From"/>. The notch offers it, closed and open, only where the head has it
    /// (<see cref="Platform.IPlatformUi.CanLiquidGlass"/>); elsewhere it's painted black.
    /// </summary>
    LiquidGlass
}

/// <summary>
/// What a notch surface is painted with: the closed notch (the peek and the volume/brightness HUD) and the
/// open panel each have one, set in Settings. Gradients only run top to bottom: the open panel is built from
/// pieces (the closed notch it hangs from, the curves either side, the card), and a vertical gradient is the
/// one that lines up across all of them, since they all start at the top edge.
/// </summary>
public sealed record NotchFill(NotchFillKind Kind, Color From, Color To)
{
    public static readonly NotchFill Black = new(NotchFillKind.Black, Colors.Black, Colors.Black);

    /// <summary>Liquid Glass with no tint of its own: the closed notch's fill until one is chosen, where the head has it.</summary>
    public static readonly NotchFill Liquid = new(NotchFillKind.LiquidGlass, Colors.Black, Colors.Black);

    /// <summary>Frosted glass with a black tint: the open panel's fill until one is chosen.</summary>
    public static readonly NotchFill Frosted = new(NotchFillKind.Glass, Colors.Black, Colors.Black);

    static readonly NotchFillLocalized L = new(Strings.For<NotchFill>());

    /// <summary>
    /// The colours Settings offers. Deep enough that the notch's white text stays readable. Name is the
    /// swatch's identifier (its automation id); Title is what it's called in the chosen language.
    /// </summary>
    public static readonly IReadOnlyList<(string Name, string Title, Color Color)> Swatches =
    [
        ("Black", L.Black, Colors.Black),
        ("Graphite", L.Graphite, Color.FromArgb("#3A3A3C")),
        ("Midnight", L.Midnight, Color.FromArgb("#0B1D3A")),
        ("Ocean", L.Ocean, Color.FromArgb("#0A5BC4")),
        ("Turquoise", L.Turquoise, Color.FromArgb("#0E8A80")),
        ("Guacamole", L.Guacamole, Color.FromArgb("#4C7F14")),
        ("Nacho Cheese", L.NachoCheese, Color.FromArgb("#D99A0B")),
        ("Pumpkin", L.Pumpkin, Color.FromArgb("#D9590B")),
        ("Salsa", L.Salsa, Color.FromArgb("#C62A1F")),
        ("Raspberry", L.Raspberry, Color.FromArgb("#B0245A")),
        ("Grape", L.Grape, Color.FromArgb("#6A2BB0")),
        ("Refried Bean", L.RefriedBean, Color.FromArgb("#4A2412"))
    ];

    /// <summary>
    /// How much of the glass's tint shows: set at startup from whether the head really blurs. A blur hides
    /// enough of what's behind it to keep a light tint readable; without one, the tint has to do it alone.
    /// </summary>
    public static float GlassOpacity { get; set; } = 0.8f;

    public bool IsGlass => this.Kind == NotchFillKind.Glass;

    public bool IsLiquidGlass => this.Kind == NotchFillKind.LiquidGlass;

    /// <summary>The colour along the top edge, where the notch meets the menu bar.</summary>
    public Color Top => this.Kind switch
    {
        NotchFillKind.Black => Colors.Black,
        NotchFillKind.Glass => this.From.WithAlpha(GlassOpacity),
        // The glass is the head's own view, under a clear Border.
        NotchFillKind.LiquidGlass => Colors.Transparent,
        _ => this.From
    };

    public Color Bottom => this.Kind == NotchFillKind.Gradient ? this.To : this.Top;

    /// <summary>The colour <paramref name="fraction"/> of the way down: for a piece laid over the fill, like a fade.</summary>
    public Color At(double fraction)
    {
        var t = (float)Math.Clamp(fraction, 0, 1);
        var (a, b) = (this.Top, this.Bottom);
        return new Color(a.Red + (b.Red - a.Red) * t, a.Green + (b.Green - a.Green) * t, a.Blue + (b.Blue - a.Blue) * t, a.Alpha + (b.Alpha - a.Alpha) * t);
    }

    public Brush ToBrush() => this.Kind == NotchFillKind.Gradient
        ? new LinearGradientBrush([new GradientStop(this.From, 0), new GradientStop(this.To, 1)], new Point(0, 0), new Point(0, 1))
        : new SolidColorBrush(this.Top);

    /// <summary>The same fill with its own top edge only: for a piece that sits wholly in the top band.</summary>
    public NotchFill TopOnly() => this.Kind == NotchFillKind.Gradient ? new NotchFill(NotchFillKind.Color, this.From, this.From) : this;

    public string Serialize() => $"{this.Kind}|{this.From.ToArgbHex()}|{this.To.ToArgbHex()}";

    /// <summary>Anything unreadable is black, as if it had never been set.</summary>
    public static NotchFill Parse(string? text)
    {
        var parts = (text ?? "").Split('|');
        if (parts.Length != 3 || !Enum.TryParse<NotchFillKind>(parts[0], out var kind))
            return Black;
        if (!TryColor(parts[1], out var from) || !TryColor(parts[2], out var to))
            return Black;
        return kind == NotchFillKind.Black ? Black : new NotchFill(kind, from, to);
    }

    /// <summary>A colour typed as #RGB, #RRGGBB or #AARRGGBB, with or without the #.</summary>
    public static bool TryColor(string? text, out Color color)
    {
        var hex = (text ?? "").Trim().TrimStart('#');
        var valid = hex.Length is 3 or 6 or 8 && hex.All(Uri.IsHexDigit);
        color = valid ? Color.FromArgb("#" + hex) : Colors.Black;
        return valid;
    }
}

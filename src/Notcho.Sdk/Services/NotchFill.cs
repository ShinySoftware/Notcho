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
    LiquidGlass,
    /// <summary>
    /// Clear: almost no tint, the most seen through it, over a blur where the head has one (<see cref="NotchFill.ClearOpacity"/>);
    /// offered only there. Elsewhere it's painted as frosted glass is without a blur.
    /// </summary>
    Clear,
    /// <summary>
    /// Smoke: glass tinted dark. Liquid Glass with a dark tint where the head has it, frosted glass with one where it blurs,
    /// and a dark solid elsewhere, so it's offered on every head.
    /// </summary>
    Smoke,
    /// <summary>
    /// Paper: cream card with its titles in a serif while the system is light (a Mac's Auto appearance by day), a warm dark like
    /// card under a lamp while it's dark; a gradient, so on every head.
    /// </summary>
    Paper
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

    /// <summary>How much of Clear's tint shows over a blur: barely any.</summary>
    public const float ClearOpacity = 0.18f;

    /// <summary>How much of Smoke's tint shows over a blur.</summary>
    public const float SmokeOpacity = 0.62f;

    /// <summary>Paper's warm dark, at the top and at the bottom.</summary>
    public static readonly Color PaperTop = Color.FromArgb("#2E2823");
    public static readonly Color PaperBottom = Color.FromArgb("#221D19");

    /// <summary>Paper's cream, by day, at the top and at the bottom.</summary>
    public static readonly Color PaperLightTop = Color.FromArgb("#F6EFE3");
    public static readonly Color PaperLightBottom = Color.FromArgb("#EADFCC");

    /// <summary>The Smoke and Clear looks start from these tints.</summary>
    public static readonly NotchFill Smoked = new(NotchFillKind.Smoke, Colors.Black, Colors.Black);
    public static readonly NotchFill SeeThrough = new(NotchFillKind.Clear, Colors.Black, Colors.Black);
    public static readonly NotchFill PaperFill = new(NotchFillKind.Paper, PaperTop, PaperBottom);

    /// <summary>
    /// The kind it's painted as on a head, given what it can do: Clear over a blur is glass with barely a tint, Smoke is Liquid
    /// Glass where there is some, else frosted glass, else a dark solid. What the surface draws is then one of the kinds every
    /// surface already knows how to paint.
    /// </summary>
    /// <param name="light">The system's appearance is light, so Paper is its cream.</param>
    public NotchFill For(bool canFrost, bool canLiquid, bool light = false) => this.Kind switch
    {
        NotchFillKind.Clear => canFrost ? new NotchFill(NotchFillKind.Glass, this.From.WithAlpha(ClearOpacity), this.From) : new NotchFill(NotchFillKind.Glass, this.From, this.From),
        NotchFillKind.Smoke when canLiquid => new NotchFill(NotchFillKind.LiquidGlass, this.From.WithAlpha(SmokeOpacity), this.From),
        NotchFillKind.Smoke when canFrost => new NotchFill(NotchFillKind.Glass, this.From.WithAlpha(SmokeOpacity), this.From),
        NotchFillKind.Smoke => new NotchFill(NotchFillKind.Color, Color.FromArgb("#1A1A1C"), Color.FromArgb("#1A1A1C")),
        NotchFillKind.Paper when light => new NotchFill(NotchFillKind.Gradient, Cream(this.From), Cream(this.To)),
        NotchFillKind.Paper => new NotchFill(NotchFillKind.Gradient, this.From, this.To),
        _ => this
    };

    /// <summary>Paper's cream for one of its warm darks: the bottom's for the bottom, the top's for anything else.</summary>
    static Color Cream(Color dark) => dark.ToArgbHex() == PaperBottom.ToArgbHex() ? PaperLightBottom : PaperLightTop;

    /// <summary>How the words on a surface with this fill are drawn: shadowed over Clear, in ink on Paper's cream.</summary>
    public Views.TextLook TextLook(bool light) => this.Kind switch
    {
        NotchFillKind.Clear => Views.TextLook.Shadowed,
        NotchFillKind.Paper when light => Views.TextLook.Ink,
        _ => Views.TextLook.Plain
    };

    public bool IsGlass => this.Kind == NotchFillKind.Glass;

    public bool IsLiquidGlass => this.Kind == NotchFillKind.LiquidGlass;

    /// <summary>The colour along the top edge, where the notch meets the menu bar.</summary>
    public Color Top => this.Kind switch
    {
        NotchFillKind.Black => Colors.Black,
        // A tint that already says how much of it shows (Clear's, Smoke's) keeps it.
        NotchFillKind.Glass => this.From.Alpha < 1 ? this.From : this.From.WithAlpha(GlassOpacity),
        NotchFillKind.Clear => this.From.WithAlpha(GlassOpacity),
        NotchFillKind.Smoke => Color.FromArgb("#1A1A1C"),
        NotchFillKind.Paper => this.From,
        // The glass is the head's own view, under a clear Border.
        NotchFillKind.LiquidGlass => Colors.Transparent,
        _ => this.From
    };

    public Color Bottom => this.Kind switch
    {
        NotchFillKind.Gradient => this.To,
        NotchFillKind.Paper => this.To,
        _ => this.Top
    };

    /// <summary>The colour <paramref name="fraction"/> of the way down: for a piece laid over the fill, like a fade.</summary>
    public Color At(double fraction)
    {
        var t = (float)Math.Clamp(fraction, 0, 1);
        var (a, b) = (this.Top, this.Bottom);
        return new Color(a.Red + (b.Red - a.Red) * t, a.Green + (b.Green - a.Green) * t, a.Blue + (b.Blue - a.Blue) * t, a.Alpha + (b.Alpha - a.Alpha) * t);
    }

    public Brush ToBrush() => this.Kind is NotchFillKind.Gradient or NotchFillKind.Paper
        ? new LinearGradientBrush([new GradientStop(this.Top, 0), new GradientStop(this.Bottom, 1)], new Point(0, 0), new Point(0, 1))
        : new SolidColorBrush(this.Top);

    /// <summary>The same fill with its own top edge only: for a piece that sits wholly in the top band.</summary>
    public NotchFill TopOnly() => this.Kind switch
    {
        // Paper stays Paper, so by day its top is cream too.
        NotchFillKind.Paper => new NotchFill(NotchFillKind.Paper, this.From, this.From),
        NotchFillKind.Gradient => new NotchFill(NotchFillKind.Color, this.Top, this.Top),
        _ => this
    };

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

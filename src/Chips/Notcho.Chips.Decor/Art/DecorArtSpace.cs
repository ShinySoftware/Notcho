using Notcho.Platform;
using static Notcho.Decor.Shapes;

namespace Notcho.Decor;

/// <summary>
/// The two space themes' pieces, drawn for Notcho from shapes like the rest: the starship console's panel blocks and its
/// elbow, and the galaxy's stars, ringed planet, bolts and little ships.
/// </summary>
sealed partial class DecorArt
{
    // ---------------------------------------------------------------------------------------------
    // Starship
    // ---------------------------------------------------------------------------------------------

    /// <summary>From one console block's middle to the next: the block and a small gap.</summary>
    public const double PanelSpacing = 40;

    /// <summary>The console's colours: soft orange, peach, lilac, periwinkle, sand and a dusty red.</summary>
    public static readonly uint[] PanelColours = [0xFFFF9966, 0xFFFFCC99, 0xFFCC99CC, 0xFF9999FF, 0xFFFFCC66, 0xFFCC6666];

    /// <summary>
    /// A block of the console along the edge, lit: a bar in the colour, its outer end rounded on every other one, with a
    /// little label notch at its end as consoles have.
    /// </summary>
    public DecorSprite PanelBlock(uint colour, bool rounded) => this.Sprite($"panel-{colour:X8}-{rounded}", PanelSpacing - 4, 14, c => this.Block(c, colour, rounded, 1));

    /// <summary>The same block dimmed, under the lit one, so a block going quiet never leaves a gap.</summary>
    public DecorSprite PanelBlockDim(uint colour, bool rounded) => this.Sprite($"panel-dim-{colour:X8}-{rounded}", PanelSpacing - 4, 14, c => this.Block(c, colour, rounded, 0.35));

    void Block(DecorCanvas c, uint colour, bool rounded, double opacity)
    {
        var w = (PanelSpacing - 4) * u;
        var bar = Box(w / 2, 7 * u, w / 2, 5 * u, rounded ? 5 * u : 1.2 * u);
        c.Glow(w / 2, 7 * u, w * 0.55, colour, 0.18 * opacity);
        c.Fill(bar, colour, opacity);
        c.Fill(Within(bar, Box(w - 5 * u, 7 * u, 1.6 * u, 3 * u)), Hue.Darker(colour, 0.45), opacity);
    }

    /// <summary>
    /// The console's elbow for the corner: a broad bar down the side sweeping round into a narrow one along the top, its
    /// outer corner rounded and its inner one filleted, in two colours with a gap between, and a small block past its end.
    /// </summary>
    public DecorSprite Elbow() => this.Sprite("elbow", 66, 64, c =>
    {
        var elbow = Within(
            Union(
                Box(28 * u, 4.5 * u, 28 * u, 4.5 * u),
                Box(9 * u, 32 * u, 9 * u, 32 * u),
                Minus(Box(21 * u, 12 * u, 3 * u, 3 * u), Circle(24 * u, 15 * u, 6 * u))),
            Box(40 * u, 40 * u, 40 * u, 40 * u, 17 * u));
        c.Fill(Within(elbow, (x, y) => y - 40 * u), 0xFFCC99CC);
        c.Fill(Within(elbow, (x, y) => 42 * u - y), 0xFFFF9966);
        c.Fill(Box(62 * u, 4.5 * u, 4 * u, 4.5 * u, 4.5 * u), 0xFFFFCC99);
        c.Fill(Box(9 * u, 53 * u, 6 * u, 1 * u), Hue.Darker(0xFFFF9966, 0.45));
    });

    /// <summary>A star drifting past, a point of light with a soft glow: the console's view out of the window.</summary>
    public DecorSprite StarSpeck(double size, uint colour) => this.Sprite($"speck-{size}-{colour:X8}", size * 3, size * 3, c =>
    {
        var m = size * 1.5 * u;
        c.Glow(m, m, size * 1.5 * u, colour, 0.5);
        c.Fill(Circle(m, m, Math.Max(size * 0.35, 1.2) * u), Hue.Lighter(colour, 0.5));
    });

    // ---------------------------------------------------------------------------------------------
    // Galaxy
    // ---------------------------------------------------------------------------------------------

    /// <summary>From one star's middle to the next along the edge.</summary>
    public const double StarSpacing = 22;

    /// <summary>A four-pointed star hanging <paramref name="depth"/> units below the edge, <paramref name="size"/> units across.</summary>
    public DecorSprite Twinkle(double size, double depth, uint colour) => this.Sprite($"twinkle-{size}-{depth}-{colour:X8}", StarSpacing, depth + size + 4, c =>
    {
        var (cx, cy) = (StarSpacing / 2 * u, (depth + size / 2 + 2) * u);
        var r = size / 2 * u;
        c.Glow(cx, cy, r * 1.8, colour, 0.55);
        c.Fill(Union(Line(cx - r, cy, cx + r, cy, 0.35 * u), Line(cx, cy - r, cx, cy + r, 0.35 * u)), colour, 0.9);
        c.Fill(Circle(cx, cy, Math.Max(0.8, size * 0.14) * u), 0xFFFFFFFF);
    });

    /// <summary>A ringed planet for the corner, its moon beside it: the ring's far side behind the planet, its near side in front.</summary>
    public DecorSprite RingedPlanet() => this.Sprite("planet", 64, 52, c =>
    {
        var (cx, cy) = (27 * u, 24 * u);
        Shape Ring(double band) => Turned(Minus(Ellipse(cx, cy, 25 * u, 7 * u), Ellipse(cx, cy, (25 - band) * u, (7 - band * 0.4) * u)), cx, cy, -16);
        var planet = Circle(cx, cy, 13.5 * u);
        c.Glow(cx, cy, 22 * u, 0xFFE8A864, 0.25);
        c.Fill(Ring(5), 0xFFD9C29A, 0.8);
        c.Fill(planet, 0xFFC97B4A);
        foreach (var (y, colour) in new[] { (-6.0, 0xFFE0A070u), (-1.0, 0xFFA85E3A), (4.5, 0xFFE0A070) })
            c.Fill(Within(planet, Box(cx, cy + y * u, 14 * u, 1.4 * u)), colour, 0.8);
        c.Fill(Within(planet, Circle(cx - 5 * u, cy - 5 * u, 7.5 * u)), 0xFFFFFFFF, 0.15);
        // The near half of the ring, over the planet.
        c.Fill(Within(Ring(5), Turned((x, y) => cy - y, cx, cy, -16)), 0xFFEBD8B2, 0.9);
        c.Fill(Circle(56 * u, 9 * u, 4.5 * u), 0xFFB8BCC6);
        c.Fill(Circle(54.6 * u, 7.6 * u, 1.3 * u), 0xFF8E939E);
    });

    /// <summary>A laser bolt streaking down: a white core in its colour, glowing.</summary>
    public DecorSprite Bolt(uint colour) => this.Sprite($"bolt-{colour:X8}", 10, 32, c =>
    {
        c.Glow(5 * u, 16 * u, 10 * u, colour, 0.45);
        c.Fill(Line(5 * u, 4 * u, 5 * u, 28 * u, 2.2 * u), colour);
        c.Fill(Line(5 * u, 6 * u, 5 * u, 26 * u, 0.9 * u), 0xFFFFFFFF);
    });

    /// <summary>
    /// A little starfighter of Notcho's own, diving nose first: a dart-shaped hull, swept wings with stripes, a cockpit,
    /// and its engines glowing behind it.
    /// </summary>
    public DecorSprite Starfighter() => this.Sprite("fighter", 26, 30, c =>
    {
        c.Glow(13 * u, 3 * u, 7 * u, 0xFF6EC8FF, 0.8);
        c.Fill(Triangle(1 * u, 6 * u, 25 * u, 6 * u, 13 * u, 22 * u), 0xFF8C93A0);
        c.Fill(Within(Triangle(1 * u, 6 * u, 25 * u, 6 * u, 13 * u, 22 * u), Box(13 * u, 9 * u, 12 * u, 1 * u)), 0xFFE0533F);
        c.Fill(Triangle(9 * u, 4 * u, 17 * u, 4 * u, 13 * u, 29 * u), 0xFFCDD2DA);
        c.Fill(Ellipse(13 * u, 16 * u, 2 * u, 3.4 * u), 0xFF2B3A55);
        c.Fill(Ellipse(12.4 * u, 15 * u, 0.7 * u, 1.2 * u), 0xFFFFFFFF, 0.6);
    });
}

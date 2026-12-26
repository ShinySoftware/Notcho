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

    /// <summary>How deep the console's bars are from the edge, in units: the elbow's top arm is the same.</summary>
    public const double PanelDepth = 9;

    /// <summary>From the start of one run of bars to the next: long, so the edge reads as a few bars, not a row of buttons.</summary>
    public const double PanelSpacing = 168;

    /// <summary>The gap between two bars, black as the console's own.</summary>
    const double PanelGap = 5;

    /// <summary>The console's colours: soft orange, peach, lilac, periwinkle, sand and a dusty red.</summary>
    public static readonly uint[] PanelColours = [0xFFFF9966, 0xFFFFCC99, 0xFFCC99CC, 0xFF9999FF, 0xFFFFCC66, 0xFFCC6666];

    /// <summary>
    /// The runs of bars along the edge, taken in turn: each a few bars (their lengths as parts of the run, and colours),
    /// flush on the edge, with a black gap between and a rounded cap where a run says so.
    /// </summary>
    static readonly (double Length, uint Colour, bool Cap)[][] Runs =
    [
        [(0.62, 0xFFFF9966, false), (0.38, 0xFFFFCC99, false)],
        [(0.18, 0xFFCC99CC, false), (0.82, 0xFF9999FF, false)],
        [(0.47, 0xFFFFCC66, false), (0.09, 0xFFCC6666, false), (0.44, 0xFFFF9966, true)],
    ];

    /// <summary>How many runs there are, for the string to take in turn.</summary>
    public static int PanelRuns => Runs.Length;

    /// <summary>A run of the console's bars, flush on the edge.</summary>
    public DecorSprite PanelRun(int index) => this.Sprite($"run-{index}", PanelSpacing, PanelDepth + 1, c =>
    {
        var room = PanelSpacing - PanelGap * Runs[index].Length;
        var x = 0.0;
        foreach (var (length, colour, cap) in Runs[index])
        {
            var w = room * length;
            c.Fill(Box((x + w / 2) * u, PanelDepth / 2 * u, w / 2 * u, PanelDepth / 2 * u, cap ? PanelDepth / 2 * u : 0), colour);
            x += w + PanelGap;
        }
    });

    /// <summary>
    /// The console's sweep for the corner: a broad arm down the side curving round into the edge's bar along the top, its
    /// outer corner swept wide and its inner one filleted, ending in a rounded cap, with a black cut across it lower down
    /// and a short bar past its end.
    /// </summary>
    public DecorSprite Elbow() => this.Sprite("elbow", 68, 66, c =>
    {
        const double arm = 26;
        var sweep = Within(
            Union(
                Box(30 * u, PanelDepth / 2 * u, 30 * u, PanelDepth / 2 * u),
                Box(arm / 2 * u, 30 * u, arm / 2 * u, 30 * u),
                Minus(Box((arm + 5) * u, (PanelDepth + 5) * u, 5 * u, 5 * u), Circle((arm + 10) * u, (PanelDepth + 10) * u, 10 * u))),
            Box(40 * u, 40 * u, 40 * u, 40 * u, 24 * u));
        c.Fill(Within(sweep, (x, y) => y - 42 * u), 0xFFFF9966);
        c.Fill(Box(arm / 2 * u, 55 * u, arm / 2 * u, 9 * u, 0), 0xFFCC99CC);
        c.Fill(Box(64 * u, PanelDepth / 2 * u, 4 * u, PanelDepth / 2 * u), 0xFFFFCC99);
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

using Notcho.Platform;
using static Notcho.Decor.Shapes;

namespace Notcho.Decor;

/// <summary>
/// Every theme's pieces, drawn for Notcho from shapes (nothing comes from another project): bulbs, wire, drips, chips,
/// icicles, hearts, bunting, and what goes in the corners and falls. All painted hanging down from the top edge, in
/// points times <c>u</c>, the size chosen in Settings.
/// </summary>
sealed partial class DecorArt(double u, bool eightBit)
{
    DecorSprite Sprite(string id, double width, double height, Action<DecorCanvas> draw)
        => DecorCanvas.Sprite(id, width * u, height * u, eightBit, draw);

    // ---------------------------------------------------------------------------------------------
    // Lights
    // ---------------------------------------------------------------------------------------------

    /// <summary>From one bulb's middle to the next, in units.</summary>
    public const double BulbSpacing = 34;

    /// <summary>How far below the edge the wire runs, in units: where each bulb's socket hangs from.</summary>
    const double WireDepth = 3;

    /// <summary>A bulb lit: its glass in the colour, a highlight, and its light round it.</summary>
    public DecorSprite Bulb(uint colour) => this.Sprite($"bulb-{colour:X8}", 26, 34, c =>
    {
        var (cx, gy) = (13 * u, (WireDepth + 5.2 + 7.2) * u);
        c.Glow(cx, gy, 12.5 * u, colour, 0.9);
        c.Glow(cx, gy, 7.5 * u, Hue.Lighter(colour, 0.4), 0.5);
        this.Socket(c);
        c.Fill(Ellipse(cx, gy, 4.6 * u, 7.2 * u), colour);
        c.Fill(Ellipse(cx, gy + 1.5 * u, 3.4 * u, 5 * u), Hue.Lighter(colour, 0.35), 0.5);
        c.Fill(Ellipse(cx - 1.6 * u, gy - 2.6 * u, 1.2 * u, 2.4 * u), 0xFFFFFFFF, 0.6);
    });

    /// <summary>The same bulb unlit, under the lit one, so a twinkle or a chase never leaves a gap in the string.</summary>
    public DecorSprite UnlitBulb(uint colour) => this.Sprite($"unlit-{colour:X8}", 26, 34, c =>
    {
        var (cx, gy) = (13 * u, (WireDepth + 5.2 + 7.2) * u);
        this.Socket(c);
        c.Fill(Ellipse(cx, gy, 4.6 * u, 7.2 * u), Hue.Darker(colour, 0.6));
        c.Fill(Ellipse(cx - 1.6 * u, gy - 2.6 * u, 1.1 * u, 2.2 * u), 0xFFFFFFFF, 0.18);
    });

    void Socket(DecorCanvas c) => c.Fill(Box(13 * u, (WireDepth + 2.9) * u, 2.6 * u, 2.9 * u, 0.7 * u), 0xFF2B3B2B);

    /// <summary>The wire between two bulbs, sagging a little.</summary>
    public DecorSprite Wire(double spacing, uint colour, double sag = 6) => this.Sprite($"wire-{spacing}-{colour:X8}-{sag}", spacing, WireDepth + sag + 2, c =>
    {
        var (w, a, s) = (spacing * u, WireDepth * u, sag * u);
        c.Fill(Curve(x => a + 4 * s * (x / w) * (1 - x / w), x => 4 * s * (1 - 2 * x / w) / w, 0.9 * u), colour);
    });

    /// <summary>A sprig of holly for a corner: two leaves and three berries.</summary>
    public DecorSprite Holly() => this.Sprite("holly", 44, 44, c =>
    {
        const uint leaf = 0xFF2F7A43;
        c.Fill(Turned(Ellipse(18 * u, 11 * u, 12 * u, 5 * u), 18 * u, 11 * u, 20), Hue.Darker(leaf, 0.25));
        c.Fill(Turned(Ellipse(17 * u, 10 * u, 11 * u, 4.4 * u), 17 * u, 10 * u, 20), leaf);
        c.Fill(Turned(Ellipse(11 * u, 19 * u, 12 * u, 5 * u), 11 * u, 19 * u, 68), Hue.Darker(leaf, 0.25));
        c.Fill(Turned(Ellipse(10 * u, 18 * u, 11 * u, 4.4 * u), 10 * u, 18 * u, 68), leaf);
        c.Fill(Line(8 * u, 4 * u, 27 * u, 15 * u, 0.5 * u), Hue.Lighter(leaf, 0.3), 0.7);
        c.Fill(Line(5 * u, 8 * u, 15 * u, 28 * u, 0.5 * u), Hue.Lighter(leaf, 0.3), 0.7);
        foreach (var (x, y) in new[] { (21.0, 19.0), (26.0, 16.0), (24.5, 23.5) })
        {
            c.Fill(Circle(x * u, y * u, 3.2 * u), 0xFFC62828);
            c.Fill(Circle((x - 1) * u, (y - 1) * u, 1 * u), 0xFFFFFFFF, 0.6);
        }
    });

    // ---------------------------------------------------------------------------------------------
    // What falls
    // ---------------------------------------------------------------------------------------------

    /// <summary>A snowflake: a soft white dot.</summary>
    public DecorSprite Snow(double size) => this.Sprite($"snow-{size}", size * 1.6, size * 1.6, c =>
    {
        var m = size * 0.8 * u;
        c.Glow(m, m, m, 0xFFFFFFFF, 0.55);
        c.Fill(Circle(m, m, size * 0.34 * u), 0xFFFFFFFF, 0.95);
    });

    /// <summary>A scrap of confetti.</summary>
    public DecorSprite Confetti(uint colour) => this.Sprite($"confetti-{colour:X8}", 5, 8, c =>
    {
        c.Fill(Box(2.5 * u, 4 * u, 1.6 * u, 3.2 * u, 0.4 * u), colour);
        c.Fill(Box(2 * u, 3 * u, 0.6 * u, 1.8 * u), 0xFFFFFFFF, 0.35);
    });

    /// <summary>An autumn leaf.</summary>
    public DecorSprite Leaf(uint colour) => this.Sprite($"leaf-{colour:X8}", 14, 14, c =>
    {
        var blade = Turned(Union(Ellipse(7 * u, 7 * u, 5.6 * u, 3.2 * u), Triangle(11 * u, 5 * u, 13.4 * u, 7 * u, 11 * u, 9 * u)), 7 * u, 7 * u, -35);
        c.Fill(blade, colour);
        c.Fill(Turned(Line(2 * u, 7 * u, 12 * u, 7 * u, 0.4 * u), 7 * u, 7 * u, -35), Hue.Darker(colour, 0.35));
    });

    /// <summary>A heart.</summary>
    public DecorSprite SmallHeart(uint colour) => this.Sprite($"heart-{colour:X8}", 10, 10, c =>
    {
        c.Fill(Heart(5 * u, 5 * u, 9 * u), colour);
        c.Fill(Circle(3.3 * u, 3.3 * u, 1 * u), 0xFFFFFFFF, 0.5);
    });

    // ---------------------------------------------------------------------------------------------
    // Notcho
    // ---------------------------------------------------------------------------------------------

    const uint Cheese = 0xFFF7B526;
    const uint CheeseShade = 0xFFDB8E12;
    const uint Tortilla = 0xFFEBB955;
    const uint Pepper = 0xFF3E9A3A;

    /// <summary>From one drip's middle to the next: they touch, so the cheese along the edge runs on unbroken.</summary>
    public const double DripSpacing = 22;

    /// <summary>A drip of melted cheese <paramref name="length"/> units long, from a band along the edge, maybe with a jalapeño slice on it.</summary>
    public DecorSprite Drip(double length, bool pepper) => this.Sprite($"drip-{length}-{pepper}", DripSpacing, length + 6, c =>
    {
        var cx = DripSpacing / 2 * u;
        var band = Box(cx, 2.5 * u, (DripSpacing / 2 + 1) * u, 3.5 * u);
        var drip = Union(Line(cx, 4 * u, cx, length * u, 3 * u), Circle(cx, length * u, 3.9 * u));
        var cheese = Melt(band, drip, 3 * u);
        c.Fill((x, y) => cheese(x, y - 0.9 * u), CheeseShade);
        c.Fill(cheese, Cheese);
        c.Fill(Line(cx - 1.4 * u, 6 * u, cx - 1.4 * u, (length - 1) * u, 0.8 * u), 0xFFFFE6A0, 0.65);
        if (pepper)
            this.Slice(c, cx, length * 0.5 * u, 5.5);
    });

    /// <summary>A slice of jalapeño: a green ring with seeds.</summary>
    void Slice(DecorCanvas c, double cx, double cy, double radius)
    {
        c.Fill(Minus(Circle(cx, cy, radius * u), Circle(cx, cy, radius * 0.62 * u)), Pepper);
        c.Fill(Circle(cx, cy, radius * 0.62 * u), 0xFFD9E8A8);
        foreach (var angle in new[] { 20.0, 140.0, 260.0 })
        {
            var a = angle * Math.PI / 180;
            c.Fill(Circle(cx + Math.Cos(a) * radius * 0.32 * u, cy + Math.Sin(a) * radius * 0.32 * u, 0.9 * u), 0xFFF4F0D8);
        }
    }

    /// <summary>
    /// A drop of melted cheese falling, <paramref name="size"/> units across: round below, drawn out to a point above where
    /// it pulled away, with a warm glow round it as snow has a white one.
    /// </summary>
    public DecorSprite CheeseDrop(double size) => this.Sprite($"cheese-drop-{size}", size * 1.8, size * 2.6, c =>
    {
        var (cx, r) = (size * 0.9 * u, size * 0.5 * u);
        var cy = size * 2.6 * u - r - size * 0.35 * u;
        var drop = Melt(Circle(cx, cy, r), Triangle(cx, cy - r * 2.6, cx + r * 0.55, cy - r * 0.4, cx - r * 0.55, cy - r * 0.4), r * 0.5);
        c.Glow(cx, cy - r * 0.3, size * 0.9 * u, Cheese, 0.35);
        c.Fill((x, y) => drop(x, y - 0.7 * u), CheeseShade);
        c.Fill(drop, Cheese);
        c.Fill(Ellipse(cx - r * 0.35, cy - r * 0.25, r * 0.22, r * 0.4), 0xFFFFF1C2, 0.75);
    });

    /// <summary>A shred of grated cheese, <paramref name="length"/> units long, tumbling at <paramref name="turn"/> degrees.</summary>
    public DecorSprite CheeseShred(double length, double turn) => this.Sprite($"cheese-shred-{length}-{turn}", length + 2, length + 2, c =>
    {
        var m = (length + 2) / 2 * u;
        var shred = Turned(Box(m, m, length / 2 * u, 1.3 * u, 1.3 * u), m, m, turn);
        c.Fill((x, y) => shred(x, y - 0.5 * u), CheeseShade);
        c.Fill(shred, Cheese);
        c.Fill(Turned(Line(m - length * 0.3 * u, m - 0.3 * u, m + length * 0.15 * u, m - 0.3 * u, 0.25 * u), m, m, turn), 0xFFFFE6A0, 0.7);
    });

    /// <summary>A falling slice of jalapeño.</summary>
    public DecorSprite Jalapeno() => this.Sprite("jalapeno", 12, 12, c => this.Slice(c, 6 * u, 6 * u, 5.5));

    /// <summary>A tortilla chip, <paramref name="size"/> units across, turned.</summary>
    public DecorSprite Chip(double size, double turn) => this.Sprite($"chip-{size}-{turn}", size, size, c => this.ChipAt(c, size / 2, size / 2, size * 0.42, turn));

    void ChipAt(DecorCanvas c, double x, double y, double r, double turn)
    {
        Shape Corner(double angle, double reach) => Turned(Triangle(
            x * u, (y - reach) * u,
            (x + reach * 0.87) * u, (y + reach * 0.5) * u,
            (x - reach * 0.87) * u, (y + reach * 0.5) * u), x * u, y * u, angle);
        var chip = Corner(turn, r);
        c.Fill((px, py) => chip(px, py) - 0.8 * u, Hue.Darker(Tortilla, 0.22));
        c.Fill(chip, Tortilla);
        foreach (var (dx, dy) in new[] { (-0.2, 0.15), (0.25, 0.2), (0.0, -0.25) })
            c.Fill(Circle((x + dx * r) * u, (y + dy * r) * u, 0.7 * u), Hue.Darker(Tortilla, 0.35), 0.6);
    }

    /// <summary>A corner's pile of chips with cheese melting over them.</summary>
    public DecorSprite ChipPile() => this.Sprite("chips", 56, 56, c =>
    {
        this.ChipAt(c, 30, 15, 13, 15);
        this.ChipAt(c, 14, 28, 12, -20);
        this.ChipAt(c, 34, 34, 11, 50);
        var cheese = Melt(Melt(Circle(20 * u, 12 * u, 7 * u), Line(20 * u, 12 * u, 22 * u, 30 * u, 2.6 * u), 3 * u), Circle(22 * u, 30 * u, 3.4 * u), 2 * u);
        c.Fill((x, y) => cheese(x, y - 0.8 * u), CheeseShade);
        c.Fill(cheese, Cheese);
        this.Slice(c, 40 * u, 46 * u, 5);
    });

    // ---------------------------------------------------------------------------------------------
    // Spooky
    // ---------------------------------------------------------------------------------------------

    /// <summary>A cobweb in the corner, and its spider.</summary>
    public DecorSprite Cobweb() => this.Sprite("cobweb", 64, 64, c =>
    {
        const uint silk = 0xFFEDEDED;
        double[] angles = [2, 24, 46, 68, 88];
        foreach (var angle in angles)
        {
            var a = angle * Math.PI / 180;
            c.Fill(Line(0, 0, Math.Cos(a) * 62 * u, Math.Sin(a) * 62 * u, 0.45 * u), silk, 0.75);
        }
        foreach (var r in new[] { 14.0, 26.0, 38.0, 50.0 })
        {
            for (var i = 0; i < angles.Length - 1; i++)
            {
                var (a0, a1) = (angles[i] * Math.PI / 180, angles[i + 1] * Math.PI / 180);
                // The thread sags in a little between two spokes.
                var (mx, my) = (Math.Cos((a0 + a1) / 2) * r * 0.9, Math.Sin((a0 + a1) / 2) * r * 0.9);
                c.Fill(Line(Math.Cos(a0) * r * u, Math.Sin(a0) * r * u, mx * u, my * u, 0.4 * u), silk, 0.65);
                c.Fill(Line(mx * u, my * u, Math.Cos(a1) * r * u, Math.Sin(a1) * r * u, 0.4 * u), silk, 0.65);
            }
        }
        c.Fill(Line(36 * u, 22 * u, 36 * u, 46 * u, 0.35 * u), silk, 0.7);
        foreach (var side in new[] { -1.0, 1.0 })
        {
            foreach (var (dy, reach) in new[] { (-2.0, 4.5), (0.0, 5.0), (2.0, 4.6), (3.6, 3.8) })
                c.Fill(Line(36 * u, (48 + dy) * u, (36 + side * reach) * u, (48 + dy + 2.2) * u, 0.5 * u), 0xFF141414);
        }
        c.Fill(Circle(36 * u, 47 * u, 2.4 * u), 0xFF141414);
        c.Fill(Circle(36 * u, 50.5 * u, 3.2 * u), 0xFF141414);
    });

    // ---------------------------------------------------------------------------------------------
    // Winter
    // ---------------------------------------------------------------------------------------------

    /// <summary>From one icicle's middle to the next.</summary>
    public const double IcicleSpacing = 14;

    /// <summary>An icicle <paramref name="length"/> units long, hanging from under the snow.</summary>
    public DecorSprite Icicle(double length) => this.Sprite($"icicle-{length}", 10, length + 4, c =>
    {
        var tip = (length + 3) * u;
        c.Fill(Triangle(1 * u, 3 * u, 9 * u, 3 * u, 5 * u, tip), Hue.Alpha(0xFFD3E9FF, 0.82));
        c.Fill(Triangle(2.6 * u, 3 * u, 4.6 * u, 3 * u, 4.6 * u, tip - 3 * u), 0xFFFFFFFF, 0.6);
    });

    /// <summary>The ridge of snow along the edge, between two icicles.</summary>
    public DecorSprite SnowRidge() => this.Sprite("ridge", IcicleSpacing, 8, c =>
    {
        var w = IcicleSpacing * u;
        Func<double, double> top = x => (3.8 + 1.6 * Math.Cos(2 * Math.PI * x / w)) * u;
        c.Fill((x, y) => y - top(x) - 1 * u, 0xFFC9D8EA);
        c.Fill(Above(top), 0xFFF7FBFF);
    });

    // ---------------------------------------------------------------------------------------------
    // Hearts and the party
    // ---------------------------------------------------------------------------------------------

    public const double HeartSpacing = 30;

    /// <summary>A heart hanging from the string on a short thread.</summary>
    public DecorSprite HangingHeart(uint colour) => this.Sprite($"hanging-{colour:X8}", 18, 26, c =>
    {
        c.Fill(Line(9 * u, 2 * u, 9 * u, 8 * u, 0.4 * u), 0xFFF4A6C0);
        c.Glow(9 * u, 15 * u, 10 * u, colour, 0.35);
        c.Fill(Heart(9 * u, 15 * u, 15 * u), colour);
        c.Fill(Circle(6 * u, 12 * u, 1.6 * u), 0xFFFFFFFF, 0.5);
    });

    public const double FlagSpacing = 22;

    /// <summary>A bunting flag.</summary>
    public DecorSprite Flag(uint colour) => this.Sprite($"flag-{colour:X8}", 20, 24, c =>
    {
        var flag = Triangle(1 * u, 2 * u, 19 * u, 2 * u, 10 * u, 22 * u);
        c.Fill((x, y) => flag(x, y - 0.8 * u), Hue.Darker(colour, 0.3));
        c.Fill(flag, colour);
        c.Fill(Triangle(3 * u, 2.5 * u, 9 * u, 2.5 * u, 6.5 * u, 9 * u), 0xFFFFFFFF, 0.25);
    });

    /// <summary>A party popper for a corner: a striped cone pointing into it, and streamers and confetti flying out.</summary>
    public DecorSprite Popper() => this.Sprite("popper", 60, 60, c =>
    {
        uint[] colours = [0xFFFF5A5F, 0xFF4D96FF, 0xFFFFD93D, 0xFF6BCB77, 0xFF9B5DE5];
        for (var i = 0; i < colours.Length; i++)
        {
            var a = (8 + i * 18.5) * Math.PI / 180;
            var (dx, dy) = (Math.Cos(a), Math.Sin(a));
            // A streamer, wavy, from the cone's mouth outwards.
            Shape streamer = (x, y) =>
            {
                var along = (x / u - 4) * dx + (y / u - 4) * dy;
                var off = -(x / u - 4) * dy + (y / u - 4) * dx;
                return along is < 20 or > 56 ? 1 : (Math.Abs(off - 2.2 * Math.Sin(along * 0.55)) - 0.9) * u;
            };
            c.Fill(streamer, colours[i]);
            c.Fill(Circle((4 + dx * 50) * u, (4 + dy * 50) * u, 1.6 * u), colours[(i + 2) % colours.Length]);
        }
        var cone = Triangle(1 * u, 1 * u, 24 * u, 13 * u, 13 * u, 24 * u);
        c.Fill(cone, 0xFFFFC53D);
        c.Fill(Within(cone, Line(1 * u, 13 * u, 13 * u, 1 * u, 1.6 * u)), 0xFFFF5A5F);
        c.Fill(Within(cone, Line(1 * u, 23 * u, 23 * u, 1 * u, 1.6 * u)), 0xFFFF5A5F);
    });

    // ---------------------------------------------------------------------------------------------
    // Celebrations
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// A tortilla chip as Notcho's website draws it, <paramref name="size"/> units across: golden, outlined in toasted
    /// brown, a wave of cheese along it and a few toasted spots. Drawn upright; it tumbles as it falls.
    /// </summary>
    public DecorSprite NachoChip(double size) => this.Sprite($"nacho-{size}", size, size, c =>
    {
        var k = size / 40 * u;
        var chip = Triangle(5 * k, 34 * k, 20 * k, 4 * k, 36 * k, 31 * k);
        c.Fill((x, y) => chip(x, y) - 1.3 * k, 0xFF9C5A0C);
        c.Fill((x, y) => chip(x, y) + 1.3 * k, 0xFFF4B23E);
        c.Fill(Union(Quadratic(11 * k, 27 * k, 15.5 * k, 33 * k, 20 * k, 27 * k, 2.25 * k), Quadratic(20 * k, 27 * k, 24 * k, 32.5 * k, 28.5 * k, 27.5 * k, 2.25 * k)), 0xFFFFD23F);
        c.Fill(Circle(19 * k, 17 * k, 1.6 * k), 0xFFB9701A, 0.6);
        c.Fill(Circle(25 * k, 22 * k, 1.2 * k), 0xFFB9701A, 0.6);
    });

    /// <summary>A slice of jalapeño, as the website's: dark skin, green flesh, pale middle and its seeds.</summary>
    public DecorSprite PepperSlice(double size) => this.Sprite($"pepper-{size}", size, size, c =>
    {
        var k = size / 40 * u;
        c.Fill(Circle(20 * k, 20 * k, 15 * k), 0xFF2E7D32);
        c.Fill(Circle(20 * k, 20 * k, 12 * k), 0xFF8BC34A);
        c.Fill(Circle(20 * k, 20 * k, 9 * k), 0xFFC5E1A5);
        foreach (var (x, y) in new[] { (20.0, 14.0), (25.0, 18.0), (24.0, 24.0), (16.0, 24.0), (15.0, 18.0) })
            c.Fill(Circle(x * k, y * k, 1.8 * k), 0xFFFFF6C8);
    });

    /// <summary>A cube of tomato.</summary>
    public DecorSprite Tomato(double size) => this.Sprite($"tomato-{size}", size, size, c =>
    {
        var k = size / 40 * u;
        var cube = Box(20 * k, 20 * k, 11 * k, 10 * k, 5 * k);
        c.Fill((x, y) => cube(x, y) - 1.1 * k, 0xFF7A1A12);
        c.Fill((x, y) => cube(x, y) + 1.1 * k, 0xFFE53935);
        c.Fill(Quadratic(14 * k, 16 * k, 18 * k, 13 * k, 23 * k, 15 * k, 1.5 * k), 0xFFFF8A80);
        c.Fill(Circle(22 * k, 23 * k, 2 * k), 0xFFFFD0C4, 0.8);
    });

    /// <summary>A ring of red onion.</summary>
    public DecorSprite Onion(double size) => this.Sprite($"onion-{size}", size, size, c =>
    {
        var k = size / 40 * u;
        c.Fill(Ring(20 * k, 20 * k, 13 * k, 5 * k), 0xFF7A3F86);
        c.Fill(Ring(20 * k, 20 * k, 13 * k, 2.6 * k), 0xFFF3E6F6);
        c.Fill(Ring(20 * k, 20 * k, 7.5 * k, 2.4 * k), 0xFFE9D3EF);
    });

    /// <summary>A wedge of lime, cut side up: the rind, the flesh and its segments.</summary>
    public DecorSprite Lime(double size) => this.Sprite($"lime-{size}", size, size, c =>
    {
        var k = size / 40 * u;
        Shape Half(double r) => Within(Circle(20 * k, 26 * k, r * k), (x, y) => y - 26 * k);
        c.Fill((x, y) => Half(16)(x, y) - 1.2 * k, 0xFF33691E);
        c.Fill(Half(16), 0xFFCDDC39);
        c.Fill(Half(11.5), 0xFFE6EE9C);
        foreach (var (x, y) in new[] { (20.0, 15.0), (12.5, 18.5), (27.5, 18.5) })
            c.Fill(Line(20 * k, 26 * k, x * k, y * k, 0.8 * k), 0xFFCDDC39);
    });

    /// <summary>Half an avocado: dark skin, pale flesh and the stone.</summary>
    public DecorSprite Avocado(double size) => this.Sprite($"avocado-{size}", size, size, c =>
    {
        var k = size / 40 * u;
        var skin = Melt(Ellipse(20 * k, 15 * k, 9 * k, 11 * k), Circle(20 * k, 26 * k, 11.5 * k), 4 * k);
        c.Fill((x, y) => skin(x, y) - 1.1 * k, 0xFF1F3D10);
        c.Fill(skin, 0xFF558B2F);
        c.Fill((x, y) => skin(x, y) + 3.5 * k, 0xFFD4E157);
        c.Fill(Circle(20 * k, 23 * k, 7.3 * k), 0xFF4E2A10);
        c.Fill(Circle(20 * k, 23 * k, 5.7 * k), 0xFF8D5524);
        c.Fill(Circle(18 * k, 21 * k, 1.8 * k), 0xFFB9774A);
    });

    /// <summary>A slice of black olive.</summary>
    public DecorSprite Olive(double size) => this.Sprite($"olive-{size}", size, size, c =>
    {
        var k = size / 40 * u;
        c.Fill(Circle(20 * k, 20 * k, 13 * k), 0xFF000000);
        c.Fill(Circle(20 * k, 20 * k, 12 * k), 0xFF2B2B2B);
        c.Fill(Circle(20 * k, 20 * k, 4.5 * k), 0xFF22110A);
        c.Fill(Quadratic(13 * k, 15 * k, 16 * k, 11 * k, 21 * k, 11 * k, 1 * k), 0xFF6E6E6E);
    });

    /// <summary>A pinch of grated cheese: three wavy shreds.</summary>
    public DecorSprite CheesePinch(double size) => this.Sprite($"cheese-pinch-{size}", size, size, c =>
    {
        var k = size / 40 * u;
        // Each shred two curves end to end, the second bending back the other way, as the website's are.
        (double X0, double Y0, double C0X, double C0Y, double X1, double Y1, double C1X, double C1Y, double X2, double Y2)[] shreds =
        [
            (6, 14, 14, 8, 22, 14, 30, 20, 36, 16),
            (5, 24, 14, 19, 22, 25, 30, 31, 35, 23),
            (10, 33, 17, 29, 24, 33, 31, 37, 34, 31)
        ];
        foreach (var (r, colour) in new[] { (2.25, 0xFFFFB300u), (1.1, 0xFFFFE45Cu) })
        {
            foreach (var p in shreds)
            {
                c.Fill(Union(Quadratic(p.X0 * k, p.Y0 * k, p.C0X * k, p.C0Y * k, p.X1 * k, p.Y1 * k, r * k),
                    Quadratic(p.X1 * k, p.Y1 * k, p.C1X * k, p.C1Y * k, p.X2 * k, p.Y2 * k, r * k)), colour);
            }
        }
    });

    /// <summary>A dollop of salsa: a rounded red square and its shine.</summary>
    public DecorSprite Salsa(double size) => this.Sprite($"salsa-{size}", size, size, c =>
    {
        var k = size / 40 * u;
        c.Fill(Box(20 * k, 20 * k, 11 * k, 11 * k, 6 * k), 0xFFE53935);
        c.Fill(Box(16.5 * k, 14.5 * k, 3.5 * k, 2.5 * k, 2 * k), 0xFFFF8A80);
    });

    /// <summary>
    /// A firework's rocket climbing, pointing right (the head turns it): a bright head and a trail of sparks behind it
    /// that fades out.
    /// </summary>
    public DecorSprite Rocket() => this.Sprite("rocket", 40, 12, c =>
    {
        const uint gold = 0xFFFFD98A;
        // The trail: thin and faint far behind, thicker and brighter towards the head.
        for (var i = 0; i < 10; i++)
        {
            var from = 2 + i * 2.8;
            c.Fill(Line(from * u, 6 * u, (from + 2.8) * u, 6 * u, (0.4 + i * 0.09) * u), gold, 0.08 + i * 0.09);
        }
        c.Glow(33 * u, 6 * u, 6 * u, gold, 0.95);
        c.Fill(Circle(33 * u, 6 * u, 2.2 * u), 0xFFFFFFFF);
    });

    /// <summary>
    /// A spark of a burst in a colour, pointing the way it flies (right, until the head turns it): a white-hot head in a
    /// glow of the colour, and a streak of it behind that fades away.
    /// </summary>
    public DecorSprite Spark(uint colour) => this.Sprite($"spark-{colour:X8}", 44, 14, c =>
    {
        // A long streak: it points back to the burst's middle, so a ring of them draws the burst's lines.
        for (var i = 0; i < 12; i++)
        {
            var from = 1.5 + i * 2.6;
            c.Fill(Line(from * u, 7 * u, (from + 2.6) * u, 7 * u, (0.35 + i * 0.1) * u), colour, 0.06 + i * 0.075);
        }
        c.Glow(36 * u, 7 * u, 7 * u, colour, 1);
        c.Glow(36 * u, 7 * u, 4 * u, 0xFFFFFFFF, 0.5);
        c.Fill(Circle(36 * u, 7 * u, 2.4 * u), Hue.Lighter(colour, 0.7));
    });
}

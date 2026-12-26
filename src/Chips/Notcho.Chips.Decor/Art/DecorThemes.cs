using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Decor;

/// <summary>What each theme puts on the screen, built from its art and the settings, for the head to show.</summary>
static class DecorThemes
{
    /// <summary>Points to a unit at each size.</summary>
    public static double UnitOf(DecorSize size) => size switch
    {
        DecorSize.Small => 0.8,
        DecorSize.Large => 1.3,
        _ => 1
    };

    /// <summary>
    /// The scene for a theme. <paramref name="still"/> (Reduce Motion, Low Power Mode, on battery) lights everything
    /// steadily and lets nothing fall, so a head has nothing to animate at all.
    /// </summary>
    public static DecorScene Scene(DecorTheme theme, DecorSettings settings, bool still)
    {
        var art = new DecorArt(UnitOf(settings.DecorSize), settings.DecorStyle == DecorStyle.EightBit);
        var motion = still ? DecorBlinkKind.Steady : settings.DecorMotion;
        var (line, corner, fall) = Parts(theme, art, settings.DecorBulbs, motion);
        IReadOnlyList<string>? displays = settings.DecorAllDisplays ? null : settings.DecorDisplays;
        var key = String.Join('|', theme, settings.DecorBulbs, motion, settings.DecorFalling && !still, settings.DecorStyle, settings.DecorSize,
            settings.DecorEdges, displays == null ? "*" : String.Join(',', displays), settings.DecorOverWindows, settings.DecorInShares);
        return new DecorScene(key, line, corner, settings.DecorFalling && !still ? fall : null, settings.DecorEdges, displays, settings.DecorOverWindows, settings.DecorInShares);
    }

    /// <summary>How long a celebration plays, in seconds.</summary>
    public static double SecondsOf(DecorCelebrationLength length) => length switch
    {
        DecorCelebrationLength.Short => 4,
        DecorCelebrationLength.Long => 9,
        _ => 6
    };

    /// <summary>How much more of a celebration there is than to start with.</summary>
    public static double AmountOf(DecorCelebrationAmount amount) => amount switch
    {
        DecorCelebrationAmount.Few => 0.5,
        DecorCelebrationAmount.Lots => 1.6,
        _ => 1
    };

    /// <summary>
    /// A celebration, in the decorations' size and style, as long and as much as Settings says. <paramref name="still"/>
    /// (Reduce Motion, Low Power Mode, Battery Saver) has its pieces appear and fade rather than move. Painted afresh
    /// each time, so nothing of it is kept once it's over.
    /// </summary>
    public static DecorCelebration Celebration(DecorCelebrationKind kind, DecorSettings settings, bool still)
    {
        var art = new DecorArt(UnitOf(settings.DecorSize), settings.DecorStyle == DecorStyle.EightBit);
        var length = TimeSpan.FromSeconds(SecondsOf(settings.DecorCelebrationLength));
        var amount = AmountOf(settings.DecorCelebrationAmount);
        return kind switch
        {
            // As the website's: about one a 22 points across, 1.8 to 3.6 seconds each to fall, tumbling up to one and a
            // quarter turns either way and drifting up to 120 points, quicker as they go.
            DecorCelebrationKind.Nachos => new DecorRain(Nachos(art), 45 * amount, length, 2.7, 120, 1.25, 0, accelerates: true, still, most: 100),
            DecorCelebrationKind.Fireworks => new DecorFireworks(art.Rocket(), Sparks.Select(art.Spark).ToList(), 4 * amount * length.TotalSeconds / 6, length, still),
            // Paper flutters down at its own pace, swaying and spinning.
            _ => new DecorRain(Rainbow.Select(art.Confetti).ToList(), 60 * amount, length, 3.6, 60, 3, 26, accelerates: false, still, most: 140)
        };
    }

    /// <summary>
    /// What rains down for nachos, taken in turn: chips over half the time, at five sizes, and every fixin (jalapeño,
    /// tomato, onion, lime, avocado, cheese, olive, salsa) among them.
    /// </summary>
    static List<DecorSprite> Nachos(DecorArt art) =>
    [
        art.NachoChip(62), art.PepperSlice(36), art.NachoChip(38), art.Tomato(34), art.NachoChip(50), art.Onion(40), art.NachoChip(30),
        art.Lime(40), art.NachoChip(56), art.Avocado(42), art.NachoChip(44), art.CheesePinch(40), art.NachoChip(34), art.Olive(30),
        art.NachoChip(48), art.Salsa(32), art.NachoChip(40), art.PepperSlice(30), art.NachoChip(58), art.NachoChip(36)
    ];

    /// <summary>Fireworks' colours: red, gold, green, blue, purple, pink and silver.</summary>
    static readonly uint[] Sparks = [0xFFFF5A5F, 0xFFFFD93D, 0xFF6BCB77, 0xFF4D96FF, 0xFFB57BFF, 0xFFFF8FB1, 0xFFE8F1FF];

    static readonly uint[] Rainbow = [0xFFFF5A5F, 0xFFFFA62B, 0xFFFFD93D, 0xFF6BCB77, 0xFF4D96FF, 0xFF9B5DE5];

    /// <summary>The Christmas lights' colours.</summary>
    public static uint[] Bulbs(DecorBulbs bulbs) => bulbs switch
    {
        DecorBulbs.Warm => [0xFFFFD9A0],
        DecorBulbs.CandyCane => [0xFFE53935, 0xFFF5F5F5],
        _ => [0xFFE53935, 0xFF43A047, 0xFF1E88E5, 0xFFFFB300, 0xFFD81B60]
    };

    static (DecorString? Line, DecorSprite? Corner, DecorFall? Fall) Parts(DecorTheme theme, DecorArt art, DecorBulbs bulbs, DecorBlinkKind motion)
    {
        switch (theme)
        {
            case DecorTheme.Notcho:
                return (new DecorString(
                    [art.Drip(16, false), art.Drip(26, true), art.Drip(12, false), art.Drip(30, false), art.Drip(20, false), art.Drip(24, true), art.Drip(14, false)],
                    // Steady: each drip carries its piece of the band along the edge, which mustn't flicker in segments.
                    DecorArt.DripSpacing, null, _ => DecorBlink.Steady),
                    art.ChipPile(), CheeseFall(art));
            case DecorTheme.NewYear:
                uint[] gold = [0xFFFFC53D, 0xFFDDE6F0, 0xFFF5E2A8, 0xFFF2A88C];
                return (Lights(art, gold, 0xFF8C7A4A, motion), null,
                    new DecorFall([art.Confetti(0xFFFFC53D), art.Confetti(0xFFDDE6F0), art.Confetti(0xFFF5E2A8)], 22, 38, 18, 0.6));
            case DecorTheme.Spooky:
                return (Lights(art, [0xFFFF7A1A, 0xFF9B5DE5, 0xFF8BE04E], 0xFF4A4A4A, motion), art.Cobweb(),
                    new DecorFall([art.Leaf(0xFFE8742A), art.Leaf(0xFFC0392B), art.Leaf(0xFFE5A823), art.Leaf(0xFF8E5B2E)], 9, 35, 30, 0.2));
            case DecorTheme.Winter:
                return (new DecorString(
                    [art.Icicle(14), art.Icicle(22), art.Icicle(9), art.Icicle(18), art.Icicle(12), art.Icicle(26), art.Icicle(10)],
                    DecorArt.IcicleSpacing, art.SnowRidge(), Shimmer(motion)),
                    null, SnowFall(art));
            case DecorTheme.Hearts:
                return (new DecorString([art.HangingHeart(0xFFE63950), art.HangingHeart(0xFFFF8FB1), art.HangingHeart(0xFFC2185B)],
                    DecorArt.HeartSpacing, art.Wire(DecorArt.HeartSpacing, 0xFFF4A6C0, 4), i => Blink(motion, i, 0.55)),
                    null, new DecorFall([art.SmallHeart(0xFFE63950), art.SmallHeart(0xFFFF8FB1)], 8, 28, 24, 0.1));
            case DecorTheme.Party:
                return (new DecorString(Rainbow.Select(art.Flag).ToList(), DecorArt.FlagSpacing, art.Wire(DecorArt.FlagSpacing, 0xDDF2F2F2, 3), _ => DecorBlink.Steady),
                    art.Popper(), new DecorFall(Rainbow.Select(art.Confetti).ToList(), 16, 40, 20, 0.6));
            case DecorTheme.Starship:
                return (new DecorString(
                    DecorArt.PanelColours.Select((colour, i) => art.PanelBlock(colour, i % 2 == 0)).ToList(), DecorArt.PanelSpacing, null,
                    // The console goes about its work: a block dimming now and then, never all at once.
                    i => motion == DecorBlinkKind.Steady ? DecorBlink.Steady : Blink(DecorBlinkKind.Twinkle, i * 7 + 3, 0.35),
                    DecorArt.PanelColours.Select((colour, i) => art.PanelBlockDim(colour, i % 2 == 0)).ToList()),
                    art.Elbow(),
                    new DecorFall([art.StarSpeck(3, 0xFFFFFFFF), art.StarSpeck(2, 0xFFCFE0FF), art.StarSpeck(4, 0xFFFFE6C8), art.StarSpeck(2.5, 0xFFFFFFFF)], 26, 22, 0, 0));
            case DecorTheme.Galaxy:
                return (new DecorString(
                    [art.Twinkle(9, 4, 0xFFFFFFFF), art.Twinkle(5, 13, 0xFFBFD8FF), art.Twinkle(11, 8, 0xFFFFE9A8), art.Twinkle(6, 2, 0xFFFFFFFF), art.Twinkle(7, 16, 0xFFD7C4FF), art.Twinkle(4, 7, 0xFFFFFFFF)],
                    DecorArt.StarSpacing, null, i => Blink(motion, i, 0.15)),
                    art.RingedPlanet(),
                    new DecorFall([art.Bolt(0xFFFF3B3B), art.Bolt(0xFF3BFF6A), art.Bolt(0xFFFF3B3B), art.Starfighter(), art.Bolt(0xFF3BFF6A), art.Bolt(0xFFFF3B3B), art.Bolt(0xFF3BFF6A)], 7, 240, 0, 0));
            default:
                return (Lights(art, Bulbs(bulbs), 0xFF3F6E47, motion), art.Holly(), SnowFall(art));
        }
    }

    /// <summary>
    /// Notcho's snow: drops and shreds of cheese falling as thickly as snow, a little faster (cheese is heavier) and
    /// swaying less, with the odd chip and jalapeño slice among them. Pieces take the pictures in turn, so how often each
    /// shows is how often it's in the list.
    /// </summary>
    static DecorFall CheeseFall(DecorArt art) => new(
        [
            art.CheeseDrop(7), art.CheeseShred(11, 30), art.CheeseDrop(9), art.CheeseShred(14, -45), art.CheeseDrop(6),
            art.Chip(13, 0), art.CheeseDrop(8), art.CheeseShred(10, 70), art.CheeseDrop(10), art.CheeseShred(12, -15),
            art.CheeseDrop(7), art.Jalapeno(), art.CheeseDrop(8), art.CheeseShred(13, 55), art.CheeseDrop(9), art.Chip(11, 40),
        ], 34, 38, 12, 0);

    static DecorFall SnowFall(DecorArt art) => new([art.Snow(4), art.Snow(6), art.Snow(5), art.Snow(8)], 30, 30, 22, 0);

    /// <summary>A string of bulbs in the colours, on a wire, each with its unlit glass under it.</summary>
    static DecorString Lights(DecorArt art, uint[] colours, uint wire, DecorBlinkKind motion)
        => new(colours.Select(art.Bulb).ToList(), DecorArt.BulbSpacing, art.Wire(DecorArt.BulbSpacing, wire), i => Blink(motion, i, 0.2),
            colours.Select(art.UnlitBulb).ToList());

    /// <summary>
    /// How the bead at an index blinks: twinkling on a period and phase of its own (2 to 4 seconds), chasing in threes, or
    /// steady.
    /// </summary>
    public static DecorBlink Blink(DecorBlinkKind motion, int index, double low) => motion switch
    {
        DecorBlinkKind.Twinkle => new DecorBlink(DecorBlinkKind.Twinkle, 2 + 2 * Spread(index, 1), Spread(index, 2), low),
        DecorBlinkKind.Chase => new DecorBlink(DecorBlinkKind.Chase, 1.5, (index % 3) / 3.0, low),
        _ => DecorBlink.Steady
    };

    /// <summary>Ice doesn't chase: it glistens, slowly and only a little, unless held steady.</summary>
    static Func<int, DecorBlink> Shimmer(DecorBlinkKind motion) => i => motion == DecorBlinkKind.Steady
        ? DecorBlink.Steady
        : new DecorBlink(DecorBlinkKind.Twinkle, 4 + 3 * Spread(i, 3), Spread(i, 4), 0.8);

    /// <summary>A number from 0 to 1, always the same for an index and salt, so the same bulb always twinkles the same way.</summary>
    static double Spread(int index, int salt)
    {
        var h = unchecked((uint)(index * 374761393 + salt * 668265263));
        h = unchecked((h ^ (h >> 13)) * 1274126177);
        return (h ^ (h >> 16)) / (double)uint.MaxValue;
    }
}

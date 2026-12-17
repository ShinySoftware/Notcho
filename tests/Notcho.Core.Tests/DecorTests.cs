using Notcho.Decor;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>
/// The screen's decorations: their pictures turned and mirrored, the blink and fall worked out from the clock, the strips
/// laid along the edges, which theme is in season, and every theme painting in both styles without costing much.
/// </summary>
public sealed class DecorTests
{
    static DecorSettings Settings(Action<DecorSettings>? set = null)
    {
        var settings = new DecorSettings();
        settings.Bind(new DrawTests.MemorySettings());
        set?.Invoke(settings);
        return settings;
    }

    static DecorImage Numbered(int width, int height) => new(width, height, Enumerable.Range(0, width * height).Select(i => (uint)i).ToArray());

    [Fact]
    public void FourQuarterTurnsAndTwoFlipsComeBackToThePicture()
    {
        var image = Numbered(3, 2);
        var turned = image.Turned(1).Turned(1).Turned(1).Turned(1);
        Assert.Equal(image.Pixels, turned.Pixels);
        Assert.Equal(image.Pixels, image.Flipped(true, true).Flipped(true, true).Pixels);
        Assert.Equal(image.Pixels, image.Turned(1).Turned(-1).Pixels);
    }

    [Fact]
    public void AQuarterTurnClockwisePutsTheTopRowDownTheRightSide()
    {
        // 0 1 2
        // 3 4 5   turned clockwise:   3 0
        //                             4 1
        //                             5 2
        var turned = Numbered(3, 2).Turned(1);
        Assert.Equal((2, 3), (turned.Width, turned.Height));
        Assert.Equal(new uint[] { 3, 0, 4, 1, 5, 2 }, turned.Pixels);
    }

    [Fact]
    public void ASpriteHangsInFromEachEdge()
    {
        var sprite = new DecorSprite("t", 3, 2, _ => Numbered(3, 2));
        Assert.Equal((3, 2), (sprite.Image(1, DecorEdge.Top).Width, sprite.Image(1, DecorEdge.Top).Height));
        Assert.Equal((2, 3), (sprite.Image(1, DecorEdge.Left).Width, sprite.Image(1, DecorEdge.Left).Height));
        Assert.Equal((2.0, 3.0), sprite.SizeOn(DecorEdge.Right));
        // The top row, along the edge it hangs from: the bottom row on the bottom edge, the left column on the left.
        Assert.Equal(new uint[] { 2, 1, 0 }, sprite.Image(1, DecorEdge.Bottom).Pixels[3..]);
        Assert.Equal(new uint[] { 2, 5 }, sprite.Image(1, DecorEdge.Left).Pixels[..2]);
    }

    [Fact]
    public void ASpriteIsPaintedOnceAScale()
    {
        var painted = 0;
        var sprite = new DecorSprite("t", 3, 2, _ =>
        {
            painted++;
            return Numbered(3, 2);
        });
        sprite.Image(2, DecorEdge.Top);
        sprite.Image(2, DecorEdge.Left);
        sprite.Image(2, DecorEdge.Top);
        sprite.Corner(2, 3);
        Assert.Equal(1, painted);
        sprite.Image(1, DecorEdge.Top);
        Assert.Equal(2, painted);
    }

    [Fact]
    public void ATwinkleStaysBetweenItsLowAndLit()
    {
        var blink = new DecorBlink(DecorBlinkKind.Twinkle, 3, 0.3, 0.2);
        var opacities = Enumerable.Range(0, 300).Select(i => blink.OpacityAt(i * 0.05)).ToList();
        Assert.All(opacities, o => Assert.InRange(o, 0.2 - 1e-9, 1 + 1e-9));
        Assert.True(opacities.Max() > 0.99 && opacities.Min() < 0.21);
        Assert.Equal(blink.OpacityAt(1.234), blink.OpacityAt(1.234 + 3), 9);
    }

    [Fact]
    public void AChaseLightsOneBulbInThreeAtATime()
    {
        var bulbs = Enumerable.Range(0, 6).Select(i => new DecorBlink(DecorBlinkKind.Chase, 1.5, (i % 3) / 3.0, 0.2)).ToList();
        foreach (var t in new[] { 0.1, 0.6, 1.1, 1.6, 7.3 })
            Assert.Equal(2, bulbs.Count(b => b.OpacityAt(t) == 1));
        Assert.Equal(TimeSpan.FromSeconds(0.5), bulbs[0].Interval);
    }

    [Fact]
    public void SteadyIsNeverDrawnAgain()
    {
        Assert.Null(DecorBlink.Steady.Interval);
        var scene = DecorThemes.Scene(DecorTheme.Holiday, Settings(s => s.DecorMotion = DecorBlinkKind.Steady), still: false);
        Assert.Null(scene.StripInterval(40));
        var twinkling = DecorThemes.Scene(DecorTheme.Holiday, Settings(), still: false);
        Assert.Equal(TimeSpan.FromSeconds(1 / DecorBlink.TwinkleFramesPerSecond), twinkling.StripInterval(40));
    }

    [Fact]
    public void HeldStillNothingMovesOrFalls()
    {
        foreach (var theme in Enum.GetValues<DecorTheme>())
        {
            var scene = DecorThemes.Scene(theme, Settings(), still: true);
            Assert.Null(scene.Fall);
            Assert.Null(scene.StripInterval(64));
        }
    }

    [Fact]
    public void FallingPiecesStayAcrossTheDisplayAndComeRound()
    {
        var sprite = new DecorSprite("s", 6, 6, _ => Numbered(6, 6));
        var fall = new DecorFall([sprite], 30, 40, 20, 0);
        var count = fall.CountFor(1512, 982);
        Assert.InRange(count, 1, DecorFall.MaxCount);
        for (var i = 0; i < count; i++)
        {
            foreach (var t in new[] { 0.0, 3.3, 61.0, 999.5 })
            {
                var flake = fall.At(i, t, 1512, 982);
                Assert.InRange(flake.Y, -6 - 1e-9, 982 + 6);
                Assert.InRange(flake.X, -3 - 20 - 1e-9, 1512 + 20);
                Assert.Equal(flake, fall.At(i, t, 1512, 982));
            }
        }
        Assert.Equal(DecorFall.MaxCount, fall.CountFor(7680, 4320));
    }

    // ---------------------------------------------------------------------------------------------
    // Celebrations
    // ---------------------------------------------------------------------------------------------

    static DecorCelebration Celebration(DecorCelebrationKind kind, bool still = false, Action<DecorSettings>? set = null)
        => DecorThemes.Celebration(kind, Settings(set), still);

    [Theory]
    [InlineData(DecorCelebrationKind.Confetti)]
    [InlineData(DecorCelebrationKind.Nachos)]
    [InlineData(DecorCelebrationKind.Fireworks)]
    public void ACelebrationIsOverByItsLengthWithNothingLeft(DecorCelebrationKind kind)
    {
        foreach (var length in Enum.GetValues<DecorCelebrationLength>())
        {
            var celebration = Celebration(kind, set: s => s.DecorCelebrationLength = length);
            var end = celebration.Length.TotalSeconds;
            Assert.Equal(DecorThemes.SecondsOf(length), end);
            var count = celebration.CountFor(1512, 982);
            Assert.All(Enumerable.Range(0, count), i => Assert.Equal(0, celebration.At(i, end, 1512, 982).Opacity));
            // Something is on the screen half way through.
            Assert.Contains(Enumerable.Range(0, count), i => celebration.At(i, end / 2, 1512, 982).Opacity > 0);
            Assert.True(celebration.IsOver(end));
            Assert.False(celebration.IsOver(end - 0.1));
        }
    }

    [Theory]
    [InlineData(DecorCelebrationKind.Confetti)]
    [InlineData(DecorCelebrationKind.Nachos)]
    [InlineData(DecorCelebrationKind.Fireworks)]
    public void NoDisplayGetsMoreThanTheCapHoweverBigOrHowMuch(DecorCelebrationKind kind)
    {
        var lots = Celebration(kind, set: s =>
        {
            s.DecorCelebrationAmount = DecorCelebrationAmount.Lots;
            s.DecorCelebrationLength = DecorCelebrationLength.Long;
        });
        Assert.InRange(lots.CountFor(7680, 4320), 1, DecorCelebration.MaxPieces);
        var few = Celebration(kind, set: s => s.DecorCelebrationAmount = DecorCelebrationAmount.Few);
        Assert.True(few.CountFor(1512, 982) <= Celebration(kind).CountFor(1512, 982));
        Assert.True(Celebration(kind).CountFor(1512, 982) <= lots.CountFor(1512, 982));
        Assert.All(Enumerable.Range(0, lots.CountFor(7680, 4320)), i => Assert.InRange(lots.SpriteOf(i), 0, lots.Sprites.Count - 1));
    }

    [Theory]
    [InlineData(DecorCelebrationKind.Confetti)]
    [InlineData(DecorCelebrationKind.Nachos)]
    public void RainFallsFromAboveTheTopToPastTheBottomOnceEach(DecorCelebrationKind kind)
    {
        var rain = Assert.IsType<DecorRain>(Celebration(kind));
        var (width, height) = (1512.0, 982.0);
        for (var i = 0; i < rain.CountFor(width, height); i++)
        {
            var start = rain.Delay(i);
            var fall = rain.FallSeconds(i);
            Assert.True(start + fall <= rain.Length.TotalSeconds + 1e-9);
            Assert.Equal(0, rain.At(i, start - 0.01, width, height).Opacity);
            Assert.Equal(0, rain.At(i, start + fall + 0.01, width, height).Opacity);
            var steps = Enumerable.Range(0, 21).Select(n => rain.At(i, start + 1e-6 + (fall - 2e-6) * n / 20, width, height)).ToList();
            Assert.All(steps, at => Assert.Equal(1, at.Opacity));
            Assert.True(steps[0].Y < 0, "starts above the top");
            Assert.True(steps[^1].Y > height, "ends past the bottom");
            // Always downwards.
            Assert.All(steps.Zip(steps.Skip(1)), pair => Assert.True(pair.Second.Y >= pair.First.Y));
            Assert.Equal(rain.At(i, start + fall / 2, width, height), rain.At(i, start + fall / 2, width, height));
        }
    }

    [Fact]
    public void NachosQuickenAsTheyFall()
    {
        Assert.Equal(0, DecorRain.Accelerating(0));
        Assert.Equal(1, DecorRain.Accelerating(1), 9);
        var steps = Enumerable.Range(0, 11).Select(n => DecorRain.Accelerating(n / 10.0)).ToList();
        var gaps = steps.Zip(steps.Skip(1), (a, b) => b - a).ToList();
        Assert.All(gaps, gap => Assert.True(gap > 0));
        Assert.True(gaps[^1] > gaps[0] * 3, "quicker at the bottom than the top");
        // Half the chips are chips, as on the website; the rest the fixins.
        var nachos = Celebration(DecorCelebrationKind.Nachos);
        Assert.InRange(nachos.Sprites.Count(s => s.Id.StartsWith("nacho-", StringComparison.Ordinal)) / (double)nachos.Sprites.Count, 0.5, 0.6);
    }

    [Fact]
    public void ARocketClimbsThenBurstsIntoSparksThatFlyOutFallAndFade()
    {
        var fireworks = Assert.IsType<DecorFireworks>(Celebration(DecorCelebrationKind.Fireworks));
        var (width, height) = (1512.0, 982.0);
        var rockets = fireworks.RocketsFor(width, height);
        Assert.Equal(rockets * DecorFireworks.PiecesPerRocket, fireworks.CountFor(width, height));
        for (var rocket = 0; rocket < rockets; rocket++)
        {
            var first = rocket * DecorFireworks.PiecesPerRocket;
            Assert.Equal(0, fireworks.SpriteOf(first));
            var launch = fireworks.Launch(rocket, rockets);
            var climb = DecorFireworks.Climb(rocket);
            var (_, startY, burstX, burstY) = DecorFireworks.Path(rocket, width, height);
            Assert.True(launch + climb + DecorFireworks.LongestSpark <= fireworks.Length.TotalSeconds + 1e-9);

            // Climbing: from below the bottom, up, slower near the top.
            var rising = Enumerable.Range(0, 11).Select(n => fireworks.At(first, launch + climb * n / 10.5, width, height)).ToList();
            Assert.All(rising, at => Assert.Equal(1, at.Opacity));
            Assert.True(rising[0].Y >= height - 1);
            Assert.All(rising.Zip(rising.Skip(1)), pair => Assert.True(pair.Second.Y < pair.First.Y));
            Assert.True(rising[1].Y - rising[0].Y < rising[^1].Y - rising[^2].Y, "slowing as it climbs");
            Assert.InRange(rising[0].Angle, -Math.PI * 0.75, -Math.PI * 0.25);
            // Gone at the burst, where its sparks start.
            Assert.Equal(0, fireworks.At(first, launch + climb + 0.01, width, height).Opacity);
            var reach = DecorFireworks.Reach(rocket, width, height);
            for (var part = 1; part < DecorFireworks.PiecesPerRocket; part++)
            {
                var spark = first + part;
                Assert.InRange(fireworks.SpriteOf(spark), 1, fireworks.Sprites.Count - 1);
                Assert.Equal(0, fireworks.At(spark, launch + climb - 0.01, width, height).Opacity);
                var born = fireworks.At(spark, launch + climb + 0.001, width, height);
                Assert.True(Math.Abs(born.X - burstX) < 3 && Math.Abs(born.Y - burstY) < 3, "starts at the burst");
                var out1 = fireworks.At(spark, launch + climb + 0.6, width, height);
                var distance = Math.Sqrt((out1.X - burstX) * (out1.X - burstX) + (out1.Y - burstY) * (out1.Y - burstY));
                Assert.InRange(distance, reach * 0.3, reach * 1.2);
                Assert.Equal(1, out1.Opacity);
                // Falling by the end, and faded.
                var late = fireworks.At(spark, launch + climb + 1.5, width, height);
                Assert.True(late.Y > fireworks.At(spark, launch + climb + 1.0, width, height).Y - 1e-6 || late.Opacity == 0);
                Assert.True(late.Opacity < 1);
                Assert.Equal(0, fireworks.At(spark, launch + climb + DecorFireworks.LongestSpark, width, height).Opacity);
            }
            // The sparks fly out all round, not one way.
            var angles = Enumerable.Range(1, DecorFireworks.SparksPerRocket).Select(p => fireworks.At(first + p, launch + climb + 0.3, width, height))
                .Select(at => Math.Atan2(at.Y - burstY, at.X - burstX)).ToList();
            Assert.Contains(angles, a => a > 0);
            Assert.Contains(angles, a => a < 0);
            Assert.True(startY > burstY);
        }
    }

    [Theory]
    [InlineData(DecorCelebrationKind.Confetti)]
    [InlineData(DecorCelebrationKind.Nachos)]
    [InlineData(DecorCelebrationKind.Fireworks)]
    public void HeldStillAPieceNeverMovesItOnlyFades(DecorCelebrationKind kind)
    {
        var celebration = Celebration(kind, still: true);
        Assert.True(celebration.Still);
        Assert.Equal(DecorCelebration.StillFrames, celebration.FramesPerSecond);
        var (width, height) = (1512.0, 982.0);
        var seen = 0;
        for (var i = 0; i < celebration.CountFor(width, height); i++)
        {
            var shown = Enumerable.Range(0, 120).Select(n => celebration.At(i, celebration.Length.TotalSeconds * n / 120, width, height)).Where(at => at.Opacity > 0).ToList();
            seen += shown.Count > 0 ? 1 : 0;
            Assert.All(shown, at => Assert.Equal((shown[0].X, shown[0].Y, shown[0].Angle, shown[0].Scale), (at.X, at.Y, at.Angle, at.Scale)));
            Assert.All(shown, at => Assert.InRange(at.Y, -1, height + 1));
        }
        Assert.True(seen > 0);
        Assert.Equal(DecorCelebration.SmoothFrames, Celebration(kind).FramesPerSecond);
    }

    [Fact]
    public void EveryCelebrationPaintsInBothStylesAtEveryScaleQuickly()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        foreach (var kind in Enum.GetValues<DecorCelebrationKind>())
        {
            foreach (var style in Enum.GetValues<DecorStyle>())
            {
                var celebration = Celebration(kind, set: s =>
                {
                    s.DecorStyle = style;
                    s.DecorSize = DecorSize.Large;
                });
                foreach (var scale in new[] { 1.0, 2.0 })
                {
                    foreach (var sprite in celebration.Sprites)
                    {
                        var image = sprite.Image(scale, DecorEdge.Top);
                        Assert.Equal((int)Math.Ceiling(sprite.Width * scale), image.Width);
                        Assert.Contains(image.Pixels, x => x >> 24 > 0);
                    }
                }
            }
        }
        // Painted on the head's thread as one starts: never long enough to be seen as a pause.
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3), $"Took {watch.Elapsed}");
    }

    [Fact]
    public void CelebrationsTurnedOffAndTheirKeysAreKept()
    {
        var settings = Settings();
        Assert.Empty(settings.DecorCelebrationsOff);
        settings.DecorCelebrationsOff = new HashSet<DecorCelebrationKind> { DecorCelebrationKind.Fireworks };
        Assert.Equal([DecorCelebrationKind.Fireworks], settings.DecorCelebrationsOff);
        foreach (var kind in Enum.GetValues<DecorCelebrationKind>())
            Assert.Equal("", settings.KeyFor(kind));
        settings.SetKey(DecorCelebrationKind.Nachos, "F13");
        Assert.Equal("F13", settings.DecorNachosKey);
        Assert.Equal("F13", settings.KeyFor(DecorCelebrationKind.Nachos));
        Assert.Equal("", settings.KeyFor(DecorCelebrationKind.Confetti));
        Assert.Equal(DecorCelebrationKind.Confetti, settings.DecorCelebrateWith);
    }

    [Theory]
    [InlineData(DecorEdges.Top, 1)]
    [InlineData(DecorEdges.Bottom, 1)]
    [InlineData(DecorEdges.TopAndBottom, 2)]
    [InlineData(DecorEdges.AllAround, 4)]
    public void TheStripsRunAlongTheEdgesAskedForAndHoldTheirPieces(DecorEdges edges, int strips)
    {
        var scene = DecorThemes.Scene(DecorTheme.Holiday, Settings(s => s.DecorEdges = edges), still: false);
        var laid = DecorLayout.Strips(scene, 1512, 945);
        Assert.Equal(strips, laid.Count);
        var deep = DecorLayout.Thickness(scene);
        foreach (var strip in laid)
        {
            Assert.Equal(deep, strip.Edge is DecorEdge.Top or DecorEdge.Bottom ? strip.Frame.Height : strip.Frame.Width);
            Assert.NotEmpty(strip.Pieces);
            Assert.All(strip.Pieces, p =>
            {
                Assert.InRange(p.X, -1e-9, strip.Frame.Width - p.Width + 1e-9);
                Assert.InRange(p.Y, -1e-9, strip.Frame.Height - p.Height + 1e-9);
            });
        }
        // The sides run between the top and bottom strips, never under them.
        foreach (var side in laid.Where(s => s.Edge is DecorEdge.Left or DecorEdge.Right))
            Assert.Equal((deep, 945 - deep * 2), (side.Frame.Y, side.Frame.Height));
    }

    [Fact]
    public void CornersGoInTheTopAndBottomStripsMirrored()
    {
        var scene = DecorThemes.Scene(DecorTheme.Spooky, Settings(s => s.DecorEdges = DecorEdges.AllAround), still: false);
        var corners = DecorLayout.Strips(scene, 1512, 945).SelectMany(s => s.Pieces).Where(p => p.Corner >= 0).Select(p => p.Corner).Order().ToList();
        Assert.Equal([0, 1, 2, 3], corners);
    }

    [Fact]
    public void EveryThemePaintsInBothStylesAtEveryScaleQuickly()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        foreach (var theme in Enum.GetValues<DecorTheme>())
        {
            foreach (var style in Enum.GetValues<DecorStyle>())
            {
                var settings = Settings(s =>
                {
                    s.DecorStyle = style;
                    s.DecorEdges = DecorEdges.AllAround;
                    s.DecorSize = DecorSize.Large;
                });
                var scene = DecorThemes.Scene(theme, settings, still: false);
                foreach (var scale in new[] { 1.0, 2.0 })
                {
                    var pieces = DecorLayout.Strips(scene, 1512, 945).SelectMany(s => s.Pieces).ToList();
                    Assert.NotEmpty(pieces);
                    foreach (var piece in pieces)
                    {
                        var image = piece.Image(scale);
                        Assert.Equal((int)Math.Ceiling(piece.Width * scale), image.Width);
                        Assert.Equal((int)Math.Ceiling(piece.Height * scale), image.Height);
                    }
                    // Something can be seen: not every picture is clear.
                    Assert.Contains(pieces, p => p.Image(scale).Pixels.Any(x => x >> 24 > 0));
                    foreach (var flake in scene.Fall?.Flakes ?? [])
                        Assert.Contains(flake.Image(scale, DecorEdge.Top).Pixels, x => x >> 24 > 0);
                }
                // The strips stay strips: never more than a thumb deep, however big.
                Assert.InRange(DecorLayout.Thickness(scene), 10, 90);
            }
        }
        // Painted once when a theme comes up: all seven, both styles, two scales, well under a few seconds.
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"Painting took {watch.Elapsed}");
    }

    [Fact]
    public void EightBitIsBlocksOfOneColour()
    {
        var scene = DecorThemes.Scene(DecorTheme.Holiday, Settings(s => s.DecorStyle = DecorStyle.EightBit), still: false);
        var bulb = scene.String!.Beads[0].Image(2, DecorEdge.Top);
        // At twice the points, a pixel of art (two points) is four pixels across: each row in fours.
        for (var y = 0; y < bulb.Height; y++)
        {
            for (var x = 0; x + 3 < bulb.Width; x += 4)
                Assert.Single(bulb.Pixels.Skip(y * bulb.Width + x).Take(4).Distinct());
        }
    }

    [Theory]
    [InlineData(2026, 12, 15, DecorTheme.Holiday)]
    [InlineData(2026, 12, 31, DecorTheme.NewYear)]
    [InlineData(2027, 1, 1, DecorTheme.NewYear)]
    [InlineData(2027, 1, 2, DecorTheme.Winter)]
    [InlineData(2027, 2, 10, DecorTheme.Hearts)]
    [InlineData(2027, 2, 20, DecorTheme.Winter)]
    [InlineData(2026, 11, 6, DecorTheme.Notcho)]
    [InlineData(2026, 10, 31, DecorTheme.Spooky)]
    [InlineData(2026, 7, 4, null)]
    public void EachThemeHasItsSeason(int year, int month, int day, DecorTheme? expected)
        => Assert.Equal(expected, DecorSeasons.For(new DateTime(year, month, day), new HashSet<DecorTheme>(), null));

    [Fact]
    public void ABirthdayIsAPartyAndALeftOutThemeLetsTheNextHaveTheDay()
    {
        Assert.Equal(DecorTheme.Party, DecorSeasons.For(new DateTime(2026, 12, 15), new HashSet<DecorTheme>(), (12, 15)));
        Assert.Equal(DecorTheme.Winter, DecorSeasons.For(new DateTime(2027, 2, 10), new HashSet<DecorTheme> { DecorTheme.Hearts }, null));
        Assert.Null(DecorSeasons.For(new DateTime(2026, 12, 15), new HashSet<DecorTheme> { DecorTheme.Holiday }, null));
        // Born on the 29th of February: the 28th when there's no 29th.
        Assert.Equal(DecorTheme.Party, DecorSeasons.For(new DateTime(2027, 2, 28), new HashSet<DecorTheme>(), (2, 29)));
    }

    [Fact]
    public void ABirthdayIsReadBackAsWritten()
    {
        Assert.Equal((3, 9), DecorSettings.ReadBirthday(DecorSettings.WriteBirthday(3, 9)));
        Assert.Null(DecorSettings.ReadBirthday(""));
        Assert.Null(DecorSettings.ReadBirthday("13-01"));
        Assert.Null(DecorSettings.ReadBirthday("04-31"));
        Assert.Equal((2, 29), DecorSettings.ReadBirthday("02-29"));
    }

    [Fact]
    public void ThemesLeftOutOfTheYearAreKept()
    {
        var settings = Settings();
        settings.DecorSeasonsOff = new HashSet<DecorTheme> { DecorTheme.Spooky, DecorTheme.Hearts };
        Assert.Equal(new HashSet<DecorTheme> { DecorTheme.Spooky, DecorTheme.Hearts }, settings.DecorSeasonsOff);
    }

    [Fact]
    public void EveryThemeDressesTheNotch()
    {
        foreach (var theme in Enum.GetValues<DecorTheme>())
            Assert.NotNull(NotchDresses.For(theme));
    }

    [Fact]
    public void ThePreviewIsAPngOfTheScreenItsAskedFor()
    {
        var scene = DecorThemes.Scene(DecorTheme.Holiday, Settings(s => s.DecorEdges = DecorEdges.AllAround), still: false);
        var png = DecorPreview.Png(scene, 400);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, png[..4]);
        // Its width and height, big-endian in the header.
        Assert.Equal(400, (png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19]);
        Assert.Equal((int)Math.Ceiling(DecorPreview.ScreenHeight * 400 / DecorPreview.ScreenWidth), (png[20] << 24) | (png[21] << 16) | (png[22] << 8) | png[23]);
        // Asked again for the same look, it's the one already made.
        Assert.Same(png, DecorPreview.Png(scene, 400));
    }

    static readonly DecorDisplay[] Connected = [new("main", "Built-in", true), new("left", "Left", false), new("right", "Right", false)];

    static IReadOnlyList<string> On(IReadOnlyList<string>? picked)
        => DecorScene.Chosen(Connected, picked, d => d.Id, d => d.IsPrimary).Select(d => d.Id).ToList();

    [Fact]
    public void EveryDisplayWhenNoneArePicked() => Assert.Equal(["main", "left", "right"], On(null));

    [Fact]
    public void OnlyThePickedDisplaysThatAreConnected()
        => Assert.Equal(["left", "right"], On(["unplugged", "left", "right"]));

    [Fact]
    public void TheMainDisplayWhenNothingPickedIsConnected()
    {
        Assert.Equal(["main"], On([]));
        Assert.Equal(["main"], On(["unplugged"]));
    }

    [Fact]
    public void TheSceneCarriesThePickedDisplaysAndChangesWithThem()
    {
        var all = DecorThemes.Scene(DecorTheme.Holiday, Settings(s => s.DecorAllDisplays = true), still: false);
        var picked = DecorThemes.Scene(DecorTheme.Holiday, Settings(s => s.DecorDisplays = ["left", "right"]), still: false);
        var other = DecorThemes.Scene(DecorTheme.Holiday, Settings(s => s.DecorDisplays = ["left"]), still: false);
        Assert.Null(all.Displays);
        Assert.Equal(["left", "right"], picked.Displays);
        Assert.NotEqual(picked.Key, other.Key);
        Assert.NotEqual(all.Key, picked.Key);
    }
}

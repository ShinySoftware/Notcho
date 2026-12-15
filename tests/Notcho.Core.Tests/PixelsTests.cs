using System.Reflection;
using Notcho.Pixels;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>Pixel Pals' scenes: their sprites, their characters keeping to their stretches, the clock, and clicks.</summary>
public sealed class PixelsTests
{
    static readonly PixelTheme[] Themes = Enum.GetValues<PixelTheme>();

    [Fact]
    public void EverySpriteIsDrawnInThePalette()
    {
        // Each one is checked as it's made: a row of another length, or a letter with no colour, throws here.
        var sprites = typeof(Sprites).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.FieldType == typeof(Sprite))
            .Select(f => (Sprite)f.GetValue(null)!)
            .ToList();

        Assert.NotEmpty(sprites);
        Assert.All(sprites, s => Assert.True(s.Width > 0 && s.Height > 0));
    }

    [Fact]
    public void ASpriteWithUnevenRowsOrAnUnknownColourIsRefused()
    {
        Assert.Throws<ArgumentException>(() => new Sprite("kk", "k"));
        Assert.Throws<ArgumentException>(() => new Sprite("kZ"));
    }

    [Fact]
    public void RecolouringSwapsOneLetterOnly()
    {
        var sprite = new Sprite("rh", "Br");
        var dressed = sprite.Recolour('r', 'g');

        Assert.Equal('g', dressed[0, 0]);
        Assert.Equal('h', dressed[1, 0]);
        Assert.Equal('B', dressed[0, 1]);
        Assert.Equal('g', dressed[1, 1]);
    }

    [Theory]
    [InlineData(PixelTheme.Room, 144)]
    [InlineData(PixelTheme.Room, 204)]
    [InlineData(PixelTheme.Room, 760)]
    [InlineData(PixelTheme.Town, 144)]
    [InlineData(PixelTheme.Town, 204)]
    [InlineData(PixelTheme.Town, 760)]
    [InlineData(PixelTheme.Camp, 144)]
    [InlineData(PixelTheme.Camp, 204)]
    [InlineData(PixelTheme.Camp, 760)]
    [InlineData(PixelTheme.Notcho, 144)]
    [InlineData(PixelTheme.Notcho, 204)]
    [InlineData(PixelTheme.Notcho, 760)]
    [InlineData(PixelTheme.Christmas, 144)]
    [InlineData(PixelTheme.Christmas, 760)]
    public void ADayRunsWithEveryoneOnTheirStretch(PixelTheme theme, int width)
    {
        var scene = PixelWorlds.Create(theme, 7);
        scene.Resize(width);
        var canvas = new PixelCanvas();
        var start = new DateTime(2026, 12, 15, 0, 0, 0);

        // A day, a frame every two seconds, drawn every so often.
        for (var step = 0; step < 24 * 60 * 30; step++)
        {
            scene.Update(2, start.AddSeconds(step * 2));
            Assert.All(scene.Actors, a => Assert.InRange(a.X, a.MinX, a.MaxX));
            if (step % 600 == 0)
                scene.Render(canvas);
        }

        Assert.Equal(scene.Width, canvas.Width);
        Assert.Equal(PixelScene.Height, canvas.Height);
        Assert.DoesNotContain(Ink.Clear, canvas.Pixels);
    }

    [Theory]
    [InlineData(PixelTheme.Room)]
    [InlineData(PixelTheme.Town)]
    [InlineData(PixelTheme.Camp)]
    [InlineData(PixelTheme.Notcho)]
    [InlineData(PixelTheme.Christmas)]
    public void ANarrowWidthIsLaidOutAtTheLeast(PixelTheme theme)
    {
        var scene = PixelWorlds.Create(theme, 1);
        scene.Resize(10);

        Assert.Equal(PixelScene.MinWidth, scene.Width);
    }

    [Fact]
    public void ThePersonInTheRoomSpendsTheSmallHoursAsleep()
    {
        var scene = PixelWorlds.Create(PixelTheme.Room, 11);
        scene.Resize(204);
        var person = scene.Actors.Single(a => a.Name == "person");
        var start = new DateTime(2026, 12, 15, 1, 0, 0);
        var asleep = 0;
        var steps = 3 * 60 * 10;

        for (var step = 0; step < steps; step++)
        {
            scene.Update(0.1 * 6, start.AddSeconds(step * 0.6));
            if (!person.IsMoving && person.Doing?.Name == "sleep")
                asleep++;
        }

        Assert.True(asleep > steps / 2, $"Asleep {asleep} of {steps}");
    }

    [Fact]
    public void ClickingACharacterMakesItHopWithAHeart()
    {
        var scene = PixelWorlds.Create(PixelTheme.Town, 3);
        scene.Resize(300);
        scene.Update(0.1, new DateTime(2026, 12, 15, 12, 0, 0));
        var actor = scene.Actors.First();
        var (x, y, width, height) = scene.Bounds(actor);

        Assert.True(scene.Poke(x + width / 2d, y + height / 2d));
        Assert.True(actor.Hop > 0);
        Assert.Same(Sprites.Heart, actor.Bubble);
    }

    [Fact]
    public void ClickingTheSceneSendsTheNearestCharacterToLook()
    {
        var scene = PixelWorlds.Create(PixelTheme.Room, 3);
        scene.Resize(300);
        scene.Update(0.1, new DateTime(2026, 12, 15, 12, 0, 0));

        Assert.False(scene.Poke(150, 2));
        Assert.Contains(scene.Actors, a => a.Target == 150);
        Assert.Contains(scene.Visitors, v => v.Kind == "sparkle");
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(3, 0)]
    [InlineData(12, 1)]
    [InlineData(22, 0)]
    public void DaylightFollowsTheClock(double hour, double expected)
        => Assert.Equal(expected, Sky.Daylight(hour), 3);

    [Fact]
    public void DuskIsBetweenDayAndNight()
    {
        var dusk = Sky.Daylight(18.5);

        Assert.InRange(dusk, 0.01, 0.99);
        Assert.True(Sky.Twilight(18.5) > Sky.Twilight(12));
    }

    [Fact]
    public void APlaceIsReadBackAsItWasWritten()
    {
        var written = PixelsSettings.WritePlace(new Point(1200.4, 36));

        Assert.Equal("1200,36", written);
        Assert.Equal(new Point(1200, 36), PixelsSettings.ReadPlace(written));
        Assert.Null(PixelsSettings.ReadPlace(""));
        Assert.Null(PixelsSettings.ReadPlace("here"));
    }

    [Fact]
    public void ChristmasIsOfferedInDecemberOnly()
    {
        Assert.True(PixelsSettings.IsOffered(PixelTheme.Christmas, new DateTime(2026, 12, 1)));
        Assert.False(PixelsSettings.IsOffered(PixelTheme.Christmas, new DateTime(2027, 1, 1)));
        Assert.True(PixelsSettings.IsOffered(PixelTheme.Notcho, new DateTime(2027, 6, 1)));
    }

    [Fact]
    public void ChristmasPickedInDecemberIsNotchosPartyAfterwards()
    {
        Assert.Equal(PixelTheme.Christmas, PixelsSettings.Showing(PixelTheme.Christmas, new DateTime(2026, 12, 31)));
        Assert.Equal(PixelTheme.Notcho, PixelsSettings.Showing(PixelTheme.Christmas, new DateTime(2027, 1, 1)));
        Assert.Equal(PixelTheme.Town, PixelsSettings.Showing(PixelTheme.Town, new DateTime(2027, 1, 1)));
    }

    [Fact]
    public void EveryThemeHasAScene()
        => Assert.All(Themes, t => Assert.Equal(t, PixelWorlds.Create(t, 1).Theme));
}

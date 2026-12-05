using Microsoft.Maui.Graphics;
using Notcho.Services;
using Notcho.Views;

namespace Notcho.Core.Tests;

/// <summary>The plate's geometry: where it goes, what reveals it, the band it keeps clear, and where a widget opens.</summary>
public class PlateLayoutTests
{
    /// <summary>A 1800 × 1169 display with a 25-point menu bar and a 75-point Dock along the bottom.</summary>
    static readonly PlateScreen Mac = new(null, new Rect(0, 0, 1800, 1169), new Rect(0, 25, 1800, 1069), false);

    [Fact]
    public void DockedSitsAGapAboveTheDockCentred()
    {
        var plate = PlateLayout.Docked(Mac, 800, 64);
        Assert.Equal(500, plate.X);
        Assert.Equal(1094 - PlateLayout.Gap - 64, plate.Y);
        Assert.Equal(new Size(800, 64), plate.Size);
    }

    [Fact]
    public void DockedFollowsTheUsableAreaOnASecondDisplay()
    {
        // A display to the right of the main one, with no Dock on it.
        var second = new PlateScreen("x", new Rect(1800, -200, 2560, 1440), new Rect(1800, -175, 2560, 1415), false);
        var plate = PlateLayout.Docked(second, 600, 48);
        Assert.Equal(1800 + (2560 - 600) / 2, plate.X);
        Assert.Equal(1240 - PlateLayout.Gap - 48, plate.Y);
    }

    [Theory]
    [InlineData(50, PlateLayout.MinWidth)]
    [InlineData(900, 900)]
    [InlineData(5000, 1800 - 2 * PlateLayout.SideMargin)]
    public void WidthIsKeptBetweenTheMinimumAndTheDisplay(double wanted, double expected)
        => Assert.Equal(expected, PlateLayout.Width(Mac, wanted));

    [Theory]
    [InlineData(PlateSize.Small, 48)]
    [InlineData(PlateSize.Medium, 64)]
    [InlineData(PlateSize.Large, 80)]
    public void Heights(PlateSize size, double height) => Assert.Equal(height, PlateLayout.Height(size));

    [Fact]
    public void FloatingGoesWhereItWasLeft()
    {
        var plate = PlateLayout.Floating(Mac, 400, 64, new Point(100, 200));
        Assert.Equal(new Point(100, 200), plate.Location);
    }

    [Fact]
    public void FloatingWithNothingSavedStartsAboveTheDock()
        => Assert.Equal(PlateLayout.Docked(Mac, 400, 64), PlateLayout.Floating(Mac, 400, 64, null));

    [Fact]
    public void FloatingOffTheDisplayComesBackOntoIt()
    {
        var plate = PlateLayout.Floating(Mac, 400, 64, new Point(3000, -500));
        Assert.Equal(1800 - 400, plate.X);
        Assert.Equal(0, plate.Y);
    }

    [Fact]
    public void RevealBandRunsAlongTheBottomEdgeUnderThePlate()
    {
        var plate = PlateLayout.Docked(Mac, 800, 64);
        var band = PlateLayout.RevealBand(Mac, plate);
        Assert.Equal(plate.X, band.X);
        Assert.Equal(plate.Width, band.Width);
        Assert.Equal(1169, band.Bottom);
        Assert.True(PlateLayout.Reveals(Mac, plate, new Point(900, 1168)));
        Assert.False(PlateLayout.Reveals(Mac, plate, new Point(100, 1168)));
        Assert.False(PlateLayout.Reveals(Mac, plate, new Point(900, 1000)));
    }

    [Fact]
    public void RevealBandIsLiftedAboveAHidingDocksTrigger()
    {
        var hiding = Mac with { Usable = new Rect(0, 25, 1800, 1140), DockHidesAtBottom = true };
        var plate = PlateLayout.Docked(hiding, 800, 64);
        var band = PlateLayout.RevealBand(hiding, plate);
        Assert.Equal(1169 - PlateLayout.TriggerLift, band.Bottom);
        Assert.False(PlateLayout.Reveals(hiding, plate, new Point(900, 1168)));
    }

    [Fact]
    public void ARevealedPlateStaysWhileThePointerIsOnOrNearIt()
    {
        var plate = PlateLayout.Docked(Mac, 800, 64);
        Assert.True(PlateLayout.KeepsRevealed(Mac, plate, new Point(plate.Center.X, plate.Center.Y)));
        Assert.True(PlateLayout.KeepsRevealed(Mac, plate, new Point(plate.Right + 5, plate.Y)));
        Assert.True(PlateLayout.KeepsRevealed(Mac, plate, new Point(plate.Center.X, 1168)));
        Assert.False(PlateLayout.KeepsRevealed(Mac, plate, new Point(plate.Center.X, plate.Y - 100)));
    }

    [Fact]
    public void ReservedBandRunsFromAGapAboveThePlateToTheDock()
    {
        var plate = PlateLayout.Docked(Mac, 800, 64);
        var band = PlateLayout.ReservedBand(Mac, plate);
        Assert.Equal(0, band.X);
        Assert.Equal(1800, band.Width);
        Assert.Equal(plate.Y - PlateLayout.Gap, band.Y);
        Assert.Equal(1094, band.Bottom);
        Assert.Equal(64 + 2 * PlateLayout.Gap, band.Height);
    }

    [Theory]
    [InlineData(PlateWindowMode.KeepClear, PlatePosition.AboveDock, true, PlateWindowMode.KeepClear)]
    [InlineData(PlateWindowMode.KeepClear, PlatePosition.AboveDock, false, PlateWindowMode.OnTop)]
    [InlineData(PlateWindowMode.KeepClear, PlatePosition.Reveal, true, PlateWindowMode.OnTop)]
    [InlineData(PlateWindowMode.KeepClear, PlatePosition.Floating, true, PlateWindowMode.OnTop)]
    [InlineData(PlateWindowMode.Behind, PlatePosition.Floating, false, PlateWindowMode.Behind)]
    [InlineData(PlateWindowMode.OnTop, PlatePosition.AboveDock, true, PlateWindowMode.OnTop)]
    public void ModeInEffect(PlateWindowMode asked, PlatePosition position, bool canReserve, PlateWindowMode expected)
        => Assert.Equal(expected, PlateLayout.Effective(asked, position, canReserve));

    [Fact]
    public void AWidgetOpensCentredOverItsTileAboveThePlate()
    {
        var plate = PlateLayout.Docked(Mac, 800, 64);
        var at = PlateLayout.WidgetTopLeft(Mac, 700, plate, new Size(400, 300));
        Assert.Equal(500, at.X);
        Assert.Equal(plate.Y - PlateLayout.Gap - 300, at.Y);
    }

    [Fact]
    public void AWidgetNearTheEdgeIsKeptOnScreen()
    {
        var plate = PlateLayout.Docked(Mac, 1700, 64);
        Assert.Equal(PlateLayout.ScreenMargin, PlateLayout.WidgetTopLeft(Mac, 60, plate, new Size(400, 300)).X);
        Assert.Equal(1800 - PlateLayout.ScreenMargin - 400, PlateLayout.WidgetTopLeft(Mac, 1780, plate, new Size(400, 300)).X);
    }

    [Fact]
    public void AWidgetGoesBelowAPlateWithNoRoomAbove()
    {
        var plate = new Rect(500, 40, 800, 64);
        var at = PlateLayout.WidgetTopLeft(Mac, 900, plate, new Size(400, 300));
        Assert.Equal(plate.Bottom + PlateLayout.Gap, at.Y);
    }

    [Fact]
    public void AWindowClearOfTheBandIsLeftAlone()
    {
        var band = PlateLayout.ReservedBand(Mac, PlateLayout.Docked(Mac, 800, 64));
        Assert.Null(PlateLayout.KeepClear(new Rect(100, 100, 600, 400), Mac, band));
    }

    [Fact]
    public void AWindowReachingIntoTheBandIsMovedUp()
    {
        var band = PlateLayout.ReservedBand(Mac, PlateLayout.Docked(Mac, 800, 64));
        var clear = PlateLayout.KeepClear(new Rect(100, 700, 600, 380), Mac, band);
        Assert.Equal(new Rect(100, band.Y - 380, 600, 380), clear);
    }

    [Fact]
    public void AWindowTallerThanTheRoomAboveIsMadeShorter()
    {
        // Zoomed to the usable area: it ends at the top of the band.
        var band = PlateLayout.ReservedBand(Mac, PlateLayout.Docked(Mac, 800, 64));
        var clear = PlateLayout.KeepClear(new Rect(0, 25, 1800, 1069), Mac, band);
        Assert.Equal(new Rect(0, 25, 1800, band.Y - 25), clear);
    }

    /// <summary>A tile with the orders the real one has.</summary>
    sealed class Tile(string id, int? peek, int plate, bool onByDefault = false) : Notcho.Chips.NotchItem
    {
        public override string Id => id;
        public override string Name => id;
        public override string Symbol => "circle";
        public override Color Color => Colors.White;
        public override int? PeekSettingsOrder => peek;
        public override int? PlateSettingsOrder => plate;
        public override bool PlateOnByDefault => onByDefault;
    }

    static readonly Notcho.Chips.NotchItem[] Tiles =
    [
        new Tile("Clock", null, 23, onByDefault: true), new Tile("Weather", 1, 1), new Tile("Timer", null, 22, onByDefault: true),
        new Tile("Music", 0, 0), new Tile("Cpu", 3, 3), new Tile("KeepAwake", null, 21, onByDefault: true), new Tile("Tasks", 15, 15)
    ];

    [Fact]
    public void PlateDefaultsStartFromTheNotchsItems()
        => Assert.Equal(["Music", "Weather", "Cpu", "KeepAwake", "Timer", "Clock"], Notches.PlateDefaults(Tiles, ["Weather", "Music", "Cpu"]));

    [Fact]
    public void UnknownTileNamesAreSkipped()
        => Assert.Equal(["Clock", "Weather"], NotchoPlate.Shown(Tiles, ["Clock", "Nope", "Weather", "Clock"]).Select(t => t.Id));
}

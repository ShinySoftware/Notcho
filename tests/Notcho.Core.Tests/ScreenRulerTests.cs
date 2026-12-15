using System.Globalization;
using Notcho.Platform;

namespace Notcho.Core.Tests;

/// <summary>
/// The ruler's arithmetic, which both heads draw with: what a drag measures in pixels and points, Shift keeping it level or
/// upright, the ticks along it, and where and how its readout is written.
/// </summary>
public sealed class ScreenRulerTests
{
    static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");

    [Fact]
    public void ADrag_MeasuresInTheDisplaysPixels_AndInPoints()
    {
        var reading = ScreenRuler.Measure(new DrawPoint(10, 20), new DrawPoint(40, 60), 2);

        Assert.Equal(50, reading.Points, 6);
        Assert.Equal(100, reading.Pixels, 6);
        Assert.Equal(60, reading.Width, 6);
        Assert.Equal(80, reading.Height, 6);
        Assert.True(reading.IsScaled);
        Assert.False(ScreenRuler.Measure(new DrawPoint(0, 0), new DrawPoint(5, 0), 1).IsScaled);
    }

    [Fact]
    public void AScaleThatIsNothing_CountsAsOnePixelToThePoint()
        => Assert.Equal(30, ScreenRuler.Measure(new DrawPoint(0, 0), new DrawPoint(30, 0), Double.NaN).Pixels, 6);

    [Theory]
    [InlineData(100, 0, 0)]
    [InlineData(100, -100, 45)]
    [InlineData(0, -100, 90)]
    [InlineData(-100, 0, 180)]
    [InlineData(0, 100, 270)]
    [InlineData(100, 100, 315)]
    public void TheAngle_IsAProtractors_AnticlockwiseFromTheRight_WithTheScreensYDown(double x, double y, double expected)
        => Assert.Equal(expected, ScreenRuler.Angle(new DrawPoint(0, 0), new DrawPoint(x, y)), 6);

    [Fact]
    public void Shift_KeepsTheRulerLevelOrUpright_WhicheverItsNearer()
    {
        var from = new DrawPoint(100, 100);
        Assert.Equal(new DrawPoint(250, 100), DrawGeometry.End(DrawTool.Ruler, from, new DrawPoint(250, 140), shift: true));
        Assert.Equal(new DrawPoint(100, 20), DrawGeometry.End(DrawTool.Ruler, from, new DrawPoint(130, 20), shift: true));
        Assert.Equal(new DrawPoint(130, 20), DrawGeometry.End(DrawTool.Ruler, from, new DrawPoint(130, 20), shift: false));
    }

    [Theory]
    [InlineData(1, 10, 5)]
    [InlineData(1.25, 10, 5)]
    [InlineData(1.5, 10, 5)]
    [InlineData(2, 20, 5)]
    [InlineData(3, 20, 5)]
    [InlineData(0.5, 5, 2)]
    public void Ticks_AreARoundNumberOfPixelsApart_NeverTooCloseToTell(double scale, double step, int majorEvery)
    {
        Assert.Equal((step, majorEvery), ScreenRuler.TickStep(scale));
        Assert.True(step / scale >= ScreenRuler.MinTickGap);
    }

    [Fact]
    public void Ticks_RunAlongTheLine_InPoints_WithAMajorOneOnEveryRoundNumber_AndNoneAtTheEnds()
    {
        // 100 points on a Retina display: 200 pixels, a tick every 20 and a major one every 100.
        var ticks = ScreenRuler.Ticks(100, 2);

        Assert.Equal(9, ticks.Count);
        Assert.Equal(10, ticks[0].At, 6);
        Assert.Equal(90, ticks[^1].At, 6);
        Assert.Equal([50.0], ticks.Where(t => t.Major).Select(t => t.At));
        Assert.Empty(ScreenRuler.Ticks(3, 1));
        Assert.Empty(ScreenRuler.Ticks(Double.PositiveInfinity, 1));
    }

    [Fact]
    public void Along_IsAPointOnTheLine_MovedOffItToItsRight()
    {
        Assert.Equal(new DrawPoint(30, 5), ScreenRuler.Along(new DrawPoint(0, 0), new DrawPoint(100, 0), 30, 5));
        var down = ScreenRuler.Along(new DrawPoint(0, 0), new DrawPoint(0, 100), 30, 5);
        Assert.Equal(-5, down.X, 6);
        Assert.Equal(30, down.Y, 6);
        // No length yet: it runs to the right.
        Assert.Equal(new DrawPoint(12, 2), ScreenRuler.Along(new DrawPoint(10, 2), new DrawPoint(10, 2), 2, 0));
    }

    [Fact]
    public void TheReadout_SitsPastTheLinesEnd_InsideTheDisplay()
    {
        // Dragged to the right: its left edge the gap past the end, centred on the line.
        Assert.Equal(new DrawPoint(200 + ScreenRuler.LabelGap, 100 - 20), ScreenRuler.LabelAt(new DrawPoint(100, 100), new DrawPoint(200, 100), 120, 40, 1000, 800));
        // Dragged up: its bottom edge the gap above the end.
        Assert.Equal(new DrawPoint(300 - 60, 200 - ScreenRuler.LabelGap - 40), ScreenRuler.LabelAt(new DrawPoint(300, 400), new DrawPoint(300, 200), 120, 40, 1000, 800));
        // Dragged to the display's right edge: kept inside it.
        var kept = ScreenRuler.LabelAt(new DrawPoint(800, 100), new DrawPoint(995, 100), 120, 40, 1000, 800);
        Assert.Equal(1000 - 120 - ScreenRuler.LabelMargin, kept.X, 6);
    }

    [Fact]
    public void TheReadout_SaysPixels_PointsWhereScaled_TheBoxAndTheAngle()
    {
        var retina = ScreenRuler.Label(ScreenRuler.Measure(new DrawPoint(0, 0), new DrawPoint(300, -400), 2), "pt", English);
        Assert.Equal("1,000 px  ·  500 pt", retina.Distance);
        Assert.Equal("600 × 800 px  ·  53.1°", retina.Detail);

        var level = ScreenRuler.Label(ScreenRuler.Measure(new DrawPoint(0, 0), new DrawPoint(141.42, 0), 1), "pt", English);
        Assert.Equal("141.4 px", level.Distance);
        Assert.Equal("0°", level.Detail);
    }

    [Fact]
    public void TheReadout_WritesNumbersInThePersonsOwnWay()
    {
        var reading = ScreenRuler.Measure(new DrawPoint(0, 0), new DrawPoint(1500.5, 0), 1);
        Assert.Equal("1 500,5 px", ScreenRuler.Label(reading, "pt", CultureInfo.GetCultureInfo("fr-FR")).Distance.Replace(' ', ' ').Replace(' ', ' '));
    }

    [Fact]
    public void AnAngleRoundedUpTo360_IsWrittenAs0()
    {
        var reading = new RulerReading(10, 10, 10, 0, 359.97, 1);
        Assert.Equal("0°", ScreenRuler.Label(reading, "pt", English).Detail);
    }

    [Fact]
    public void TheRuler_LeavesNothing_ButTakesDrags_AndHasAColourAndAThinLine()
    {
        Assert.True(DrawTool.Ruler.LeavesNothing());
        Assert.False(DrawTool.Ruler.FollowsPointer());
        Assert.True(DrawTool.Ruler.HasColour());
        Assert.False(DrawTool.Ruler.Pins());
        Assert.All([DrawTool.Spotlight, DrawTool.Magnifier, DrawTool.Laser], t => Assert.True(t.LeavesNothing()));
        Assert.All([DrawTool.Pen, DrawTool.Circle, DrawTool.Arrow, DrawTool.Rectangle], t => Assert.False(t.LeavesNothing()));
        Assert.Equal(4, new DrawStyle(Colors.Red, 10).Clamped(DrawTool.Ruler).Width);
    }
}

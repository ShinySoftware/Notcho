using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Core.Tests;

public class CaptureGeometryTests
{
    [Theory]
    [InlineData(10, 20, 110, 70)]
    [InlineData(110, 70, 10, 20)]
    [InlineData(110, 20, 10, 70)]
    [InlineData(10, 70, 110, 20)]
    public void FromDrag_IsTheSameRectangleWhicheverWayItWent(double x1, double y1, double x2, double y2)
        => Assert.Equal(new CaptureRect(10, 20, 100, 50), CaptureGeometry.FromDrag(x1, y1, x2, y2));

    [Fact]
    public void Clamp_KeepsTheAreaOnItsDisplay()
    {
        var display = new CaptureRect(0, 0, 1512, 982);

        Assert.Equal(new CaptureRect(1400, 900, 112, 82), CaptureGeometry.Clamp(new CaptureRect(1400, 900, 300, 300), display));
        Assert.Equal(new CaptureRect(0, 0, 50, 40), CaptureGeometry.Clamp(new CaptureRect(-20, -10, 70, 50), display));
        Assert.Equal(new CaptureRect(100, 100, 20, 20), CaptureGeometry.Clamp(new CaptureRect(100, 100, 20, 20), display));
    }

    [Fact]
    public void Clamp_OffTheDisplay_IsEmpty()
    {
        var clamped = CaptureGeometry.Clamp(new CaptureRect(2000, 0, 50, 50), new CaptureRect(0, 0, 1512, 982));

        Assert.False(CaptureGeometry.IsArea(clamped));
    }

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(3, 200, false)]
    [InlineData(200, 3.9, false)]
    [InlineData(4, 4, true)]
    [InlineData(640, 400, true)]
    public void IsArea_AClickIsNotAnArea(double width, double height, bool area)
        => Assert.Equal(area, CaptureGeometry.IsArea(new CaptureRect(10, 10, width, height)));

    [Fact]
    public void FlipVertically_TurnsAppKitsBottomLeftIntoTopLeft()
    {
        // A 100 point high rectangle 50 points up from the bottom of a 982 point high display.
        var flipped = CaptureGeometry.FlipVertically(new CaptureRect(10, 50, 200, 100), 982);

        Assert.Equal(new CaptureRect(10, 832, 200, 100), flipped);
    }

    [Fact]
    public void ToDisplay_MeasuresFromTheDisplaysCorner()
    {
        // A second display to the right of a 1512 point wide primary, its top 200 points lower.
        var local = CaptureGeometry.ToDisplay(new CaptureRect(1600, 300, 100, 80), new CaptureRect(1512, 200, 1920, 1080));

        Assert.Equal(new CaptureRect(88, 100, 100, 80), local);
    }

    [Fact]
    public void Snap_PutsTheEdgesOnThePixelGrid_RoundingOutwards()
    {
        var snapped = CaptureGeometry.Snap(new CaptureRect(10.3, 20.6, 100.1, 50.2), 2);

        Assert.Equal(new CaptureRect(10, 20.5, 100.5, 50.5), snapped);
    }

    [Fact]
    public void Pixels_AtTheDisplaysScale()
        => Assert.Equal((1281, 801), CaptureGeometry.Pixels(new CaptureRect(0, 0, 640.5, 400.5), 2));

    [Fact]
    public void Pixels_ForAMovie_AreEven()
    {
        Assert.Equal((1280, 800), CaptureGeometry.Pixels(new CaptureRect(0, 0, 640.5, 400.5), 2, even: true));
        Assert.Equal((2, 2), CaptureGeometry.Pixels(new CaptureRect(0, 0, 0.5, 0.5), 1, even: true));
    }

    [Fact]
    public void SizeLabel_InPoints()
        => Assert.Equal("641 × 400", CaptureGeometry.SizeLabel(new CaptureRect(5, 5, 640.6, 399.6)));
}

using Notcho.Platform;

namespace Notcho.Core.Tests;

public class FrozenScreenGeometryTests
{
    [Fact]
    public void Crop_OnARetinaDisplay_IsTwiceThePoints()
        => Assert.Equal(new PixelRect(200, 100, 640, 400), FrozenScreenGeometry.Crop(new CaptureRect(100, 50, 320, 200), 1512, 982, 3024, 1964));

    [Fact]
    public void Crop_OnAPlainDisplay_IsThePoints()
        => Assert.Equal(new PixelRect(100, 50, 320, 200), FrozenScreenGeometry.Crop(new CaptureRect(100, 50, 320, 200), 1920, 1080, 1920, 1080));

    [Fact]
    public void Crop_TwoDisplaysAtTheirOwnScales_EachCutAtItsOwnPixels()
    {
        // The same area in points on a Retina laptop and a plain monitor beside it: each picture is read at its own scale.
        var area = new CaptureRect(10, 20, 30, 40);

        Assert.Equal(new PixelRect(20, 40, 60, 80), FrozenScreenGeometry.Crop(area, 1512, 982, 3024, 1964));
        Assert.Equal(new PixelRect(10, 20, 30, 40), FrozenScreenGeometry.Crop(area, 2560, 1440, 2560, 1440));
    }

    [Fact]
    public void Crop_AtAFractionalScale_SnapsOutwardsOntoThePixelGrid()
    {
        // A Windows monitor at 150%: 2560 pixels are 1706.67 points, and 10.5 points from the left is pixel 15.75.
        var crop = FrozenScreenGeometry.Crop(new CaptureRect(10.5, 10.5, 100, 100), 2560 / 1.5, 1440 / 1.5, 2560, 1440);

        Assert.Equal(new PixelRect(15, 15, 151, 151), crop);
    }

    [Fact]
    public void Crop_ExactlyOnPixels_TakesNoPixelMore()
        => Assert.Equal(new PixelRect(201, 201, 200, 100), FrozenScreenGeometry.Crop(new CaptureRect(100.5, 100.5, 100, 50), 1512, 982, 3024, 1964));

    [Fact]
    public void Crop_OverTheEdge_IsKeptOnThePicture()
    {
        Assert.Equal(new PixelRect(2800, 1800, 224, 164), FrozenScreenGeometry.Crop(new CaptureRect(1400, 900, 300, 300), 1512, 982, 3024, 1964));
        Assert.Equal(new PixelRect(0, 0, 100, 80), FrozenScreenGeometry.Crop(new CaptureRect(-20, -10, 70, 50), 1512, 982, 3024, 1964));
    }

    [Fact]
    public void Crop_OffThePicture_IsEmpty()
        => Assert.True(FrozenScreenGeometry.Crop(new CaptureRect(2000, 0, 50, 50), 1512, 982, 3024, 1964).IsEmpty);

    [Fact]
    public void Crop_ReadsTheScaleOffThePicture_WhateverSizeItCameBackAt()
        // A picture taken at half the display's pixels still lands on the same part of it.
        => Assert.Equal(new PixelRect(50, 25, 160, 100), FrozenScreenGeometry.Crop(new CaptureRect(100, 50, 320, 200), 1512, 982, 756, 491));

    [Theory]
    [InlineData(3024, 1512, 2)]
    [InlineData(1920, 1920, 1)]
    [InlineData(0, 1512, 1)]
    [InlineData(3024, 0, 1)]
    public void Scale_IsPixelsOverPoints(int pixels, double points, double expected)
        => Assert.Equal(expected, FrozenScreenGeometry.Scale(pixels, points));

    [Theory]
    [InlineData(CaptureScope.Area, CaptureMode.Screenshot, 0, true)]
    [InlineData(CaptureScope.Area, CaptureMode.Text, 0, true)]
    [InlineData(CaptureScope.Area, CaptureMode.Record, 0, false)]
    [InlineData(CaptureScope.Area, CaptureMode.Screenshot, 3, false)]
    [InlineData(CaptureScope.Window, CaptureMode.Screenshot, 0, false)]
    [InlineData(CaptureScope.Screen, CaptureMode.Screenshot, 0, false)]
    public void Freezes_OnlyAnAreaTakenAtOnce_NeverARecording(CaptureScope scope, CaptureMode mode, int delay, bool expected)
        => Assert.Equal(expected, FrozenScreenGeometry.Freezes(scope, mode, delay));
}

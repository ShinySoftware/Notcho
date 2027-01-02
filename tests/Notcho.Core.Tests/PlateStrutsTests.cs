using Notcho.Services;

namespace Notcho.Core.Tests;

public sealed class PlateStrutsTests
{
    // Two displays side by side, the left one taller: 1920×1200 and 1920×1080 at the top.
    static readonly Rect Desktop = new(0, 0, 3840, 1200);

    [Fact]
    public void ABandAlongTheBottomKeepsItsStretchOfTheBottomClear()
    {
        var struts = PlateStruts.For(Desktop, new Rect(0, 1120, 1920, 80), PlateEdge.Bottom, 1);
        Assert.Equal([0, 0, 0, 80, 0, 0, 0, 0, 0, 0, 0, 1919], struts);
    }

    [Fact]
    public void PixelsAreTheXServersAtItsScale()
    {
        var struts = PlateStruts.For(new Rect(0, 0, 1920, 1080), new Rect(1840, 0, 80, 1080), PlateEdge.Right, 2);
        Assert.Equal(160, struts[1]);
        Assert.Equal(0, struts[6]);
        Assert.Equal(2159, struts[7]);
    }

    [Fact]
    public void ABandWhereDisplaysMeetReservesNothing()
    {
        // The left display's right edge runs into the right display: a strut there would reach across it.
        var struts = PlateStruts.For(Desktop, new Rect(1840, 0, 80, 1200), PlateEdge.Right, 1);
        Assert.All(struts, s => Assert.Equal(0, s));
        // The shorter display's bottom isn't the desktop's either.
        Assert.All(PlateStruts.For(Desktop, new Rect(1920, 1000, 1920, 80), PlateEdge.Bottom, 1), s => Assert.Equal(0, s));
    }

    [Fact]
    public void LeftAndTopAreMeasuredFromTheDesktopsOwnEdges()
    {
        var desktop = new Rect(-1920, 0, 3840, 1080);
        var left = PlateStruts.For(desktop, new Rect(-1920, 100, 60, 800), PlateEdge.Left, 1);
        Assert.Equal([60, 0, 0, 0, 100, 899, 0, 0, 0, 0, 0, 0], left);
        var top = PlateStruts.For(desktop, new Rect(0, 0, 1920, 40), PlateEdge.Top, 1);
        Assert.Equal(40, top[2]);
        Assert.Equal(1920, top[8]);
        Assert.Equal(3839, top[9]);
    }
}

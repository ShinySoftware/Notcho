using Notcho.Platform;

namespace Notcho.Core.Tests;

public sealed class KvmLayoutTests
{
    // A laptop's display, and a taller one to its right whose top is above the laptop's.
    static readonly Rect Laptop = new(0, 0, 1512, 982);
    static readonly Rect Monitor = new(1512, -300, 1920, 1080);
    static readonly KvmScreens Home = new([Laptop, Monitor]);

    // A PC at 150%: 2560 by 1440 pixels, about 1707 by 960 points.
    static readonly KvmScreens Pc = new([new Rect(0, 0, 2560, 1440)], 1.5);

    [Fact]
    public void AnOuterEdgePushedOutIsFound()
    {
        Assert.Equal(KvmEdge.Right, KvmLayout.PushedEdge(Home.Displays, new Point(3431, 200), 5, 0));
        Assert.Equal(KvmEdge.Left, KvmLayout.PushedEdge(Home.Displays, new Point(0, 500), -3, 0));
        Assert.Equal(KvmEdge.Bottom, KvmLayout.PushedEdge(Home.Displays, new Point(700, 981), 0, 2));
    }

    [Fact]
    public void AnEdgeWithADisplayBeyondItIsNotOne()
    {
        // The laptop's right edge has the monitor past it.
        Assert.Null(KvmLayout.PushedEdge(Home.Displays, new Point(1511, 500), 4, 0));
    }

    [Fact]
    public void TheLaptopsTopIsOuterThoughTheMonitorIsHigher()
        => Assert.Equal(KvmEdge.Top, KvmLayout.PushedEdge(Home.Displays, new Point(600, 0), 0, -4));

    [Fact]
    public void MovingAlongAnEdgeOrInItsCornerDoesNotPush()
    {
        Assert.Null(KvmLayout.PushedEdge(Home.Displays, new Point(3431, 200), 0, 5));
        Assert.Null(KvmLayout.PushedEdge(Home.Displays, new Point(3431, -297), 5, 0));
        Assert.Null(KvmLayout.PushedEdge(Home.Displays, new Point(3000, 200), 5, 0));
    }

    [Fact]
    public void AComputerOnTheRightIsEnteredOnItsLeftEdgeAtTheSamePlace()
    {
        var place = new KvmPlacement("pc", KvmEdge.Right, 0);
        // Home's bounds start at y -300 (the monitor); the PC's top lines up with it.
        var crossing = KvmLayout.Cross(Home, [(place, Pc)], KvmEdge.Right, new Point(3431, -300 + 480));
        Assert.NotNull(crossing);
        Assert.Equal("pc", crossing.ComputerId);
        Assert.Equal(KvmEdge.Left, crossing.EntryEdge);
        Assert.Equal(0, crossing.Entry.X);
        // 480 points down is 720 of the PC's pixels.
        Assert.Equal(720, crossing.Entry.Y, 3);
    }

    [Fact]
    public void AStretchOfTheEdgeWithNothingBesideItDoesNotCross()
    {
        // The PC is put 800 points down: its top is at home's -300 + 800.
        var place = new KvmPlacement("pc", KvmEdge.Right, 800);
        Assert.Null(KvmLayout.Cross(Home, [(place, Pc)], KvmEdge.Right, new Point(3431, 100)));
        Assert.NotNull(KvmLayout.Cross(Home, [(place, Pc)], KvmEdge.Right, new Point(3431, 600)));
        // Nothing on the left.
        Assert.Null(KvmLayout.Cross(Home, [(place, Pc)], KvmEdge.Left, new Point(0, 600)));
    }

    [Fact]
    public void ComingBackLandsWhereItLeft()
    {
        var place = new KvmPlacement("pc", KvmEdge.Right, 0);
        var at = new Point(3431, 400);
        var crossing = KvmLayout.Cross(Home, [(place, Pc)], KvmEdge.Right, at)!;

        var back = KvmLayout.Back(Home, place, Pc, crossing.Entry.Y);
        Assert.Equal(3431, back.X);
        Assert.Equal(400, back.Y, 3);
    }

    [Fact]
    public void ComingBackPastTheEndOfHomesEdgeLandsOnTheNearestDisplay()
    {
        // The PC is taller than the monitor is long down there: leaving near its bottom lands at the monitor's bottom.
        var place = new KvmPlacement("pc", KvmEdge.Right, 600);
        var back = KvmLayout.Back(Home, place, Pc, 1400);
        Assert.Equal(3431, back.X);
        Assert.Equal(779, back.Y);
    }

    [Fact]
    public void AComputerAboveIsEnteredOnItsBottomEdge()
    {
        var place = new KvmPlacement("mac", KvmEdge.Top, 100);
        var other = new KvmScreens([new Rect(0, 0, 1000, 600)]);
        var crossing = KvmLayout.Cross(Home, [(place, other)], KvmEdge.Top, new Point(400, 0));
        Assert.NotNull(crossing);
        Assert.Equal(KvmEdge.Bottom, crossing.EntryEdge);
        Assert.Equal(new Point(300, 599), crossing.Entry);
    }

    [Fact]
    public void APlacingMirrorsForTheOtherSide()
    {
        var mirror = new KvmPlacement("pc", KvmEdge.Right, 120).Mirror("mac");
        Assert.Equal(new KvmPlacement("mac", KvmEdge.Left, -120), mirror);
    }

    [Fact]
    public void APointOffEveryDisplayIsBroughtToTheNearest()
    {
        Assert.Equal(new Point(1511, 981), KvmLayout.Nearest(Home.Displays, new Point(1600, 1000)));
        Assert.Equal(new Point(50, 50), KvmLayout.Nearest(Home.Displays, new Point(50, 50)));
    }
}

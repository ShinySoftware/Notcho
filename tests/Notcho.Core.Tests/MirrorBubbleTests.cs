using Notcho.Services;

namespace Notcho.Core.Tests;

public class MirrorBubbleTests
{
    [Fact]
    public void APlace_IsWrittenAndReadBack_InAnyLanguage()
    {
        var at = new Point(1234.5, -80);
        Assert.Equal("1234.5,-80", MirrorSettings.WritePoint(at));
        Assert.Equal(at, MirrorSettings.ReadPoint(MirrorSettings.WritePoint(at)));
        Assert.Null(MirrorSettings.ReadPoint(""));
        Assert.Null(MirrorSettings.ReadPoint("12"));
        Assert.Null(MirrorSettings.ReadPoint("a,b"));
    }

    [Fact]
    public void AKeptPlace_IsUsedOnlyWhileTheBubbleWouldStillBeMostlyOnTheDisplay()
    {
        var area = new Rect(0, 25, 1440, 850);
        var size = new Size(210, 238);
        Assert.True(MirrorSettings.Fits(new Point(1200, 600), size, area));
        // Left on a display to the right that's since been unplugged.
        Assert.False(MirrorSettings.Fits(new Point(1800, 600), size, area));
    }

    [Fact]
    public void AnUnknownSize_IsTheMediumOne()
    {
        Assert.Equal(MirrorSettings.BubbleSizes["Medium"], MirrorSettings.BubbleSide("Huge"));
        Assert.True(MirrorSettings.BubbleSide("Small") < MirrorSettings.BubbleSide("Large"));
    }
}

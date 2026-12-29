using Notcho.Services;

namespace Notcho.Core.Tests;

public class OnAirTests
{
    static readonly Rect Area = new(0, 25, 1440, 850);

    [Fact]
    public void TheCountdown_ReadsNothingLeftOnlyOnceItsOver()
    {
        Assert.Equal("5:00", OnAirRules.Clock(TimeSpan.FromMinutes(5)));
        Assert.Equal("4:59", OnAirRules.Clock(TimeSpan.FromSeconds(298.2)));
        Assert.Equal("0:01", OnAirRules.Clock(TimeSpan.FromMilliseconds(10)));
        Assert.Equal("0:00", OnAirRules.Clock(TimeSpan.Zero));
        Assert.Equal("12:00", OnAirRules.Clock(TimeSpan.FromMinutes(12)));
        var now = DateTimeOffset.UnixEpoch;
        Assert.Equal(TimeSpan.Zero, OnAirRules.Left(now, now.AddSeconds(3)));
        Assert.Equal(TimeSpan.FromSeconds(3), OnAirRules.Left(now.AddSeconds(3), now));
    }

    [Fact]
    public void TheLowerThird_IsAsWideAsItsLongerLine_ButNeverPastItsShareOfTheDisplay()
    {
        var withTitle = OnAirRules.LowerThirdSize(200, 320, true, Area);
        var nameOnly = OnAirRules.LowerThirdSize(200, 320, false, Area);
        Assert.True(withTitle.Width > nameOnly.Width);
        Assert.True(withTitle.Height > nameOnly.Height);
        var long_ = OnAirRules.LowerThirdSize(5000, 0, false, Area);
        Assert.Equal(Area.Width * OnAirRules.MaxWidthShare, long_.Width);
    }

    [Fact]
    public void AnotherFeaturesWords_WrapToAFewLines_AndTheCardGrowsForThem()
    {
        var across = OnAirRules.MaxWordsWidth(Area);
        Assert.Equal(1, OnAirRules.NameLines(across - 1, Area));
        Assert.Equal(2, OnAirRules.NameLines(across * 1.5, Area));
        Assert.Equal(OnAirRules.MaxNameLines, OnAirRules.NameLines(across * 20, Area));
        var one = OnAirRules.LowerThirdSize(across * 2, 100, true, Area);
        var two = OnAirRules.LowerThirdSize(across * 2, 100, true, Area, nameLines: 2);
        Assert.Equal(one.Width, two.Width);
        Assert.Equal(OnAirRules.LineHeight(OnAirRules.NameSize), two.Height - one.Height);
    }

    [Fact]
    public void TheLowerThird_SitsLowOnTheSidePicked_InsideTheDisplay()
    {
        var size = new Size(400, 90);
        var left = OnAirRules.LowerThirdPlace(size, Area, OnAirSide.Left);
        var right = OnAirRules.LowerThirdPlace(size, Area, OnAirSide.Right);
        Assert.True(left.X > Area.X && left.X < Area.Center.X);
        Assert.True(right.X + size.Width < Area.Right && right.X > Area.Center.X);
        Assert.Equal(left.Y, right.Y);
        Assert.True(left.Y > Area.Center.Y && left.Y + size.Height < Area.Bottom);
    }
}

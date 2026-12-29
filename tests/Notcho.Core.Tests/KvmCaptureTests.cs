using Notcho.Platform;

namespace Notcho.Core.Tests;

public sealed class RawPointerMotionTests
{
    [Theory]
    [InlineData(10, 1)]
    [InlineData(1, 1 / 32.0)]
    [InlineData(6, 0.5)]
    [InlineData(20, 3.5)]
    [InlineData(0, 1)]
    [InlineData(99, 3.5)]
    public void ThePointerSpeedIsWindowsOwnMultiplier(int speed, double multiplier)
        => Assert.Equal(multiplier, RawPointerMotion.SpeedMultiplier(speed));

    [Fact]
    public void ARelativeReportIsItsCountsAtTheSpeed()
        => Assert.Equal((6d, -3d), new RawPointerMotion().Relative(4, -2, 1.5));

    [Fact]
    public void AnAbsoluteReportIsTheChangeFromTheLastInPixels()
    {
        var motion = new RawPointerMotion();
        Assert.Equal((0d, 0d), motion.Absolute(1000, 1000, 1920, 1080));
        var (dx, dy) = motion.Absolute(1000 + 65535 / 2, 1000, 1920, 1080);
        Assert.Equal(960, dx, 0.1);
        Assert.Equal(0, dy);
    }

    [Fact]
    public void ARelativeReportOrAResetStartsAbsoluteOver()
    {
        var motion = new RawPointerMotion();
        motion.Absolute(100, 100, 1920, 1080);
        motion.Relative(1, 1, 1);
        Assert.Equal((0d, 0d), motion.Absolute(30000, 30000, 1920, 1080));
        motion.Reset();
        Assert.Equal((0d, 0d), motion.Absolute(0, 0, 1920, 1080));
    }
}

public sealed class CapturedButtonsTests
{
    [Fact]
    public void AButtonPressedWhileCapturingIsTakenDownAndUp()
    {
        var buttons = new CapturedButtons();
        Assert.True(buttons.Take(1, true));
        Assert.True(buttons.Take(1, false));
    }

    [Fact]
    public void AButtonHeldAsThePointerCrossedIsLetGoOfHere()
    {
        var buttons = new CapturedButtons();
        Assert.False(buttons.Take(0, false));
        // And a capture starting again forgets what the last one took.
        buttons.Take(2, true);
        buttons.Clear();
        Assert.False(buttons.Take(2, false));
    }
}

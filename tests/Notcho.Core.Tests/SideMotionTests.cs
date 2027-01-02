using Notcho.Platform;

namespace Notcho.Core.Tests;

public sealed class SideMotionTests
{
    [Fact]
    public void ItStartsAsTheLipAndEndsWhole()
    {
        var start = SideMotion.At(0);
        Assert.Equal(SideMotion.LipShare, start.Height, 6);
        Assert.Equal(SideMotion.EdgeShare, start.Width, 6);
        Assert.Equal(0, start.Opacity, 6);
        Assert.Equal(new MotionFrame(1, 1, 1), SideMotion.At(1));
        Assert.Equal(SideMotion.At(1), SideMotion.At(3));
    }

    [Fact]
    public void ItPoursDownFirstThenOut()
    {
        // Tall before it's wide: the height is done before the width is halfway.
        var tall = SideMotion.At(SideMotion.HeightShare);
        Assert.Equal(1, tall.Height, 6);
        Assert.True(tall.Width < 0.8);
        // The width hasn't moved before it starts.
        Assert.Equal(SideMotion.EdgeShare, SideMotion.At(SideMotion.WidthStart).Width, 6);
    }

    [Fact]
    public void ItNeverGoesBackOnItself()
    {
        var last = SideMotion.At(0);
        for (var i = 1; i <= 100; i++)
        {
            var now = SideMotion.At(i / 100.0);
            Assert.True(now.Height >= last.Height && now.Width >= last.Width && now.Opacity >= last.Opacity);
            last = now;
        }
    }

    [Fact]
    public void FoldingIsThePourBackwards()
    {
        Same(SideMotion.At(1), SideMotion.Folding(0));
        Same(SideMotion.At(0.3), SideMotion.Folding(0.7));
        Same(SideMotion.At(0), SideMotion.Folding(1));
    }

    static void Same(MotionFrame expected, MotionFrame actual)
    {
        Assert.Equal(expected.Height, actual.Height, 9);
        Assert.Equal(expected.Width, actual.Width, 9);
        Assert.Equal(expected.Opacity, actual.Opacity, 9);
    }

    [Fact]
    public void RowsDripInOneAfterAnother()
    {
        var t = SideMotion.RowsStart + SideMotion.RowStep * 2;
        var first = SideMotion.Row(t, 0);
        var second = SideMotion.Row(t, 1);
        var third = SideMotion.Row(t, 2);
        Assert.True(first.Opacity > second.Opacity && second.Opacity > third.Opacity);
        Assert.Equal(0, third.Opacity, 6);
        Assert.Equal(SideMotion.RowDrop, third.Offset, 6);
        Assert.Equal(new MotionRow(1, 0), SideMotion.Row(1, 0));
    }

    [Fact]
    public void ALongListIsntWaitedFor()
    {
        Assert.Equal(SideMotion.Row(0.5, SideMotion.MostRowsStaggered), SideMotion.Row(0.5, 40));
        // The last staggered row is in its place by the end.
        Assert.Equal(new MotionRow(1, 0), SideMotion.Row(1, SideMotion.MostRowsStaggered));
        Assert.True(SideMotion.RowsStart + SideMotion.RowStep * SideMotion.MostRowsStaggered + SideMotion.RowLength <= 1);
    }
}

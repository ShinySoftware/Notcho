using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Core.Tests;

public class VirtualDisplayPlanTests
{
    static readonly VirtualDisplayAbilities Mac = new(7680, 4320, [(1920, 1080)]);

    [Fact]
    public void OffersSizesWithinTheMaximum()
    {
        Assert.Equal([(1280, 720), (1920, 1080), (2560, 1440), (3840, 2160)], VirtualDisplayPlan.Offered(Mac, false));
        Assert.Equal([(1280, 720), (1920, 1080)], VirtualDisplayPlan.Offered(new VirtualDisplayAbilities(1920, 1080, []), false));
    }

    /// <summary>HiDPI only at the sizes the platform starts in HiDPI, and only when twice the size fits.</summary>
    [Fact]
    public void OffersHiDpiWhereThePlatformDoes()
    {
        Assert.Equal([(1920, 1080)], VirtualDisplayPlan.Offered(Mac, true));
        Assert.Empty(VirtualDisplayPlan.Offered(new VirtualDisplayAbilities(2560, 1440, [(1920, 1080)]), true));
        Assert.Empty(VirtualDisplayPlan.Offered(new VirtualDisplayAbilities(7680, 4320, []), true));
    }

    [Theory]
    [InlineData(1920, 1080, false, true)]
    [InlineData(1920, 1080, true, true)]
    [InlineData(2560, 1440, true, false)]
    [InlineData(1000, 1000, false, false)]
    [InlineData(0, 0, false, false)]
    public void CanMakeWhatsOffered(int width, int height, bool hiDpi, bool expected)
        => Assert.Equal(expected, VirtualDisplayPlan.CanMake(Mac, width, height, hiDpi));

    [Fact]
    public void NextSerialFillsTheFirstGap()
    {
        Assert.Equal(1u, VirtualDisplayPlan.NextSerial([]));
        Assert.Equal(3u, VirtualDisplayPlan.NextSerial([new(1, 1920, 1080, false), new(2, 1280, 720, false)]));
        Assert.Equal(2u, VirtualDisplayPlan.NextSerial([new(1, 1920, 1080, false), new(3, 1280, 720, false)]));
    }

    [Fact]
    public void RoundTripsThroughSettings()
    {
        var spec = new VirtualDisplaySpec(7, 1920, 1080, true);
        Assert.Equal("7|1920|1080|1", VirtualDisplayPlan.Serialize(spec));
        Assert.Equal(spec, VirtualDisplayPlan.Parse(VirtualDisplayPlan.Serialize(spec)));
        Assert.Equal((3840, 2160), (spec.PixelWidth, spec.PixelHeight));
    }

    [Theory]
    [InlineData("")]
    [InlineData("0|1920|1080|0")]
    [InlineData("1|-5|1080|0")]
    [InlineData("1|1920|1080|2")]
    [InlineData("1|1920|1080")]
    [InlineData("x|1920|1080|0")]
    public void BadLinesArentDisplays(string line) => Assert.Null(VirtualDisplayPlan.Parse(line));

    [Fact]
    public void LoadKeepsEachSerialOnce()
    {
        var loaded = VirtualDisplayPlan.Load(["1|1920|1080|0", "nonsense", "1|1280|720|0", "2|2560|1440|0"]);
        Assert.Equal([new VirtualDisplaySpec(1, 1920, 1080, false), new VirtualDisplaySpec(2, 2560, 1440, false)], loaded);
    }

    [Fact]
    public void DescribesSizeAndHiDpi()
    {
        Assert.Equal("1920 × 1080", VirtualDisplayPlan.Describe(new(1, 1920, 1080, false)));
        Assert.Equal("1920 × 1080 HiDPI", VirtualDisplayPlan.Describe(new(1, 1920, 1080, true)));
    }

    /// <summary>Windows' driver is set up with four outputs, so there can be four at most; elsewhere there's no limit.</summary>
    [Fact]
    public void AddsUpToTheMaximumCount()
    {
        var windows = new VirtualDisplayAbilities(3840, 2160, [], 4);
        Assert.True(VirtualDisplayPlan.CanAdd(windows, 3));
        Assert.False(VirtualDisplayPlan.CanAdd(windows, 4));
        Assert.True(VirtualDisplayPlan.CanAdd(Mac, 40));
    }

    /// <summary>Only what can still be made comes back, as many as there can be, oldest first.</summary>
    [Fact]
    public void BringsBackWhatCanStillBeMade()
    {
        var windows = new VirtualDisplayAbilities(3840, 2160, [], 2);
        var back = VirtualDisplayPlan.ToBringBack(["1|1920|1080|1", "2|7680|4320|0", "3|1280|720|0", "4|2560|1440|0", "5|3840|2160|0"], windows);
        Assert.Equal([new VirtualDisplaySpec(3, 1280, 720, false), new VirtualDisplaySpec(4, 2560, 1440, false)], back);
        Assert.Empty(VirtualDisplayPlan.ToBringBack(["1|1920|1080|0"], new VirtualDisplayAbilities(0, 0, [])));
    }

    /// <summary>A crash's leftovers go at the next start, unless the same display is being brought back over itself.</summary>
    [Fact]
    public void RemovesLeftoversNotBroughtBack()
    {
        var leftovers = VirtualDisplayPlan.LeftoversToRemove(["1|1920|1080|0", "2|2560|1440|0", "junk"], [new VirtualDisplaySpec(2, 1280, 720, false)]);
        Assert.Equal([new VirtualDisplaySpec(1, 1920, 1080, false)], leftovers);
        Assert.Empty(VirtualDisplayPlan.LeftoversToRemove([], []));
    }
}

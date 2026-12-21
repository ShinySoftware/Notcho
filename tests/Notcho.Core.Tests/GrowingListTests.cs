using Notcho.Views;

namespace Notcho.Core.Tests;

/// <summary>What a tab fits to the panel's height (see <see cref="GrowingList"/>).</summary>
public sealed class GrowingListTests
{
    /// <summary>A list that scrolls gets shorter where the panel has less room than it asks for, down to a few rows.</summary>
    [Theory]
    [InlineData(-60, 240)]
    [InlineData(-180, 120)]
    public void AListThatScrollsGetsShorter(double extra, double height)
    {
        var tab = new Grid();
        var scroller = GrowingList.Attach(tab, new BoxView(), 300);

        GrowingList.Of(tab)!.Grow(extra);

        Assert.Equal(height, scroller.HeightRequest);
    }

    /// <summary>Where even that's too tall the panel scrolls the tab, so the list shows everything rather than scrolling within it.</summary>
    [Fact]
    public void AListInATabThatScrollsShowsEverything()
    {
        var tab = new Grid();
        GrowingList.Attach(tab, () => 700, extra => extra, scrolls: true);
        var list = GrowingList.Of(tab)!;

        list.Grow(-1);

        Assert.Equal(700, list.Extra);
    }

    /// <summary>One already shorter than that stays as it is.</summary>
    [Fact]
    public void AShortListStaysAsItIs()
    {
        var tab = new Grid();
        var scroller = GrowingList.Attach(tab, new BoxView(), 90);

        GrowingList.Of(tab)!.Grow(-40);

        Assert.Equal(90, scroller.HeightRequest);
    }

    /// <summary>One that shows more rows or items grows up to all it has, and never shrinks: the tab scrolls instead.</summary>
    [Fact]
    public void RowsGrowUpToAllThereAre()
    {
        var tab = new Grid();
        GrowingList.Attach(tab, () => 80, extra => extra);
        var list = GrowingList.Of(tab)!;

        list.Grow(200);
        Assert.Equal(80, list.Extra);
        list.Grow(-50);
        Assert.Equal(0, list.Extra);
    }
}

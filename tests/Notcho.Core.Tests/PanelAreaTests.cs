using Microsoft.Maui.Graphics;
using Notcho.Services;
using Notcho.Views;

namespace Notcho.Core.Tests;

/// <summary>The open panel's middle: the list down the side, the tab beside it, the controls under the tab.</summary>
public sealed class PanelAreaTests
{
    const double Left = PanelArea.SideWidth + PanelArea.Gap;

    [Fact]
    public void AShortTabIsAsTallAsTheListWithTheControlsAtTheBottom()
    {
        var at = PanelArea.Arrangement.Of(798, side: 400, main: 150, controls: 30, given: null, fills: false);

        Assert.Equal(new Size(798, 400), at.Size);
        Assert.Equal(new Rect(0, 0, PanelArea.SideWidth, 400), at.Side);
        Assert.Equal(new Rect(Left, 0, 798 - Left, 150), at.Main);
        Assert.Equal(new Rect(Left, 370, 798 - Left, 30), at.Controls);
    }

    [Fact]
    public void ATallTabMakesTheListAsTall()
    {
        var at = PanelArea.Arrangement.Of(798, side: 400, main: 500, controls: 30, given: null, fills: false);

        Assert.Equal(500 + PanelArea.Spacing + 30, at.Size.Height);
        Assert.Equal(at.Size.Height, at.Side.Height);
        Assert.Equal(500, at.Main.Height);
    }

    [Fact]
    public void WithoutTheListTheTabHasThePanelToItself()
    {
        var at = PanelArea.Arrangement.Of(616, side: null, main: 200, controls: 0, given: null, fills: false);

        Assert.Equal(new Size(616, 200), at.Size);
        Assert.Equal(new Rect(0, 0, 616, 200), at.Main);
        Assert.Equal(Rect.Zero, at.Side);
        Assert.Equal(Rect.Zero, at.Controls);
    }

    [Fact]
    public void ATabThatFillsTakesTheHeightItsDraggedTo()
    {
        var at = PanelArea.Arrangement.Of(616, side: null, main: 900, controls: 30, given: 300, fills: true);

        Assert.Equal(300 - 30 - PanelArea.Spacing, at.Main.Height);
        Assert.Equal(270, at.Controls.Y);
    }

    /// <summary>Slid out over the tab, the list takes none of its width, and is as tall as it asks to be.</summary>
    [Fact]
    public void TheListOverTheTabLeavesItTheWholeWidth()
    {
        var at = PanelArea.Arrangement.Of(616, side: 400, main: 150, controls: 30, given: null, fills: false, over: true);

        Assert.Equal(new Size(616, 400), at.Size);
        Assert.Equal(new Rect(0, 0, PanelArea.SideWidth, 400), at.Side);
        Assert.Equal(new Rect(0, 0, 616, 150), at.Main);
        Assert.Equal(new Rect(0, 370, 616, 30), at.Controls);
    }

    /// <summary>There's no limit on favourites: the list scrolls.</summary>
    [Fact]
    public void FavouritesAreAllKept()
    {
        var ids = Enumerable.Range(0, 40).Select(i => $"Tab{i}").ToArray();
        var settings = new AppSettings();
        settings.Bind(new DrawTests.MemorySettings());

        settings.StripTabs = ids;

        Assert.Equal(ids, settings.StripTabs);
    }
}

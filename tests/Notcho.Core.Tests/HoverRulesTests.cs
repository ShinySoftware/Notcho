using Notcho.Platform;

namespace Notcho.Core.Tests;

public sealed class HoverRulesTests
{
    static readonly Rect Display = new(0, 0, 1440, 900);

    [Fact]
    public void TheDocksEdgeIsWhereItsIconsAre()
    {
        Assert.Equal(DockEdge.Bottom, HoverRules.EdgeOf(new Rect(700, 840, 56, 56), Display));
        Assert.Equal(DockEdge.Left, HoverRules.EdgeOf(new Rect(2, 400, 56, 56), Display));
        Assert.Equal(DockEdge.Right, HoverRules.EdgeOf(new Rect(1382, 400, 56, 56), Display));
    }

    [Fact]
    public void TheWindowGoesAwayFromTheEdgeAndStaysOnTheDisplay()
    {
        Assert.Equal(new Rect(628, 534, 200, 300), HoverRules.BesideDock(new Rect(700, 840, 56, 56), new Size(200, 300), Display));
        Assert.Equal(new Rect(64, 278, 200, 300), HoverRules.BesideDock(new Rect(2, 400, 56, 56), new Size(200, 300), Display));
        // Under the clock at the right end of the menu bar, pushed back inside.
        Assert.Equal(new Rect(1200, 30, 240, 80), HoverRules.UnderMenuBar(new Rect(1380, 0, 60, 24), new Size(240, 80), Display));
    }

    [Fact]
    public void ThePointerCrossingTheGapKeepsTheWindow()
    {
        var icon = new Rect(700, 840, 56, 56);
        var window = HoverRules.BesideDock(icon, new Size(200, 300), Display);
        Assert.True(HoverRules.Keeps(icon, window, new Point(728, 837)));
        Assert.True(HoverRules.Keeps(icon, window, new Point(640, 600)));
        Assert.False(HoverRules.Keeps(icon, window, new Point(900, 860)));
    }

    [Fact]
    public void AnIconIsFoundUnderThePointerAndOnlyNearAnEdgeIsItLookedFor()
    {
        var icons = new[] { new MenuBarIcon(MenuBarIconKind.Battery, new Rect(1200, 0, 30, 24)), new MenuBarIcon(MenuBarIconKind.Clock, new Rect(1300, 0, 120, 24)) };
        Assert.Equal(MenuBarIconKind.Clock, HoverRules.Over(icons, i => i.Frame, new Point(1310, 10))!.Kind);
        Assert.Null(HoverRules.Over(icons, i => i.Frame, new Point(1260, 10)));
        Assert.True(HoverRules.NearAnEdge([Display], new Point(700, 10)));
        Assert.False(HoverRules.NearAnEdge([Display], new Point(700, 450)));
    }

    [Fact]
    public void ATracksPlaceIsWrittenAsAClock()
    {
        Assert.Equal("1:23", HoverRules.Clock(83));
        Assert.Equal("1:02:03", HoverRules.Clock(3723));
    }

    [Fact]
    public void AStatusItemIsReadByItsIdentifier()
    {
        Assert.Equal(MenuBarIconKind.WiFi, HoverRules.MenuBarKind("com.apple.menuextra.wifi"));
        Assert.Equal(MenuBarIconKind.NowPlaying, HoverRules.MenuBarKind("com.apple.menuextra.now-playing"));
        Assert.Equal(MenuBarIconKind.Clock, HoverRules.MenuBarKind("com.apple.menuextra.clock"));
        Assert.Null(HoverRules.MenuBarKind("com.apple.menuextra.focusmode"));
        // Another app's item named for a battery isn't the system's.
        Assert.Null(HoverRules.MenuBarKind("com.example.battery"));
        Assert.Null(HoverRules.MenuBarKind(null));
    }
}

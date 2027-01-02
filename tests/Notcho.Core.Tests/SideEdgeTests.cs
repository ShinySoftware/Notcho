using Notcho.Platform;

namespace Notcho.Core.Tests;

public sealed class SideEdgeTests
{
    // A laptop with the menu bar along its top, and a monitor to its right whose top is above the laptop's.
    static readonly SideDisplay Laptop = new("laptop", "Built-in", new Rect(0, 0, 1512, 982), new Rect(0, 33, 1512, 949), IsPrimary: true);
    static readonly SideDisplay Monitor = new("monitor", "Studio", new Rect(1512, -300, 1920, 1080), new Rect(1512, -275, 1920, 1055), IsPrimary: false);
    static readonly IReadOnlyList<SideDisplay> Both = [Laptop, Monitor];

    [Fact]
    public void ALoneDisplayOffersBothEdges()
        => Assert.Equal([NotchSide.Left, NotchSide.Right], SideEdge.Offered([Laptop], Laptop));

    [Fact]
    public void TheDocksEdgeIsNotOffered()
    {
        var docked = Laptop with { DockSide = NotchSide.Left, Usable = new Rect(70, 33, 1442, 949) };
        Assert.Equal([NotchSide.Right], SideEdge.Offered([docked], docked));
    }

    [Fact]
    public void WhereTwoDisplaysMeetOnlyTheOuterStretchesHaveSides()
    {
        // The monitor covers the laptop's right edge down to 780, the laptop the monitor's left from 0: the laptop's right
        // has a lip below the monitor, and the monitor's left one above the laptop, wherever either is put.
        Assert.Equal([NotchSide.Left, NotchSide.Right], SideEdge.Offered(Both, Laptop));
        Assert.Equal([NotchSide.Left, NotchSide.Right], SideEdge.Offered(Both, Monitor));
        var below = SideEdge.Span(Both, Laptop, NotchSide.Right, 0.2)!.Value;
        Assert.True(below.From >= 780 && below.To <= 982);
        var above = SideEdge.Span(Both, Monitor, NotchSide.Left, 0.9)!.Value;
        Assert.True(above.From >= -275 && above.To <= 0);
    }

    [Fact]
    public void AnEdgeWhollyCoveredHasNoSide()
    {
        var left = SideDisplay("left", new Rect(-1512, 0, 1512, 982));
        var main = new SideDisplay("main", "Main", new Rect(0, 0, 1512, 982), new Rect(0, 33, 1512, 949), IsPrimary: true);
        Assert.Equal([NotchSide.Right], SideEdge.Offered([main, left], main));
    }

    [Fact]
    public void AnEdgeHalfCoveredStillHasASideOnItsOuterStretch()
    {
        // A small display beside the bottom half of a tall one: the tall one's right edge is outer above it.
        var tall = new SideDisplay("tall", "Tall", new Rect(0, 0, 1000, 1600), new Rect(0, 25, 1000, 1575), IsPrimary: true);
        var small = new SideDisplay("small", "Small", new Rect(1000, 900, 800, 700), new Rect(1000, 900, 800, 700), IsPrimary: false);
        Assert.Contains(NotchSide.Right, SideEdge.Offered([tall, small], tall));
        var span = SideEdge.Span([tall, small], tall, NotchSide.Right, 0.9);
        Assert.NotNull(span);
        // Put near the bottom, it's kept in the outer stretch above the small display.
        Assert.True(span.Value.To <= 900);
    }

    [Fact]
    public void TheLipIsCentredOnItsPlaceWithinTheUsableHeight()
    {
        var span = SideEdge.Span([Laptop], Laptop, NotchSide.Left, 0.5)!.Value;
        Assert.Equal(SideEdge.MaxLength, span.To - span.From, 3);
        Assert.Equal(33 + 949 / 2.0, (span.From + span.To) / 2, 3);

        var top = SideEdge.Span([Laptop], Laptop, NotchSide.Left, 0)!.Value;
        Assert.Equal(33, top.From, 3);
        var bottom = SideEdge.Span([Laptop], Laptop, NotchSide.Left, 1)!.Value;
        Assert.Equal(982, bottom.To, 3);
    }

    [Fact]
    public void TheLipIsNeverMoreThanHalfTheHeight()
    {
        Assert.Equal(90, SideEdge.Length(SideDisplay("low", new Rect(0, 0, 800, 300))), 3);
        Assert.Equal(60, SideEdge.Length(SideDisplay("tiny", new Rect(0, 0, 800, 120))), 3);
        Assert.Equal(SideEdge.MinLength, SideEdge.Length(Laptop with { Usable = new Rect(0, 0, 1512, 200) }), 3);
    }

    [Fact]
    public void ItSwellsByDistanceAlone()
    {
        var span = SideEdge.Span([Laptop], Laptop, NotchSide.Left, 0.5)!.Value;
        var middle = (span.From + span.To) / 2;
        Assert.Equal(1, SideEdge.Swell(Laptop, NotchSide.Left, span, new Point(0, middle)));
        Assert.Equal(0, SideEdge.Swell(Laptop, NotchSide.Left, span, new Point(SideEdge.SwellReach + 1, middle)));
        var half = SideEdge.Swell(Laptop, NotchSide.Left, span, new Point(SideEdge.SwellReach / 2, middle));
        Assert.InRange(half, 0.3, 0.7);
        // Past the lip's end counts as far as across from it.
        Assert.Equal(half, SideEdge.Swell(Laptop, NotchSide.Left, span, new Point(0, span.To + SideEdge.SwellReach / 2)));
        // The pointer on another display swells nothing.
        Assert.Equal(0, SideEdge.Swell(Laptop, NotchSide.Right, span, new Point(1600, middle)));
    }

    [Fact]
    public void TheSwellingComesInSteps()
    {
        var span = SideEdge.Span([Laptop], Laptop, NotchSide.Right, 0.5)!.Value;
        var middle = (span.From + span.To) / 2;
        var swells = Enumerable.Range(0, 900).Select(i => SideEdge.Swell(Laptop, NotchSide.Right, span, new Point(1512 - i / 10.0, middle))).Distinct().ToList();
        Assert.True(swells.Count <= SideEdge.SwellSteps + 1);
    }

    [Fact]
    public void ThePillSwellsInToTheDisplayFromTheEdge()
    {
        var span = (From: 300.0, To: 500.0);
        var rest = SideEdge.Pill(Laptop, NotchSide.Right, span, 0);
        var full = SideEdge.Pill(Laptop, NotchSide.Right, span, 1);
        Assert.Equal(1512, rest.Right, 3);
        Assert.Equal(1512, full.Right, 3);
        Assert.Equal(SideEdge.RestThickness, rest.Width, 3);
        Assert.Equal(SideEdge.SwollenThickness, full.Width, 3);
        var area = SideEdge.Area(Laptop, NotchSide.Right, span);
        Assert.True(area.Contains(full) || (area.Left <= full.Left && area.Right >= full.Right));
    }

    [Fact]
    public void ARestCountsAtTheEdgeBesideTheLip()
    {
        var span = (From: 300.0, To: 500.0);
        Assert.True(SideEdge.AtEdge(Laptop, NotchSide.Left, span, new Point(0, 400)));
        Assert.True(SideEdge.AtEdge(Laptop, NotchSide.Left, span, new Point(1, 300 - SideEdge.SpanSlack)));
        Assert.False(SideEdge.AtEdge(Laptop, NotchSide.Left, span, new Point(0, 100)));
        Assert.False(SideEdge.AtEdge(Laptop, NotchSide.Left, span, new Point(10, 400)));
        // A Windows display at 150% ends a fraction of a point short of its right edge.
        Assert.True(SideEdge.AtEdge(Laptop, NotchSide.Right, span, new Point(1511.33, 400)));
    }

    [Fact]
    public void TheHalvesMeetInTheLipsMiddle()
    {
        Assert.Equal(SideHalf.Top, SideEdge.Half((300, 500), 399));
        Assert.Equal(SideHalf.Bottom, SideEdge.Half((300, 500), 400));
    }

    [Fact]
    public void TheShelfSlidesOutFlatAgainstItsEdgeAndInsideTheUsableArea()
    {
        var span = SideEdge.Span([Laptop], Laptop, NotchSide.Left, 0.5)!.Value;
        var shelf = SideEdge.Shelf(Laptop, NotchSide.Left, span, new Size(340, 600));
        Assert.Equal(0, shelf.Left, 3);
        Assert.Equal(340, shelf.Width, 3);
        Assert.Equal((span.From + span.To) / 2, shelf.Center.Y, 3);

        // Near the top, and taller than there's room for, it's kept in.
        var high = SideEdge.Shelf(Laptop, NotchSide.Right, (40, 200), new Size(340, 5000));
        Assert.Equal(1512, high.Right, 3);
        Assert.Equal(33 + SideEdge.ShelfMargin, high.Top, 3);
        Assert.Equal(982 - SideEdge.ShelfMargin, high.Bottom, 3);

        // Never wider than its share of the display.
        var narrow = SideDisplay("narrow", new Rect(0, 0, 600, 900));
        Assert.Equal(600 * SideEdge.MaxShelfShare, SideEdge.Shelf(narrow, NotchSide.Left, (300, 500), new Size(340, 400)).Width, 3);
    }

    [Fact]
    public void AnOpenShelfIsKeptWhileThePointerIsOnOrBesideIt()
    {
        var shelf = new Rect(0, 200, 340, 500);
        Assert.True(SideEdge.KeepsOpen(Laptop, NotchSide.Left, shelf, new Point(100, 300)));
        Assert.True(SideEdge.KeepsOpen(Laptop, NotchSide.Left, shelf, new Point(340 + SideEdge.KeepMargin - 1, 300)));
        Assert.False(SideEdge.KeepsOpen(Laptop, NotchSide.Left, shelf, new Point(500, 300)));
        Assert.False(SideEdge.KeepsOpen(Laptop, NotchSide.Left, shelf, new Point(100, 100)));
    }

    [Fact]
    public void SpotsAreOnThePickedDisplaysOrThePrimaryAlone()
    {
        static double Middle(SideDisplay d, NotchSide s) => 0.5;
        var spots = SideEdge.Spots(Both, [], [NotchSide.Left, NotchSide.Right], Middle);
        Assert.Equal(["laptop|Left", "laptop|Right"], spots.Select(s => s.Key).ToList());

        var picked = SideEdge.Spots(Both, ["laptop", "monitor"], [NotchSide.Left, NotchSide.Right], Middle);
        Assert.Equal(["laptop|Left", "laptop|Right", "monitor|Left", "monitor|Right"], picked.Select(s => s.Key).ToList());
        var side = SideDisplay("side", new Rect(1512, 0, 1512, 982));
        // Side by side and the same height, the inner edges have none.
        Assert.Equal(["laptop|Left", "side|Right"], SideEdge.Spots([Laptop, side], ["laptop", "side"], [NotchSide.Left, NotchSide.Right], Middle).Select(s => s.Key).ToList());

        // Only an unplugged display picked: the primary's, as the top notch does.
        var gone = SideEdge.Spots(Both, ["unplugged"], [NotchSide.Right], Middle);
        Assert.Equal(["laptop|Right"], gone.Select(s => s.Key).ToList());
    }

    [Fact]
    public void APlaceIsAFractionOfTheUsableHeight()
    {
        Assert.Equal(0.5, SideEdge.PlaceOf(Laptop, 33 + 949 / 2.0), 3);
        Assert.Equal(0, SideEdge.PlaceOf(Laptop, -100));
        Assert.Equal(1, SideEdge.PlaceOf(Laptop, 5000));
    }

    static SideDisplay SideDisplay(string id, Rect frame) => new(id, id, frame, frame, IsPrimary: true);
}

public sealed class SideRestTests
{
    static readonly DateTimeOffset Start = new(2027, 1, 2, 10, 0, 0, TimeSpan.Zero);
    static readonly TimeSpan Rest = TimeSpan.FromMilliseconds(500);

    [Fact]
    public void ARestAtTheEdgeOpensOnceItsLongEnough()
    {
        var rest = new SideRest();
        Assert.False(rest.Update(true, false, Start, Rest));
        Assert.False(rest.Update(true, false, Start.AddMilliseconds(300), Rest));
        Assert.True(rest.Update(true, false, Start.AddMilliseconds(500), Rest));
    }

    [Fact]
    public void LeavingTheEdgeStartsItAgain()
    {
        var rest = new SideRest();
        rest.Update(true, false, Start, Rest);
        rest.Update(false, false, Start.AddMilliseconds(300), Rest);
        Assert.False(rest.Update(true, false, Start.AddMilliseconds(400), Rest));
        Assert.False(rest.Update(true, false, Start.AddMilliseconds(800), Rest));
        Assert.True(rest.Update(true, false, Start.AddMilliseconds(900), Rest));
    }

    [Fact]
    public void AButtonHeldAtTheEdgeNeverOpensItTillThePointerLeaves()
    {
        // A window dragged to the edge to snap it, let go of there.
        var rest = new SideRest();
        Assert.False(rest.Update(true, true, Start, Rest));
        Assert.False(rest.Update(true, true, Start.AddSeconds(2), Rest));
        Assert.False(rest.Update(true, false, Start.AddSeconds(3), Rest));
        Assert.False(rest.Update(true, false, Start.AddSeconds(5), Rest));
        rest.Update(false, false, Start.AddSeconds(6), Rest);
        Assert.False(rest.Update(true, false, Start.AddSeconds(7), Rest));
        Assert.True(rest.Update(true, false, Start.AddSeconds(7.5), Rest));
    }

    [Fact]
    public void OnceOpenedTheEdgeWaitsForThePointerToLeave()
    {
        var rest = new SideRest();
        rest.Update(true, false, Start, Rest);
        Assert.True(rest.Update(true, false, Start.AddSeconds(1), Rest));
        Assert.False(rest.Update(true, false, Start.AddSeconds(3), Rest));
        Assert.False(rest.Update(true, false, Start.AddSeconds(10), Rest));
    }

    [Fact]
    public void FoldedAwayAtTheEdgeItDoesNotOpenAgainByItself()
    {
        var rest = new SideRest();
        rest.Update(true, false, Start, Rest);
        rest.Disarm();
        Assert.False(rest.Update(true, false, Start.AddSeconds(5), Rest));
        rest.Update(false, false, Start.AddSeconds(6), Rest);
        rest.Update(true, false, Start.AddSeconds(7), Rest);
        Assert.True(rest.Update(true, false, Start.AddSeconds(8), Rest));
    }
}

public sealed class SideHalfTests
{
    [Fact]
    public void ASplitLipIsTwoPillsWithAGapBetween()
    {
        var span = (100.0, 300.0);
        var top = SideEdge.HalfOf(span, SideHalf.Top);
        var bottom = SideEdge.HalfOf(span, SideHalf.Bottom);
        Assert.Equal(100, top.From);
        Assert.Equal(200 - SideEdge.HalfGap / 2, top.To);
        Assert.Equal(200 + SideEdge.HalfGap / 2, bottom.From);
        Assert.Equal(300, bottom.To);
        Assert.Equal(SideEdge.HalfGap, bottom.From - top.To, 6);
    }

    [Fact]
    public void EachHalfsShelfSlidesOutBesideIt()
    {
        var display = new SideDisplay("d", "D", new Rect(0, 0, 1512, 982), new Rect(0, 33, 1512, 949), IsPrimary: true);
        var span = (300.0, 700.0);
        var top = SideEdge.Shelf(display, NotchSide.Left, SideEdge.HalfOf(span, SideHalf.Top), new Size(340, 300));
        var bottom = SideEdge.Shelf(display, NotchSide.Left, SideEdge.HalfOf(span, SideHalf.Bottom), new Size(340, 300));
        Assert.True(top.Center.Y < bottom.Center.Y);
        Assert.Equal(SideHalf.Top, SideEdge.Half(span, 350));
        Assert.Equal(SideHalf.Bottom, SideEdge.Half(span, 650));
    }
}

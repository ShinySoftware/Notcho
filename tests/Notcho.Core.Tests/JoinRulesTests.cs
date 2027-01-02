using Notcho.Platform;

namespace Notcho.Core.Tests;

public sealed class JoinRulesTests
{
    static readonly Rect Room = new(0, 0, 1200, 800);

    [Fact]
    public void ColumnsShareTheWidth()
    {
        var frames = JoinRules.Arrange(JoinLayout.Columns, Room, 3);
        Assert.Equal([new Rect(0, 0, 400, 800), new Rect(400, 0, 400, 800), new Rect(800, 0, 400, 800)], frames);
    }

    [Fact]
    public void AGridLeavesNothingEmpty()
    {
        var frames = JoinRules.Arrange(JoinLayout.Grid, Room, 3);
        Assert.Equal(new Rect(0, 0, 600, 400), frames[0]);
        Assert.Equal(new Rect(600, 0, 600, 400), frames[1]);
        // The last row's one window takes the whole row.
        Assert.Equal(new Rect(0, 400, 1200, 400), frames[2]);
    }

    [Fact]
    public void AMainWindowHasTheStackBesideIt()
    {
        var frames = JoinRules.Arrange(JoinLayout.MainStack, Room, 3);
        Assert.Equal(new Rect(0, 0, 720, 800), frames[0]);
        Assert.Equal(new Rect(720, 0, 480, 400), frames[1]);
        Assert.Equal(new Rect(720, 400, 480, 400), frames[2]);
        var bento = JoinRules.Arrange(JoinLayout.Bento, Room, 4);
        Assert.Equal(new Rect(0, 0, 660, 800), bento[0]);
        Assert.Equal(new Rect(660, 0, 270, 400), bento[1]);
        Assert.Equal(new Rect(930, 0, 270, 400), bento[2]);
        Assert.Equal(new Rect(660, 400, 540, 400), bento[3]);
    }

    [Fact]
    public void MovedWholeTheOthersMoveAsMuch()
    {
        var frames = new Dictionary<string, Rect> { ["a"] = new(0, 0, 600, 800), ["b"] = new(600, 0, 600, 800) };
        var follow = JoinRules.Follow(frames, "a", frames["a"], new Rect(100, 50, 600, 800));
        Assert.Equal(new Rect(700, 50, 600, 800), follow["b"]);
    }

    [Fact]
    public void ResizedAWindowsSharedEdgeStaysShared()
    {
        var frames = new Dictionary<string, Rect> { ["a"] = new(0, 0, 600, 800), ["b"] = new(600, 0, 600, 800), ["c"] = new(0, 800, 1200, 200) };
        // a's right edge dragged out to 700: b's left edge follows; c, under both, keeps its width.
        var follow = JoinRules.Follow(frames, "a", frames["a"], new Rect(0, 0, 700, 800));
        Assert.Equal(new Rect(700, 0, 500, 800), follow["b"]);
        Assert.False(follow.ContainsKey("c"));
        // a's bottom raised to 700: b's bottom lines up with it, and c's top meets it.
        follow = JoinRules.Follow(frames, "a", frames["a"], new Rect(0, 0, 600, 700));
        Assert.Equal(new Rect(600, 0, 600, 700), follow["b"]);
        Assert.Equal(new Rect(0, 700, 1200, 300), follow["c"]);
    }

    [Fact]
    public void AWindowJoinsTheOneWhoseTitleItsLetGoOver()
    {
        var windows = new List<(string, Rect)> { ("dragged", new(100, 100, 400, 300)), ("front", new(300, 200, 500, 400)), ("back", new(0, 0, 1200, 800)) };
        Assert.Equal("front", JoinRules.JoinTarget(windows, "dragged", new Point(400, 220)));
        // Lower down a window isn't its title: nothing joins.
        Assert.Null(JoinRules.JoinTarget(windows, "dragged", new Point(400, 500)));
        Assert.Equal("back", JoinRules.JoinTarget(windows, "dragged", new Point(900, 20)));
    }
}

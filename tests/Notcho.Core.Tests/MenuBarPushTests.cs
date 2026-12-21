using Notcho.Services;

namespace Notcho.Core.Tests;

public class MenuBarPushTests
{
    [Fact]
    public void One_push_that_carries_on_brings_it_out()
    {
        var push = new MenuBarPush();
        Assert.False(push.Moved(0, 20, 0));
        Assert.False(push.Moved(0, 20, 50));
        Assert.True(push.Moved(0, 25, 100));
    }

    [Fact]
    public void Nudges_with_pauses_between_never_add_up()
    {
        var push = new MenuBarPush();
        Assert.False(push.Moved(0, 40, 0));
        Assert.False(push.Moved(0, 40, 400));
        Assert.False(push.Moved(0, 40, 800));
    }

    [Fact]
    public void Below_the_top_is_no_push()
    {
        var push = new MenuBarPush();
        Assert.False(push.Moved(5, 100, 0));
    }

    [Fact]
    public void Leaving_the_top_or_coming_down_starts_over()
    {
        var push = new MenuBarPush();
        Assert.False(push.Moved(0, 50, 0));
        Assert.False(push.Moved(0, -2, 20));
        Assert.False(push.Moved(0, 50, 40));
        Assert.False(push.Moved(3, 0, 60));
        Assert.False(push.Moved(0, 50, 80));
    }

    [Fact]
    public void Sideways_along_the_top_keeps_it_going()
    {
        var push = new MenuBarPush();
        Assert.False(push.Moved(0, 40, 0));
        Assert.False(push.Moved(0, 0, 50));
        Assert.True(push.Moved(0, 30, 100));
    }

    [Fact]
    public void After_bringing_it_out_the_next_push_starts_over()
    {
        var push = new MenuBarPush();
        Assert.True(push.Moved(0, 70, 0));
        Assert.False(push.Moved(0, 30, 50));
    }
}

using Notcho.Chips;
using Notcho.Services;

namespace Notcho.Core.Tests;

public class RecentTabListTests
{
    static NotchTabInfo Tab(string id) => new(id, "circle", id, TabGroup.Tools);

    [Fact]
    public void Used_PutsTheTabFirst()
        => Assert.Equal(["Timer", "Media", "Files"], RecentTabList.Used(["Media", "Files"], "Timer"));

    [Fact]
    public void Used_MovesATabAlreadyThereToTheFront_Once()
        => Assert.Equal(["Files", "Media", "Timer"], RecentTabList.Used(["Media", "Files", "Timer"], "Files"));

    [Fact]
    public void Used_KeepsOnlyTheLastFive()
    {
        var recent = RecentTabList.Used(["A", "B", "C", "D", "E"], "F");
        Assert.Equal(RecentTabList.Max, recent.Count);
        Assert.Equal(["F", "A", "B", "C", "D"], recent);
    }

    [Fact]
    public void Used_NeverKeepsAllTabs()
        => Assert.Equal(["Media"], RecentTabList.Used(["Media"], NotchTabInfo.AllTabsId));

    [Fact]
    public void Trim_DropsBlanksAndRepeats()
        => Assert.Equal(["A", "B"], RecentTabList.Trim(["A", "", " ", "A", "B", NotchTabInfo.AllTabsId]));

    [Fact]
    public void Showing_LeavesOutTabsThatCantBeOpened_InOrder()
    {
        var usable = new[] { Tab("Files"), Tab("Media"), Tab("Timer") };
        var shown = RecentTabList.Showing(["Camera", "Timer", "Gone", "Files"], usable);
        Assert.Equal(["Timer", "Files"], shown.Select(t => t.Id));
    }

    [Fact]
    public void Showing_NothingUsed_IsEmpty()
        => Assert.Empty(RecentTabList.Showing([], [Tab("Files")]));
}

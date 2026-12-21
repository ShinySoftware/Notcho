using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>There's no limit on favourites: the strip shows the ones that fit, and nothing is ever squeezed or lost for it.</summary>
public sealed class StripFitTests
{
    [Theory]
    [InlineData(5, 5)]
    [InlineData(11, 11)]
    [InlineData(12, 11)]
    [InlineData(47, 11)]
    public void ShowsAsManyAsFit(int favourites, int shown)
        => Assert.Equal(shown, StripFit.Count(favourites, room: 400, open: 100, button: 30));

    [Fact]
    public void ALongerNameLeavesRoomForFewer()
        => Assert.Equal(9, StripFit.Count(47, room: 400, open: 145, button: 30));

    [Theory]
    [InlineData(0, 400)]
    [InlineData(5, 40)]
    public void ShowsNoneWithNoneOrNoRoom(int favourites, double room)
        => Assert.Equal(0, StripFit.Count(favourites, room, open: 100, button: 30));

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

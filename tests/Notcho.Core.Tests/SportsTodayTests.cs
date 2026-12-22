using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>
/// Your teams on Today: what's on goes along the top, today's and tomorrow's games in the day, and each team's last result
/// of the past few days over the headlines. Monday 21 December 2026 throughout, by the local clock.
/// </summary>
public sealed class SportsTodayTests
{
    static readonly DateOnly Today = new(2026, 12, 21);
    static readonly SportsTeam Leafs = Team("TOR");
    static readonly SportsTeam Habs = Team("MTL");
    static readonly SportsTeam Bruins = Team("BOS");
    static readonly SportsTeam Oilers = Team("EDM");
    static readonly IReadOnlySet<string> Mine = new HashSet<string> { Leafs.Key, Oilers.Key };

    static SportsTeam Team(string id) => new("hockey/nhl", id, id, id, id, null, null);

    /// <summary>A game starting at a local time, so the tests mean the same in any time zone.</summary>
    static SportsGame Game(string id, SportsTeam away, SportsTeam home, DateTime localStart, GameState state)
        => new("hockey/nhl", id, localStart.ToUniversalTime(), state, "", new GameSide(away, "2", false, null, []), new GameSide(home, "3", true, null, []), null, null, null);

    static SportsTodayPlace? PlaceOf(IReadOnlyList<(SportsGame Game, SportsTodayPlace Place)> placed, string id)
        => placed.Where(x => x.Game.Id == id).Select(x => (SportsTodayPlace?)x.Place).SingleOrDefault();

    [Fact]
    public void TodaysAndTomorrowsGamesGoInTheDayAndOneOnNowAlongTheTop()
    {
        var placed = SportsToday.Arrange(
        [
            Game("tonight", Leafs, Habs, new DateTime(2026, 12, 21, 19, 0, 0), GameState.Scheduled),
            Game("now", Oilers, Bruins, new DateTime(2026, 12, 21, 13, 0, 0), GameState.Live),
            Game("tomorrow", Habs, Leafs, new DateTime(2026, 12, 22, 19, 30, 0), GameState.Scheduled),
            Game("later", Leafs, Bruins, new DateTime(2026, 12, 23, 19, 0, 0), GameState.Scheduled)
        ], Mine, Today);

        Assert.Equal(SportsTodayPlace.Game, PlaceOf(placed, "tonight"));
        Assert.Equal(SportsTodayPlace.Live, PlaceOf(placed, "now"));
        Assert.Equal(SportsTodayPlace.Game, PlaceOf(placed, "tomorrow"));
        Assert.Null(PlaceOf(placed, "later"));
    }

    [Fact]
    public void OnlyEachTeamsLastResultOfThePastFewDaysShows()
    {
        var placed = SportsToday.Arrange(
        [
            Game("saturday", Leafs, Habs, new DateTime(2026, 12, 19, 19, 0, 0), GameState.Final),
            Game("sunday", Bruins, Leafs, new DateTime(2026, 12, 20, 15, 0, 0), GameState.Final),
            Game("oilers", Oilers, Habs, new DateTime(2026, 12, 18, 21, 0, 0), GameState.Final),
            Game("old", Oilers, Bruins, new DateTime(2026, 12, 14, 19, 0, 0), GameState.Final),
            Game("notours", Habs, Bruins, new DateTime(2026, 12, 20, 19, 0, 0), GameState.Final)
        ], Mine, Today);

        Assert.Equal(SportsTodayPlace.Result, PlaceOf(placed, "sunday"));
        Assert.Equal(SportsTodayPlace.Result, PlaceOf(placed, "oilers"));
        Assert.Null(PlaceOf(placed, "saturday"));
        Assert.Null(PlaceOf(placed, "old"));
        Assert.Null(PlaceOf(placed, "notours"));
        // The newest first.
        Assert.Equal(["sunday", "oilers"], placed.Select(x => x.Game.Id));
    }

    [Fact]
    public void TwoOfYourTeamsPlayingEachOtherIsOneGame()
    {
        var game = Game("derby", Leafs, Oilers, new DateTime(2026, 12, 21, 19, 0, 0), GameState.Scheduled);

        var placed = SportsToday.Arrange([game, game], Mine, Today);

        Assert.Single(placed);
    }
}

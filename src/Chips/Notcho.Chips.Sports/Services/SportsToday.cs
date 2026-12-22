using System.Globalization;
using Notcho.Chips;
using Notcho.Views;

namespace Notcho.Services;

/// <summary>Where one of your teams' games goes on Today.</summary>
public enum SportsTodayPlace
{
    /// <summary>On now: along the top, with the score.</summary>
    Live,

    /// <summary>Today or tomorrow, not on now: in the day at its start, with the score once it's over.</summary>
    Game,

    /// <summary>The last result of the past few days: over the headlines.</summary>
    Result
}

/// <summary>
/// Your teams' games for Today: one on now along the top with its score, today's and tomorrow's in the day at their start,
/// and each team's last result of the past few days over the headlines. Read from the teams' schedules (the Sports tab's
/// own), fetched as Today refreshes; a click opens Sports.
/// </summary>
/// <remarks>Registered by <c>chip.Today</c> alone: a <c>[Singleton]</c> as well would offer it twice.</remarks>
public sealed class SportsToday(SportsService sports, Notcho.Services.SportsTodayLocalized l) : ITodaySource
{
    /// <summary>How many days back a result is still worth a line: a weekend's games on the Monday and Tuesday.</summary>
    public const int ResultDays = 3;

    const string Symbol = "sportscourt.fill";

    public string Id => "sports";

    /// <summary>After what's running (a timer, 40), before the news (60).</summary>
    public int Order => 50;

    public bool IsAvailable => sports.Favourites.Count > 0;

    public event EventHandler? Changed
    {
        add => sports.Changed += value;
        remove => sports.Changed -= value;
    }

    public IEnumerable<TodayEntry> Entries(DateOnly today, DateTime now)
    {
        var mine = sports.Favourites.Select(t => t.Key).ToHashSet();
        return Arrange(sports.FavouriteGames(), mine, today).Select(x => this.Entry(x.Game, x.Place, mine, today));
    }

    public Task RefreshAsync(CancellationToken ct) => sports.RefreshFavouritesAsync();

    /// <summary>
    /// Which of your teams' games show and where: each one on now; today's and tomorrow's (by the local clock); and of the
    /// games over in the <see cref="ResultDays"/> days before today, each team's last.
    /// </summary>
    public static IReadOnlyList<(SportsGame Game, SportsTodayPlace Place)> Arrange(IEnumerable<SportsGame> games, IReadOnlySet<string> favourites, DateOnly today)
    {
        var all = games.Where(g => favourites.Any(g.Involves)).DistinctBy(g => (g.League, g.Id)).ToList();
        var placed = new List<(SportsGame, SportsTodayPlace)>();
        placed.AddRange(all.Where(g => g.State == GameState.Live).Select(g => (g, SportsTodayPlace.Live)));
        placed.AddRange(all
            .Where(g => g.State != GameState.Live && Day(g) >= today && Day(g) <= today.AddDays(1))
            .Select(g => (g, SportsTodayPlace.Game)));

        var lately = all
            .Where(g => g.State == GameState.Final && Day(g) < today && Day(g) >= today.AddDays(-ResultDays))
            .ToList();
        var results = favourites
            .Select(team => lately.Where(g => g.Involves(team)).MaxBy(g => g.StartUtc))
            .OfType<SportsGame>()
            .DistinctBy(g => (g.League, g.Id))
            .OrderByDescending(g => g.StartUtc)
            .Select(g => (g, SportsTodayPlace.Result));
        placed.AddRange(results);
        return placed;
    }

    /// <summary>The day a game is on, by the local clock.</summary>
    static DateOnly Day(SportsGame game) => DateOnly.FromDateTime(game.StartUtc.ToLocalTime());

    TodayEntry Entry(SportsGame game, SportsTodayPlace place, IReadOnlySet<string> mine, DateOnly today)
    {
        var league = SportsLeague.Find(game.League);
        var soccer = league?.IsSoccer == true;
        var played = game.State is GameState.Live or GameState.Final;
        var title = played ? Score(game, soccer) : this.Matchup(game, soccer);
        var start = game.StartUtc.ToLocalTime();
        var details = new List<string?>();

        switch (place)
        {
            case SportsTodayPlace.Live:
                details.Add(l.Live);
                details.Add(game.Status);
                break;
            case SportsTodayPlace.Result:
                details.Add(this.Outcome(game, mine));
                details.Add(game.Status);
                details.Add(Day(game) == today.AddDays(-1) ? l.Yesterday : start.ToString("ddd", CultureInfo.CurrentCulture));
                break;
            default:
                details.Add(game.State == GameState.Final ? this.Outcome(game, mine) : null);
                // Before it starts, the time is beside it already; TBD, postponed and finals are said.
                details.Add(game.Status);
                details.Add(game.State == GameState.Scheduled ? game.Broadcast : null);
                break;
        }
        details.Add(league?.Short);

        var tint = mine.Contains(game.Home.Team.Key) ? SportsTab.TeamColor(game.Home.Team) : SportsTab.TeamColor(game.Away.Team);
        var kind = place switch
        {
            SportsTodayPlace.Live => TodayKind.Running,
            SportsTodayPlace.Result => TodayKind.Headline,
            _ => TodayKind.Event
        };
        // A time ESPN hasn't set yet is said as TBD in the detail, and the game shows as all day.
        var timed = place == SportsTodayPlace.Game && !(game.State == GameState.Scheduled && game.Status.Length > 0);
        return new TodayEntry($"sports:{game.League}:{game.Id}", kind, title, place == SportsTodayPlace.Game ? Day(game) : today, Symbol, tint)
        {
            Start = timed ? start : null,
            Detail = String.Join(" · ", details.Where(d => !String.IsNullOrWhiteSpace(d))),
            Tab = "Sports"
        };
    }

    /// <summary>Before it starts: away at home, or for football the home side first, as it's said there.</summary>
    string Matchup(SportsGame game, bool soccer)
        => soccer
            ? $"{game.Home.Team.ShortName} {l.Versus} {game.Away.Team.ShortName}"
            : $"{game.Away.Team.ShortName} @ {game.Home.Team.ShortName}";

    /// <summary>The score, in the same order as the matchup.</summary>
    static string Score(SportsGame game, bool soccer)
        => soccer
            ? $"{game.Home.Team.ShortName} {game.Home.Score ?? "0"} – {game.Away.Score ?? "0"} {game.Away.Team.ShortName}"
            : $"{game.Away.Team.ShortName} {game.Away.Score ?? "0"} – {game.Home.Score ?? "0"} {game.Home.Team.ShortName}";

    /// <summary>A win, loss or draw for your team; nothing when both sides are yours.</summary>
    string? Outcome(SportsGame game, IReadOnlySet<string> mine)
    {
        var home = mine.Contains(game.Home.Team.Key);
        var away = mine.Contains(game.Away.Team.Key);
        if (home == away)
            return null;
        var ours = home ? game.Home : game.Away;
        var theirs = home ? game.Away : game.Home;
        if (ours.Winner)
            return l.Win;
        if (theirs.Winner)
            return l.Loss;
        return ours.ScoreValue == theirs.ScoreValue ? l.Draw : ours.ScoreValue > theirs.ScoreValue ? l.Win : l.Loss;
    }
}

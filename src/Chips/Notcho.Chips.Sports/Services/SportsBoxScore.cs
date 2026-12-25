using System.Text.Json;

namespace Notcho.Services;

/// <summary>
/// Reads each side's player tables out of ESPN's game summary: <c>boxscore.players</c> for most sports, the
/// <c>rosters</c> for soccer, whose box score has no players. Only the figures worth a column in the panel are
/// kept, per sport, so a hockey table isn't twenty-one columns wide.
/// </summary>
public static class SportsBoxScore
{
    /// <summary>The most columns a table gets: past this the figures are too narrow to read beside a name.</summary>
    public const int MostColumns = 10;

    /// <summary>
    /// The figures each table shows, in order, by ESPN's keys: by "sport/table" first, then by sport. A table
    /// with fewer than three of them (ESPN renamed things, a college feed with other keys) takes its first
    /// <see cref="MostColumns"/> instead; football's tables are short enough to show whole.
    /// </summary>
    static readonly IReadOnlyDictionary<string, string[]> Wanted = new Dictionary<string, string[]>
    {
        ["basketball"] = ["minutes", "points", "fieldGoalsMade-fieldGoalsAttempted", "threePointFieldGoalsMade-threePointFieldGoalsAttempted", "freeThrowsMade-freeThrowsAttempted", "rebounds", "assists", "steals", "blocks", "turnovers"],
        ["hockey/goalies"] = ["shotsAgainst", "goalsAgainst", "saves", "savePct", "timeOnIce"],
        ["hockey"] = ["goals", "assists", "plusMinus", "shotsTotal", "hits", "blockedShots", "penaltyMinutes", "faceoffPercent", "timeOnIce"],
        ["baseball/batting"] = ["hits-atBats", "runs", "RBIs", "homeRuns", "walks", "strikeouts", "avg"],
        ["baseball/pitching"] = ["fullInnings.partInnings", "hits", "runs", "earnedRuns", "walks", "strikeouts", "homeRuns", "pitches", "ERA"],
        ["soccer/goalkeepers"] = ["saves", "shotsFaced", "goalsConceded", "goalAssists", "yellowCards", "redCards"],
        ["soccer"] = ["totalGoals", "goalAssists", "totalShots", "shotsOnTarget", "foulsCommitted", "foulsSuffered", "offsides", "yellowCards", "redCards"]
    };

    /// <summary>Each side's tables, by the teams' ESPN ids; a side ESPN has nothing for is empty.</summary>
    public static (IReadOnlyList<PlayerGroup> Away, IReadOnlyList<PlayerGroup> Home) Read(JsonElement root, string sport, string awayId, string homeId)
    {
        var bySide = new Dictionary<string, IReadOnlyList<PlayerGroup>>();
        foreach (var team in Array(Obj(root, "boxscore"), "players"))
            bySide[Str(Obj(team, "team"), "id") ?? ""] = Groups(team, sport);

        // Soccer's box score has team figures only; its players are in the line-ups.
        if (bySide.Values.All(g => g.Count == 0))
        {
            foreach (var roster in Array(root, "rosters"))
                bySide[Str(Obj(roster, "team"), "id") ?? ""] = RosterGroups(roster, sport);
        }

        return (bySide.GetValueOrDefault(awayId) ?? [], bySide.GetValueOrDefault(homeId) ?? []);
    }

    static IReadOnlyList<PlayerGroup> Groups(JsonElement team, string sport)
    {
        var groups = new List<PlayerGroup>();
        foreach (var stats in Array(team, "statistics"))
        {
            var kind = Str(stats, "name") ?? Str(stats, "type") ?? "";
            var keys = Strings(stats, "keys");
            var labels = Strings(stats, "labels");
            var picked = Pick(sport, kind, keys);
            var totals = Strings(stats, "totals");

            IReadOnlyList<string> Columns(IReadOnlyList<string> values) => picked.Select(i => i < values.Count ? values[i] : "").ToList();

            var players = Array(stats, "athletes")
                .Where(a => Obj(a, "athlete").ValueKind == JsonValueKind.Object && !Bool(Obj(a, "athlete"), "scratched"))
                .Select(a => (Starter: Bool(a, "starter"), Line: new PlayerLine(
                    Name(Obj(a, "athlete")),
                    Str(Obj(a, "position"), "abbreviation") ?? Str(Obj(Obj(a, "athlete"), "position"), "abbreviation"),
                    Columns(Strings(a, "stats")),
                    Bool(a, "didNotPlay"))))
                .ToList();
            if (players.Count == 0)
                continue;

            var labelled = Columns(labels);
            var summed = totals.Count > 0 ? Columns(totals) : [];
            // Basketball's one table is two: who started, then the bench, with whoever didn't play at its end.
            if (sport == "basketball" && players.Any(p => p.Starter))
            {
                groups.Add(new PlayerGroup("starters", labelled, players.Where(p => p.Starter).Select(p => p.Line).ToList(), []));
                var bench = players.Where(p => !p.Starter).Select(p => p.Line).OrderBy(p => p.DidNotPlay).ToList();
                if (bench.Count > 0)
                    groups.Add(new PlayerGroup("bench", labelled, bench, summed));
                else
                    groups[^1] = groups[^1] with { Totals = summed };
            }
            else
            {
                groups.Add(new PlayerGroup(kind, labelled, players.Select(p => p.Line).ToList(), summed));
            }
        }
        return groups;
    }

    /// <summary>A soccer side's line-up: who was on the pitch (the starters, then who came on), the keepers apart.</summary>
    static IReadOnlyList<PlayerGroup> RosterGroups(JsonElement roster, string sport)
    {
        var played = Array(roster, "roster")
            .Where(p => Bool(p, "starter") || Bool(p, "subbedIn"))
            .Select(p => (
                Keeper: Str(Obj(p, "position"), "abbreviation") == "G",
                Name: Name(Obj(p, "athlete")),
                Position: Str(Obj(p, "position"), "abbreviation"),
                Stats: Array(p, "stats").Where(s => Str(s, "name") != null).GroupBy(s => Str(s, "name")!).ToDictionary(g => g.Key, g => g.First())))
            .ToList();

        var groups = new List<PlayerGroup>();
        foreach (var (kind, keeper) in new[] { ("outfield", false), ("goalkeepers", true) })
        {
            var players = played.Where(p => p.Keeper == keeper).ToList();
            if (players.Count == 0)
                continue;
            // The columns any of them has a figure for, in the wanted order.
            var names = (Wanted.GetValueOrDefault($"{sport}/{kind}") ?? Wanted.GetValueOrDefault(sport) ?? [])
                .Where(n => players.Any(p => p.Stats.ContainsKey(n)))
                .Take(MostColumns)
                .ToList();
            var labels = names.Select(n => players.Select(p => p.Stats.GetValueOrDefault(n)).First(s => s.ValueKind == JsonValueKind.Object))
                .Select(s => Str(s, "abbreviation") ?? Str(s, "shortDisplayName") ?? "")
                .ToList();
            var lines = players.Select(p => new PlayerLine(
                p.Name,
                p.Position,
                names.Select(n => p.Stats.TryGetValue(n, out var s) ? Str(s, "displayValue") ?? "" : "").ToList())).ToList();
            groups.Add(new PlayerGroup(kind, labels, lines, []));
        }
        return groups;
    }

    /// <summary>The indexes of a table's columns worth showing, in the order they're shown.</summary>
    static IReadOnlyList<int> Pick(string sport, string kind, List<string> keys)
    {
        var wanted = Wanted.GetValueOrDefault($"{sport}/{kind}") ?? Wanted.GetValueOrDefault(sport);
        var picked = (wanted ?? []).Select(w => keys.IndexOf(w)).Where(i => i >= 0).Take(MostColumns).ToList();
        return picked.Count >= 3 ? picked : Enumerable.Range(0, Math.Min(keys.Count, MostColumns)).ToList();
    }

    /// <summary>"A. Davis" where ESPN has a short name; football's players have only the whole one.</summary>
    static string Name(JsonElement athlete) => Str(athlete, "shortName") ?? Str(athlete, "displayName") ?? "";

    static List<string> Strings(JsonElement e, string name)
        => Array(e, name).Select(v => v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.ToString()).ToList();

    static bool Bool(JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    static IEnumerable<JsonElement> Array(JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var a) && a.ValueKind == JsonValueKind.Array ? a.EnumerateArray() : [];

    static string? Str(JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    static JsonElement Obj(JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object ? v : default;
}

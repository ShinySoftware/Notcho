using System.Text.Json;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>
/// Each side's player tables from ESPN's game summary, in the shapes it sends: one basketball table split into
/// starters and bench, hockey's twenty-one columns cut to the ones that fit, and soccer's players from the line-ups.
/// </summary>
public sealed class SportsBoxScoreTests
{
    static (IReadOnlyList<PlayerGroup> Away, IReadOnlyList<PlayerGroup> Home) Read(string json, string sport)
    {
        using var doc = JsonDocument.Parse(json);
        return SportsBoxScore.Read(doc.RootElement, sport, "1", "2");
    }

    [Fact]
    public void BasketballIsStartersThenTheBenchWithWhoeverDidNotPlayLastAndTheTotalsUnderIt()
    {
        const string json = """
        {"boxscore":{"players":[
          {"team":{"id":"2"},"statistics":[{
            "keys":["minutes","points","fieldGoalsMade-fieldGoalsAttempted","plusMinus","rebounds"],
            "labels":["MIN","PTS","FG","+/-","REB"],
            "totals":["","102","34-76","","41"],
            "athletes":[
              {"athlete":{"shortName":"A. Davis","position":{"abbreviation":"F"}},"starter":true,"didNotPlay":false,"stats":["35","23","8-15","-5","9"]},
              {"athlete":{"shortName":"B. Sits"},"starter":false,"didNotPlay":true,"stats":[]},
              {"athlete":{"shortName":"C. Bench"},"starter":false,"didNotPlay":false,"stats":["12","4","2-5","+3","1"]}
            ]}]}
        ]}}
        """;

        var (away, home) = Read(json, "basketball");

        Assert.Empty(away);
        Assert.Equal(["starters", "bench"], home.Select(g => g.Kind));
        // The wanted columns in the wanted order; +/- isn't one.
        Assert.Equal(["MIN", "PTS", "FG", "REB"], home[0].Columns);
        Assert.Equal(["35", "23", "8-15", "9"], home[0].Players[0].Stats);
        Assert.Equal("F", home[0].Players[0].Position);
        Assert.Empty(home[0].Totals);
        Assert.Equal(["C. Bench", "B. Sits"], home[1].Players.Select(p => p.Name));
        Assert.True(home[1].Players[1].DidNotPlay);
        Assert.Equal(["", "102", "34-76", "41"], home[1].Totals);
    }

    [Fact]
    public void HockeyKeepsTheColumnsThatFitLeavesOutTheScratchedAndAnEmptyGroup()
    {
        var keys = "blockedShots,hits,takeaways,plusMinus,timeOnIce,powerPlayTimeOnIce,shortHandedTimeOnIce,evenStrengthTimeOnIce,shifts,goals,ytdGoals,assists,shotsTotal,shotsMissed,shootoutGoals,faceoffsWon,faceoffsLost,faceoffPercent,giveaways,penalties,penaltyMinutes".Split(',');
        var keyList = String.Join(",", keys.Select(k => $"\"{k}\""));
        var stats = String.Join(",", keys.Select((_, i) => $"\"{i}\""));
        var json = $$$"""
        {"boxscore":{"players":[
          {"team":{"id":"1"},"statistics":[
            {"name":"forwards","keys":[{{{keyList}}}],"labels":[{{{keyList}}}],"athletes":[
              {"athlete":{"shortName":"M. Amadio","position":{"abbreviation":"RW"}},"stats":[{{{stats}}}]},
              {"athlete":{"shortName":"S. Cratched","scratched":true},"stats":[{{{stats}}}]}
            ]},
            {"name":"skaters","keys":[{{{keyList}}}],"labels":[{{{keyList}}}],"athletes":[]},
            {"name":"goalies","keys":["goalsAgainst","shotsAgainst","saves","savePct","timeOnIce","penaltyMinutes"],"labels":["GA","SA","SV","SV%","TOI","PIM"],"athletes":[
              {"athlete":{"shortName":"L. Ullmark"},"stats":["2","30","28",".933","59:53","0"]}
            ]}
          ]}
        ]}}
        """;

        var (away, _) = Read(json, "hockey");

        Assert.Equal(["forwards", "goalies"], away.Select(g => g.Kind));
        var forwards = away[0];
        Assert.Single(forwards.Players);
        Assert.True(forwards.Columns.Count <= SportsBoxScore.MostColumns);
        // Goals, assists, +/-, shots: by their place in ESPN's list.
        Assert.Equal(["9", "11", "3", "12"], forwards.Players[0].Stats.Take(4));
        Assert.Equal(["SA", "GA", "SV", "SV%", "TOI"], away[1].Columns);
        Assert.Equal(["30", "2", "28", ".933", "59:53"], away[1].Players[0].Stats);
    }

    [Fact]
    public void SoccerComesFromTheLineUpsWhoPlayedOnlyKeepersApart()
    {
        const string json = """
        {"boxscore":{"teams":[]},"rosters":[
          {"team":{"id":"1"},"roster":[
            {"starter":true,"subbedIn":false,"position":{"abbreviation":"G"},"athlete":{"shortName":"K. Eeper"},"stats":[{"name":"saves","abbreviation":"SV","displayValue":"4"},{"name":"goalsConceded","abbreviation":"GA","displayValue":"1"}]},
            {"starter":true,"subbedIn":false,"position":{"abbreviation":"F"},"athlete":{"shortName":"S. Triker"},"stats":[{"name":"totalGoals","abbreviation":"G","displayValue":"2"},{"name":"totalShots","abbreviation":"SHOT","displayValue":"5"}]},
            {"starter":false,"subbedIn":true,"position":{"abbreviation":"M"},"athlete":{"shortName":"S. Ub"},"stats":[{"name":"totalGoals","abbreviation":"G","displayValue":"0"}]},
            {"starter":false,"subbedIn":false,"position":{"abbreviation":"D"},"athlete":{"shortName":"U. Nused"},"stats":[]}
          ]}
        ]}
        """;

        var (away, home) = Read(json, "soccer");

        Assert.Empty(home);
        Assert.Equal(["outfield", "goalkeepers"], away.Select(g => g.Kind));
        Assert.Equal(["S. Triker", "S. Ub"], away[0].Players.Select(p => p.Name));
        Assert.Equal(["G", "SHOT"], away[0].Columns);
        Assert.Equal(["0", ""], away[0].Players[1].Stats);
        Assert.Equal(["SV", "GA"], away[1].Columns);
    }
}

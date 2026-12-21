using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>
/// Tidy's automatic cleans: a job survives being stored, is due only when on, with rows, and its time has come; the
/// computer is idle only by every measure that can be read and never on its battery; and a clean is shown without
/// measuring again.
/// </summary>
public sealed class TidyJobTests
{
    static readonly DateTimeOffset Now = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void AJobSurvivesBeingStored()
    {
        var job = new TidyJob("a1b2c3d4", ["projects-dotnet", "temp"], TidyEvery.Week, true, Now.AddDays(-2), 123_456_789);

        var back = TidyJob.Parse(job.ToLine());

        Assert.NotNull(back);
        Assert.Equal(job.Id, back.Id);
        Assert.Equal(job.Rows, back.Rows);
        Assert.Equal(job.Every, back.Every);
        Assert.True(back.On);
        Assert.Equal(job.LastRun, back.LastRun);
        Assert.Equal(job.LastFreed, back.LastFreed);
    }

    [Fact]
    public void AJobNeverRunStoresNoTime()
    {
        var back = TidyJob.Parse(new TidyJob("x", ["temp"], TidyEvery.Day, false).ToLine());

        Assert.NotNull(back);
        Assert.Null(back.LastRun);
        Assert.False(back.On);
    }

    [Theory]
    [InlineData("")]
    [InlineData("only|two")]
    [InlineData("id|Fortnight|1|temp")]
    [InlineData("|Week|1|temp")]
    public void ALineThatIsntAJobIsDropped(string line) => Assert.Null(TidyJob.Parse(line));

    [Fact]
    public void AJobIsDueOnceItsTimeHasCome()
    {
        var weekly = new TidyJob("w", ["temp"], TidyEvery.Week, true, Now.AddDays(-6));

        Assert.False(weekly.IsDue(Now));
        Assert.True(weekly.IsDue(Now.AddDays(1)));
        Assert.True((weekly with { LastRun = null }).IsDue(Now));
    }

    [Fact]
    public void AJobOffOrWithNothingToCleanIsNeverDue()
    {
        var job = new TidyJob("j", ["temp"], TidyEvery.Day, true);

        Assert.False((job with { On = false }).IsDue(Now));
        Assert.False((job with { Rows = [] }).IsDue(Now));
    }

    [Fact]
    public void IdleIsQuietInputAndAQuietProcessorOnPower()
    {
        var plugged = new BatteryReading(50, true, true);

        Assert.True(TidyIdle.IsIdle(TimeSpan.FromMinutes(15), 5, plugged));
        Assert.True(TidyIdle.IsIdle(TimeSpan.FromMinutes(15), 5, null));
        Assert.False(TidyIdle.IsIdle(TimeSpan.FromMinutes(2), 5, plugged));
        Assert.False(TidyIdle.IsIdle(TimeSpan.FromMinutes(15), 80, plugged));
    }

    [Fact]
    public void NeverIdleOnTheBattery()
        => Assert.False(TidyIdle.IsIdle(TimeSpan.FromHours(1), 1, new BatteryReading(90, false, false)));

    [Fact]
    public void WhatCantBeReadIsLeftToTheRest()
    {
        Assert.True(TidyIdle.IsIdle(null, 5, null));
        Assert.False(TidyIdle.IsIdle(null, 60, null));
        Assert.True(TidyIdle.IsIdle(TimeSpan.FromMinutes(20), null, null));
        Assert.False(TidyIdle.IsIdle(null, null, null));
    }

    [Fact]
    public void ARunSurvivesBeingStored()
    {
        var run = new TidyRun(Now, true, true, 3, [new("projects-dotnet", 5_000_000_000, 1234), new("temp", 10, 2), new("trash", 0)]);

        var back = TidyRun.Parse(run.ToLine());

        Assert.NotNull(back);
        Assert.Equal(run.At, back.At);
        Assert.True(back.ByItself);
        Assert.True(back.Stopped);
        Assert.Equal(3, back.Failed);
        Assert.Equal(run.Rows, back.Rows);
        Assert.Equal(5_000_000_010, back.Bytes);
        Assert.Equal(1236, back.Files);
        Assert.True(back.EmptiedTrash);
    }

    [Fact]
    public void ARunFromBeforeFilesWereCountedKeepsItsSizes()
    {
        var back = TidyRun.Parse("1765800000|0|0|0|projects-dotnet:500,temp:20");

        Assert.NotNull(back);
        Assert.Equal([new("projects-dotnet", 500), new("temp", 20)], back.Rows);
        Assert.Equal(0, back.Files);
    }

    [Fact]
    public void ARunThatFreedNothingIsStillKept()
    {
        var back = TidyRun.Parse(new TidyRun(Now, true, false, 0, []).ToLine());

        Assert.NotNull(back);
        Assert.Empty(back.Rows);
        Assert.Equal(0, back.Bytes);
    }

    [Theory]
    [InlineData("")]
    [InlineData("soon|1|0|0|temp:5")]
    [InlineData("1765800000|1|0")]
    [InlineData("99999999999999999|1|0|0|temp:5")]
    public void ALineThatIsntARunIsDropped(string line) => Assert.Null(TidyRun.Parse(line));

    [Fact]
    public void TheHistoryIsNewestFirstAndDropsTheOldest()
    {
        IReadOnlyList<TidyRun> history = [];
        for (var i = 0; i < TidyRun.MostKept + 5; i++)
            history = TidyRun.Add(history, new TidyRun(Now.AddDays(i), false, false, 0, [new("temp", i)]));

        Assert.Equal(TidyRun.MostKept, history.Count);
        Assert.Equal(Now.AddDays(TidyRun.MostKept + 4), history[0].At);
        Assert.Equal(Now.AddDays(5), history[^1].At);
    }

    [Fact]
    public void ACleanIsShownWithoutMeasuringAgain()
    {
        var old = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var cleanedProject = new BuildOutput("projects-dotnet", "/code/a", ["/code/a/bin", "/code/a/obj"], 100, old);
        var keptProject = new BuildOutput("projects-node", "/code/b", ["/code/b/node_modules"], 200, old);
        var temp = new ItemUse(new TidyItem("temp", TidyGroup.System, ["/tmp"]), ["/tmp/x"], 300, false);
        var logs = new ItemUse(new TidyItem("logs", TidyGroup.System, ["/logs"]), ["/logs/y"], 400, false);
        var scan = new TidyScan([cleanedProject, keptProject], [temp, logs], Now);
        TidyRow[] cleaned =
        [
            new("projects-dotnet", TidyGroup.Projects, ["/code/a/bin", "/code/a/obj"], 100, Projects: 1),
            new("temp", TidyGroup.System, ["/tmp/x"], 300)
        ];

        var after = TidyService.Forget(scan, cleaned);

        Assert.Equal("/code/b", Assert.Single(after.Projects).Project);
        Assert.Equal(0, after.Items.Single(u => u.Item.Id == "temp").Bytes);
        Assert.Empty(after.Items.Single(u => u.Item.Id == "temp").Targets);
        Assert.Equal(400, after.Items.Single(u => u.Item.Id == "logs").Bytes);
        Assert.Equal(Now, after.At);
    }
}

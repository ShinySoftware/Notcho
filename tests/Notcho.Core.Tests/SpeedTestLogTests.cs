using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>The System tab's speed test history as it's stored, and its uptime in the two units worth saying.</summary>
public sealed class SpeedTestLogTests
{
    static readonly DateTimeOffset Start = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    static SpeedTestResult Test(int day, double down = 400) => new(down, 180, 30, 4, Start.AddDays(day));

    [Fact]
    public void BeforeThereWasAHistoryTheLastTestStartsIt()
    {
        Assert.Empty(SpeedTestLog.Read(null, null));
        Assert.Equal([Test(0)], SpeedTestLog.Read(null, Test(0)));
        Assert.Equal([Test(0)], SpeedTestLog.Read([], Test(0)));

        var stored = SpeedTestLog.Add(null, Test(0), Test(1));

        Assert.Equal([Test(0), Test(1)], SpeedTestLog.Read(stored, Test(1)));
    }

    [Fact]
    public void TheNewestAreKeptOldestFirst()
    {
        var stored = Enumerable.Range(0, SpeedTestLog.Keep + 5).Aggregate((string[]?)[], (list, day) => SpeedTestLog.Add(list, null, Test(day)));

        var kept = SpeedTestLog.Read(stored, null);

        Assert.Equal(SpeedTestLog.Keep, kept.Count);
        Assert.Equal(Test(5).When, kept[0].When);
        Assert.Equal(Test(SpeedTestLog.Keep + 4).When, kept[^1].When);
    }

    [Fact]
    public void AnUnreadableEntryIsLeftOut()
        => Assert.Equal([Test(2)], SpeedTestLog.Read(["nonsense", Test(2).Serialize(), "9|1|2|3|4|5"], null));

    [Theory]
    [InlineData(0, 0, 4, "4 min")]
    [InlineData(0, 5, 12, "5 h 12 min")]
    [InlineData(3, 4, 59, "3 d 4 h")]
    [InlineData(41, 0, 0, "41 d 0 h")]
    public void UptimeIsSaidInItsTwoBiggestUnits(int days, int hours, int minutes, string said)
    {
        var boot = Start;
        var up = Uptime.Since(boot, boot + new TimeSpan(days, hours, minutes, 30));

        Assert.Equal(said, up.Say((d, h) => $"{d} d {h} h", (h, m) => $"{h} h {m} min", m => $"{m} min"));
    }

    [Fact]
    public void AClockPutBackIsNoUptime() => Assert.Equal(new Uptime(0, 0, 0), Uptime.Since(Start, Start.AddHours(-2)));
}

using System.Globalization;
using Notcho.Chips;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>
/// Today: when a typed task is due, how it's said, where each thing goes on the day, and birthdays. Monday 21 December
/// 2026, twenty past two in the afternoon, throughout.
/// </summary>
public sealed class TodayTests
{
    static readonly DateTime Now = new(2026, 12, 21, 14, 20, 0);
    static readonly DateOnly Today = DateOnly.FromDateTime(Now);

    [Theory]
    [InlineData("Call Sam tomorrow 3pm", "Call Sam", "2026-12-22", "15:00")]
    [InlineData("Call Sam at 3:30 pm tomorrow", "Call Sam", "2026-12-22", "15:30")]
    [InlineData("Pay rent on Friday", "Pay rent", "2026-12-25", null)]
    [InlineData("Standup Monday 9am", "Standup", "2026-12-28", "09:00")]
    [InlineData("Send the deck today", "Send the deck", "2026-12-21", null)]
    [InlineData("Ship it at 17:00", "Ship it", "2026-12-21", "17:00")]
    [InlineData("Ship it at 9am", "Ship it", "2026-12-22", "09:00")]
    [InlineData("Lunch with Ana noon", "Lunch with Ana", "2026-12-22", "12:00")]
    [InlineData("Rappeler Paul demain à 15h", "Rappeler Paul", "2026-12-22", "15:00")]
    [InlineData("Payer le loyer vendredi", "Payer le loyer", "2026-12-25", null)]
    [InlineData("Llamar a Ana mañana a las 15:00", "Llamar a Ana", "2026-12-22", "15:00")]
    [InlineData("Reunión el lunes 10h30", "Reunión", "2026-12-28", "10:30")]
    public void ADayOrTimeAtTheEndSaysWhenItsDue(string typed, string text, string due, string? at)
    {
        var read = TaskDue.Read(typed, Now);

        Assert.Equal(text, read.Text);
        Assert.Equal(DateOnly.Parse(due, CultureInfo.InvariantCulture), read.Due);
        Assert.Equal(at == null ? null : TimeOnly.Parse(at, CultureInfo.InvariantCulture), read.At);
    }

    [Theory]
    [InlineData("Call Sam")]
    [InlineData("Book Friday's table for six")]
    [InlineData("Buy milk on the way")]
    [InlineData("tomorrow")]
    [InlineData("Read chapter 12")]
    [InlineData("Fix the 25h bug")]
    public void WordsThatOnlyMentionADayStay(string typed)
    {
        var read = TaskDue.Read(typed, Now);

        Assert.Equal(typed, read.Text);
        Assert.Null(read.Due);
        Assert.Null(read.At);
    }

    [Fact]
    public void WhenItsDueIsSaidShort()
    {
        var us = new CultureInfo("en-US");
        string Say(DateOnly due, TimeOnly? at = null) => TaskDue.Say(due, at, Today, us, "Today", "Tomorrow", "Yesterday");

        Assert.Equal("Today", Say(Today));
        // The time as the system's own data writes it: a narrow space before PM on a Mac and Linux, a plain one on Windows.
        Assert.Equal("Tomorrow " + new TimeOnly(15, 0).ToString("t", us), Say(Today.AddDays(1), new TimeOnly(15, 0)));
        Assert.Equal("Yesterday", Say(Today.AddDays(-1)));
        Assert.Equal("Fri", Say(Today.AddDays(4)));
        Assert.Equal("Jan 4", Say(Today.AddDays(14)));
    }

    [Theory]
    [InlineData(-1, null, true)]
    [InlineData(0, null, false)]
    [InlineData(0, "14:00", true)]
    [InlineData(0, "15:00", false)]
    [InlineData(1, null, false)]
    public void ATaskIsOverdueOnceItsDayOrTimeHasGone(int days, string? at, bool overdue)
        => Assert.Equal(overdue, TaskDue.IsOverdue(Today.AddDays(days), at == null ? null : TimeOnly.Parse(at, CultureInfo.InvariantCulture), Now));

    static TodayEntry Entry(string key, TodayKind kind, int day = 0, int? hour = null)
        => new(key, kind, key, Today.AddDays(day), "circle", Colors.Blue) { Start = hour is { } h ? Today.AddDays(day).ToDateTime(new TimeOnly(h, 0)) : null };

    [Fact]
    public void EachThingGoesWhereItBelongs()
    {
        (int, TodayEntry)[] offered =
        [
            (10, Entry("standup", TodayKind.Event, hour: 9)),
            (10, Entry("review", TodayKind.Event, hour: 16)),
            (10, Entry("offsite", TodayKind.Event)),
            (20, Entry("call at 16", TodayKind.Task, hour: 16)),
            (20, Entry("rent", TodayKind.Task)),
            (20, Entry("taxes", TodayKind.Task, day: -3)),
            (30, Entry("sam's birthday", TodayKind.Birthday)),
            (10, Entry("dentist", TodayKind.Event, day: 1, hour: 10)),
            (10, Entry("holiday", TodayKind.Event, day: 1)),
            (20, Entry("pack", TodayKind.Task, day: 1)),
            (20, Entry("next week", TodayKind.Task, day: 7)),
            (40, Entry("timer", TodayKind.Running)),
            (50, Entry("api down", TodayKind.Alert)),
            (60, Entry("story", TodayKind.Headline)),
            (70, Entry("aapl", TodayKind.Market))
        ];

        var plan = TodayPlan.Arrange(offered, [], Now);

        Assert.Equal(["sam's birthday", "offsite"], plan.AllDay.Select(e => e.Key));
        Assert.Equal(["standup", "review", "call at 16"], plan.Timeline.Select(e => e.Key));
        Assert.Equal(1, plan.NowAt);
        Assert.Equal(["taxes", "rent"], plan.ToDo.Select(e => e.Key));
        Assert.Equal(["holiday", "dentist", "pack"], plan.Tomorrow.Select(e => e.Key));
        Assert.Equal(["timer"], plan.Running.Select(e => e.Key));
        Assert.Equal(["api down"], plan.Alerts.Select(e => e.Key));
        Assert.Equal(["story"], plan.Headlines.Select(e => e.Key));
        Assert.Equal(["aapl"], plan.Markets.Select(e => e.Key));
        Assert.False(plan.DayIsEmpty);
    }

    /// <summary>A quote last traded at <paramref name="traded"/> (UTC), from a close of 100 to <paramref name="price"/>.</summary>
    static StockQuote Quote(string symbol, double price, DateTime? traded) => new(symbol, symbol, "USD", null, price, 100, [], false, traded ?? Now, traded);

    [Fact]
    public void OnlyTodaysBigMovesAreMarketsBiggestFirst()
    {
        var today = DateTime.SpecifyKind(Now, DateTimeKind.Utc);
        StockQuote[] quotes =
        [
            Quote("UP", 103, today),
            Quote("DOWN", 95.5, today),
            Quote("WOBBLE", 101, today),
            Quote("FRIDAY", 110, today.AddDays(-3)),
            Quote("NEVER", 120, null),
            Quote("EXACT", 98, today)
        ];

        var movers = StocksToday.Movers(quotes, 2, Today, TimeZoneInfo.Utc);

        Assert.Equal(["DOWN", "UP", "EXACT"], movers.Select(q => q.Symbol));
        Assert.Empty(StocksToday.Movers(quotes, 0, Today, TimeZoneInfo.Utc));
        Assert.Equal(StocksToday.MostShown, StocksToday.Movers(Enumerable.Range(0, 9).Select(i => Quote($"S{i}", 90, today)), 2, Today, TimeZoneInfo.Utc).Count);

        var entry = StocksToday.Entry(Quote("^GSPC", 95.5, today), Today, CultureInfo.InvariantCulture);
        Assert.Equal(TodayKind.Market, entry.Kind);
        Assert.Equal("-4.5%", entry.Figure);
        Assert.Equal("GSPC · 95.5 USD", entry.Detail);
        Assert.Equal("Stocks", entry.Tab);
    }

    [Fact]
    public void TheKeyChangesOnlyWithWhatShows()
    {
        (int, TodayEntry)[] offered = [(10, Entry("review", TodayKind.Event, hour: 16))];

        var before = TodayPlan.Arrange(offered, [], Now).Key;

        Assert.Equal(before, TodayPlan.Arrange(offered, [], Now.AddMinutes(30)).Key);
        Assert.NotEqual(before, TodayPlan.Arrange(offered, [], Now.AddHours(2)).Key);
        Assert.True(TodayPlan.Arrange([], [], Now).DayIsEmpty);
    }

    [Theory]
    [InlineData(2026, 12, 21, true)]
    [InlineData(2026, 12, 22, false)]
    public void ABirthdayIsOnItsDay(int year, int month, int day, bool on)
        => Assert.Equal(on, new BirthdayOf("Sam", 12, 21, 1990).IsOn(new DateOnly(year, month, day)));

    [Theory]
    [InlineData(2027, 2, 28, true)]
    [InlineData(2028, 2, 28, false)]
    [InlineData(2028, 2, 29, true)]
    public void ALeapDayBirthdayIsTheTwentyEighthInOtherYears(int year, int month, int day, bool on)
        => Assert.Equal(on, new BirthdayOf("Sam", 2, 29, null).IsOn(new DateOnly(year, month, day)));
}

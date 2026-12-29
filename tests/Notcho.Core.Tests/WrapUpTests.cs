using System.Globalization;
using Notcho.Chips;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>
/// The end of the day's wrap-up on Today: when it's offered, what each chip gathers for it, how it's put together, what
/// the AI service is asked, how its answer is read and the text that's copied. Monday 21 December 2026, half past five in
/// the afternoon, on a clock in UTC, throughout.
/// </summary>
public sealed class WrapUpTests
{
    static readonly DateTime Now = new(2026, 12, 21, 17, 30, 0);
    static readonly DateOnly Today = DateOnly.FromDateTime(Now);
    static readonly TimeZoneInfo Zone = TimeZoneInfo.Utc;
    static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

    static DateTimeOffset Utc(DateTime at) => new(at, TimeSpan.Zero);

    static TaskItem Task(string text, int? dueIn = null, string? at = null, DateTime? completed = null) => new(
        text, text, Utc(Now.AddDays(-3)), completed == null ? null : Utc(completed.Value),
        dueIn == null ? null : Today.AddDays(dueIn.Value),
        at == null ? null : TimeOnly.Parse(at, CultureInfo.InvariantCulture));

    static DayRecapItem Item(string title, DayRecapKind kind, int? hour = null) => new(title, kind, title) { At = hour == null ? null : Today.ToDateTime(new TimeOnly(hour.Value, 0)) };

    [Theory]
    [InlineData(17, 16, 59, false)]
    [InlineData(17, 17, 0, true)]
    [InlineData(17, 23, 59, true)]
    [InlineData(17, 8, 0, false)]
    [InlineData(20, 19, 30, false)]
    [InlineData(15, 15, 0, true)]
    [InlineData(DayWrapUp.Never, 23, 0, false)]
    public void ItsOfferedFromItsHourUntilMidnight(int hour, int nowHour, int nowMinute, bool offered)
        => Assert.Equal(offered, DayWrapUp.IsOffered(Today.ToDateTime(new TimeOnly(nowHour, nowMinute)), hour));

    [Fact]
    public void TheTasksDoneAreThoseCheckedOffToday()
    {
        var items = TasksRecap.Of(
        [
            Task("Sent the deck", completed: Now.AddHours(-2)),
            Task("Done just after midnight", completed: Today.ToDateTime(new TimeOnly(0, 5))),
            Task("Done yesterday", completed: Today.ToDateTime(new TimeOnly(23, 0)).AddDays(-1)),
            Task("Done and deleted", completed: Now.AddHours(-1)) with { Deleted = true }
        ], Today, Zone);

        Assert.Equal(["Sent the deck", "Done just after midnight"], items.Where(i => i.Kind == DayRecapKind.Done).Select(i => i.Title));
        Assert.All(items, i => Assert.False(i.CanMove));
    }

    [Fact]
    public void TheDayIsTheComputersOwnNotUtc()
    {
        // Half past eleven at night in UTC on the 20th is the 21st in Tokyo.
        var tokyo = TimeZoneInfo.CreateCustomTimeZone("UTC+9", TimeSpan.FromHours(9), "UTC+9", "UTC+9");
        var items = TasksRecap.Of([Task("Late one", completed: Today.ToDateTime(new TimeOnly(23, 30)).AddDays(-1))], Today, tokyo);

        Assert.Single(items);
    }

    [Fact]
    public void WhatsOpenIsDueTodayOrOverdueAndNotDone()
    {
        var items = TasksRecap.Of(
        [
            Task("Due today", 0),
            Task("Due today at three", 0, "15:00"),
            Task("Overdue", -2, "09:00"),
            Task("Due tomorrow", 1),
            Task("Whenever"),
            Task("Due today but done", 0, completed: Now.AddHours(-1))
        ], Today, Zone);

        var open = items.Where(i => i.Kind == DayRecapKind.Open).ToList();
        Assert.Equal(["Due today", "Due today at three", "Overdue"], open.Select(i => i.Title));
        Assert.All(open, i => Assert.True(i.CanMove));
        Assert.True(open.Single(i => i.Title == "Overdue").Overdue);
        Assert.False(open.Single(i => i.Title == "Due today").Overdue);
        Assert.Equal(Today.ToDateTime(new TimeOnly(15, 0)), open.Single(i => i.Title == "Due today at three").At);
    }

    [Fact]
    public void MovingWhatsOpenPutsItOnTomorrowKeepingItsTimeAndStampingIt()
    {
        var settings = new TasksSettings();
        settings.Bind(new DrawTests.MemorySettings());
        var clock = new Clock(Now);
        var tasks = new TasksService(settings, clock);
        var late = tasks.Add("Overdue")!;
        tasks.SetDue(late.Id, Today.AddDays(-1), new TimeOnly(9, 0));
        var done = tasks.Add("Already done")!;
        tasks.SetDue(done.Id, Today, null);
        tasks.Toggle(done.Id);
        clock.Now = Now.AddMinutes(5);
        var recap = new TasksRecap(tasks, clock);

        recap.Move(["task:" + late.Id, "task:" + done.Id, "event:somewhere"], Today.AddDays(1));

        var moved = tasks.Find(late.Id)!;
        Assert.Equal(Today.AddDays(1), moved.Due);
        Assert.Equal(new TimeOnly(9, 0), moved.At);
        Assert.Equal(Utc(Now.AddMinutes(5)), moved.Changed);
        Assert.Equal(Today, tasks.Find(done.Id)!.Due);
        Assert.Contains("\"Due\":\"2026-12-22\"", settings.Tasks);
    }

    [Fact]
    public void TheMeetingsAreTodaysTimedEventsAlreadyStarted()
    {
        CalendarItem Event(string title, int hour, bool allDay = false, int day = 0)
            => new(title, Today.AddDays(day).ToDateTime(new TimeOnly(hour, 0)), Today.AddDays(day).ToDateTime(new TimeOnly(hour, 0)).AddHours(1), allDay, Colors.Blue, null);

        var items = CalendarRecap.Of(
        [
            Event("Standup", 9),
            Event("Holiday", 0, allDay: true),
            Event("Dinner", 19),
            Event("Yesterday's review", 14, day: -1),
            Event(" ", 11),
            Event("Planning", 14)
        ], Today, Now);

        Assert.Equal(["Standup", "Planning"], items.Select(i => i.Title));
        Assert.All(items, i => Assert.Equal(DayRecapKind.Meeting, i.Kind));
    }

    [Fact]
    public void TheMinutesAreTodaysRecordingsWithTheirSummaries()
    {
        MinutesMeeting Meeting(string name, DateTime started, MinutesState state, string? summary = null)
            => new() { Name = name, Started = Utc(started), State = state, Summary = summary };

        var items = MinutesRecap.Of(
        [
            Meeting("Budget", Now.AddHours(-5), MinutesState.Done, "  We agreed the budget.  "),
            Meeting("Broken", Now.AddHours(-4), MinutesState.Failed),
            Meeting("Yesterday", Now.AddDays(-1), MinutesState.Done, "Old news."),
            Meeting("Still going", Now.AddMinutes(-10), MinutesState.Recording)
        ], Today, Zone);

        Assert.Equal(["Budget", "Still going"], items.Select(i => i.Title));
        Assert.Equal("We agreed the budget.", items[0].Detail);
        Assert.Null(items[1].Detail);
    }

    [Fact]
    public void MinutesAndTheirCalendarEventAreOneMeeting()
    {
        var recap = DayWrapUp.Arrange(
        [
            (10, Item("Budget review", DayRecapKind.Meeting, 10)),
            (30, Item("budget review", DayRecapKind.Meeting, 10) with { Detail = "We agreed it." }),
            (10, Item("Standup", DayRecapKind.Meeting, 9)),
            (10, Item("Standup", DayRecapKind.Meeting, 16))
        ]);

        Assert.Equal(["Standup", "Budget review", "Standup"], recap.Meetings.Select(m => m.Title));
        Assert.Equal("We agreed it.", recap.Meetings[1].Detail);
    }

    [Fact]
    public void WhatsOpenIsOverdueFirstThenByTime()
    {
        var recap = DayWrapUp.Arrange(
        [
            (20, Item("No time", DayRecapKind.Open)),
            (20, Item("At three", DayRecapKind.Open, 15)),
            (20, Item("Late", DayRecapKind.Open) with { Overdue = true }),
            (20, Item("At nine", DayRecapKind.Open, 9)),
            (20, Item("Finished", DayRecapKind.Done, 11))
        ]);

        Assert.Equal(["Late", "At nine", "At three", "No time"], recap.Open.Select(o => o.Title));
        Assert.Equal(["Finished"], recap.Done.Select(d => d.Title));
        Assert.False(recap.IsEmpty);
        Assert.True(DayWrapUp.Arrange([]).IsEmpty);
    }

    [Fact]
    public void TheModelIsToldTheDayAndAskedForAFewSentences()
    {
        var recap = DayWrapUp.Arrange(
        [
            (20, Item("Send the deck", DayRecapKind.Done, 11)),
            (10, Item("Budget review", DayRecapKind.Meeting, 10) with { Detail = "We agreed the budget.\nSam sends it Friday." }),
            (20, Item("Call the bank", DayRecapKind.Open, 9) with { Overdue = true })
        ]);

        var prompt = DayWrapUp.Prompt(recap, Today, "French");

        Assert.Contains("Monday 21 December 2026", prompt);
        Assert.Contains("in French", prompt);
        Assert.Contains("2 to 4 sentences", prompt);
        Assert.Contains("- 11:00 Send the deck", prompt);
        Assert.Contains("- 10:00 Budget review\n  Summary: We agreed the budget. Sam sends it Friday.", prompt.ReplaceLineEndings("\n"));
        // An overdue task's time was on another day: only that it's overdue.
        Assert.Contains("- Call the bank (overdue)", prompt);
    }

    [Fact]
    public void AnEmptyKindSaysNothingAndALongOneIsCut()
    {
        var many = Enumerable.Range(1, DayWrapUp.MostPerKind + 5).Select(i => (20, Item($"Task {i}", DayRecapKind.Done)));
        var prompt = DayWrapUp.Prompt(DayWrapUp.Arrange(many), Today, "English").ReplaceLineEndings("\n");

        Assert.Contains("Meetings:\n- Nothing", prompt);
        Assert.Contains($"- Task {DayWrapUp.MostPerKind}\n", prompt);
        Assert.DoesNotContain($"- Task {DayWrapUp.MostPerKind + 1}\n", prompt);
        Assert.Contains("- and 5 more", prompt);
    }

    [Theory]
    [InlineData("You sent the deck and agreed the budget.", "You sent the deck and agreed the budget.")]
    [InlineData("Summary: You sent the deck.", "You sent the deck.")]
    [InlineData("**Wrap-up:** You sent the deck.", "You sent the deck.")]
    [InlineData("## Your day\nYou sent the deck.\nThe bank can wait.", "You sent the deck. The bank can wait.")]
    [InlineData("```\nYou sent the deck.\n```", "You sent the deck.")]
    [InlineData("\"You sent the deck.\"", "You sent the deck.")]
    [InlineData("Résumé :\n\nVous avez envoyé le dossier.", "Vous avez envoyé le dossier.")]
    [InlineData("You did three things: the deck, the budget and lunch.", "You did three things: the deck, the budget and lunch.")]
    [InlineData("First part.\n\nSecond part.", "First part.\n\nSecond part.")]
    public void TheAnswerIsReadHoweverItsDressed(string answer, string read)
        => Assert.Equal(read, DayWrapUp.ReadAnswer(answer));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \n ")]
    [InlineData("```\n```")]
    [InlineData("# Summary")]
    public void NothingToReadIsNoSummary(string? answer)
        => Assert.Null(DayWrapUp.ReadAnswer(answer));

    [Fact]
    public void ThePlainTextHasTheSummaryThenEachKind()
    {
        var recap = DayWrapUp.Arrange(
        [
            (20, Item("Send the deck", DayRecapKind.Done, 11)),
            (10, Item("Budget review", DayRecapKind.Meeting, 10)),
            (20, Item("Call the bank", DayRecapKind.Open, 9) with { Overdue = true }),
            (20, Item("Book the table", DayRecapKind.Open, 18))
        ]);
        var words = new DayWrapUpWords("Wrap-up", "Done", "Meetings", "Still open", "overdue");

        var text = DayWrapUp.PlainText(recap, "You sent the deck.", Today, words, Us).ReplaceLineEndings("\n");

        Assert.Equal("""
            Wrap-up · Monday, December 21, 2026

            You sent the deck.

            Done
            - Send the deck

            Meetings
            - 10:00 AM Budget review

            Still open
            - Call the bank (overdue)
            - 6:00 PM Book the table
            """.ReplaceLineEndings("\n"), text.Replace('\u202f', ' '));
    }

    [Fact]
    public void WithoutASummaryThePlainTextIsTheListAlone()
    {
        var recap = DayWrapUp.Arrange([(20, Item("Send the deck", DayRecapKind.Done, 11))]);
        var words = new DayWrapUpWords("Wrap-up", "Done", "Meetings", "Still open", "overdue");

        var text = DayWrapUp.PlainText(recap, null, Today, words, Us).ReplaceLineEndings("\n");

        Assert.Equal("Wrap-up · Monday, December 21, 2026\n\nDone\n- Send the deck", text);
    }

    sealed class Clock(DateTime now) : TimeProvider
    {
        public DateTime Now { get; set; } = now;

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

        public override DateTimeOffset GetUtcNow() => new(this.Now, TimeSpan.Zero);
    }
}

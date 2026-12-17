using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>
/// The Calendar tab's week strip, month and agenda: where weeks and a month's grid start in cultures that start the week
/// on Sunday or Monday, which days get a dot, an event ending at midnight, where the agenda opens and its second line.
/// </summary>
public sealed class AgendaPlanTests
{
    // Thursday 17 December 2026.
    static readonly DateTime Thursday = new(2026, 12, 17);

    [Fact]
    public void AWeekStartsOnTheCulturesFirstDay()
    {
        Assert.Equal(new DateTime(2026, 12, 13), AgendaPlan.WeekStart(Thursday.AddHours(15), DayOfWeek.Sunday));
        Assert.Equal(new DateTime(2026, 12, 14), AgendaPlan.WeekStart(Thursday, DayOfWeek.Monday));
        // A Sunday is the first day of its own week, or the last of a week from Monday.
        Assert.Equal(new DateTime(2026, 12, 13), AgendaPlan.WeekStart(new DateTime(2026, 12, 13), DayOfWeek.Sunday));
        Assert.Equal(new DateTime(2026, 12, 7), AgendaPlan.WeekStart(new DateTime(2026, 12, 13), DayOfWeek.Monday));
    }

    [Fact]
    public void AMonthsGridStartsTheWeekItsFirstIsIn_AndTakesAsManyWeeksAsItNeeds()
    {
        // 1 December 2026 is a Tuesday.
        Assert.Equal(new DateTime(2026, 11, 29), AgendaPlan.MonthGridStart(Thursday, DayOfWeek.Sunday));
        Assert.Equal(new DateTime(2026, 11, 30), AgendaPlan.MonthGridStart(Thursday, DayOfWeek.Monday));
        Assert.Equal(5, AgendaPlan.MonthWeeks(Thursday, DayOfWeek.Sunday));
        // February 2026 starts on a Sunday and has 28 days: four weeks exactly from Sunday, five from Monday.
        Assert.Equal(4, AgendaPlan.MonthWeeks(new DateTime(2026, 2, 10), DayOfWeek.Sunday));
        Assert.Equal(5, AgendaPlan.MonthWeeks(new DateTime(2026, 2, 10), DayOfWeek.Monday));
        // August 2026 starts on a Saturday and has 31 days: six weeks from Sunday.
        Assert.Equal(6, AgendaPlan.MonthWeeks(new DateTime(2026, 8, 31), DayOfWeek.Sunday));
    }

    [Fact]
    public void TheRangeKeptCoversTheMonthsGridAndTheAgendasDays()
    {
        var (from, to) = AgendaPlan.Range(Thursday, DayOfWeek.Sunday);
        Assert.Equal(new DateTime(2026, 11, 29), from);
        Assert.Equal(from.AddDays(42), to);

        // The last day of a six-week month: its three days are still in.
        var (_, end) = AgendaPlan.Range(new DateTime(2026, 8, 31), DayOfWeek.Sunday);
        Assert.True(end >= new DateTime(2026, 9, 3));
    }

    [Fact]
    public void DotsGoOnEveryDayAnEventIsOn_NotTheDayItEndsAtMidnight()
    {
        var from = new DateTime(2026, 12, 13);
        var days = AgendaPlan.DaysWithEvents(
        [
            (Thursday.AddHours(9), Thursday.AddHours(10)),
            // All day on Saturday: midnight to midnight.
            (new DateTime(2026, 12, 19), new DateTime(2026, 12, 20)),
            // Late on Monday into Tuesday.
            (new DateTime(2026, 12, 14, 22, 0, 0), new DateTime(2026, 12, 15, 1, 0, 0)),
            // Started the week before.
            (new DateTime(2026, 12, 10), new DateTime(2026, 12, 13, 12, 0, 0)),
            // After the range.
            (new DateTime(2027, 1, 30, 9, 0, 0), new DateTime(2027, 1, 30, 10, 0, 0))
        ], from, from.AddDays(42));

        Assert.Equal(
            [new DateTime(2026, 12, 13), new DateTime(2026, 12, 14), new DateTime(2026, 12, 15), Thursday, new DateTime(2026, 12, 19)],
            days.Order());
    }

    [Fact]
    public void AnEventEndingAtMidnightEndsJustBeforeIt_SoTheNextDayDoesntDrawIt()
    {
        var start = Thursday.AddHours(23);
        var end = AgendaPlan.AgendaEnd(start, Thursday.AddDays(1));
        Assert.Equal(Thursday, end.Date);
        Assert.True(end > Thursday.AddHours(23.99));
        Assert.Equal(Thursday.AddHours(10), AgendaPlan.AgendaEnd(Thursday.AddHours(9), Thursday.AddHours(10)));
    }

    [Fact]
    public void TheAgendaOpensAnHourBeforeNowOnToday_ElseBeforeTheFirstEvent_ElseAtEight()
    {
        var now = Thursday.AddHours(14.5);
        Assert.Equal(TimeSpan.FromHours(13.5), AgendaPlan.ScrollTo(Thursday, now, []));
        Assert.Equal(TimeSpan.Zero, AgendaPlan.ScrollTo(Thursday, Thursday.AddMinutes(20), []));

        var friday = Thursday.AddDays(1);
        Assert.Equal(TimeSpan.FromHours(10.5), AgendaPlan.ScrollTo(friday, now,
        [
            (friday, true),
            (friday.AddHours(13), false),
            (friday.AddHours(11), false)
        ]));
        Assert.Equal(TimeSpan.FromHours(AgendaPlan.DefaultHour), AgendaPlan.ScrollTo(friday, now, [(friday, true)]));
    }

    [Fact]
    public void TheSecondLineIsWhereItIs_ElseWhoOrganisedIt()
    {
        Assert.Equal("Room 4", AgendaPlan.SecondLine("Room 4", "Ada"));
        Assert.Equal("Ada", AgendaPlan.SecondLine(" ", "Ada"));
        Assert.Null(AgendaPlan.SecondLine(null, null));
    }

    [Fact]
    public void ThreeDaysShowsThree_TheRestOne()
    {
        Assert.Equal(3, AgendaPlan.Days(CalendarTabView.ThreeDays));
        Assert.Equal(1, AgendaPlan.Days(CalendarTabView.Day));
        Assert.Equal(1, AgendaPlan.Days(CalendarTabView.List));
    }
}

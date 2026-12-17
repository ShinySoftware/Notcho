namespace Notcho.Services;

/// <summary>How the Calendar tab shows its events: the list of what's next, or the agenda's hours for one day or three.</summary>
public enum CalendarTabView
{
    List,
    Day,
    ThreeDays
}

/// <summary>
/// The arithmetic behind the Calendar tab's week strip, month and agenda, kept apart from the views so it can be tested:
/// where a week and a month's grid start, which days have something on, how many days the agenda shows, where it opens
/// scrolled to and what an event's second line says.
/// </summary>
public static class AgendaPlan
{
    /// <summary>The hour a day with nothing timed on it opens at: the start of a working day.</summary>
    public const int DefaultHour = 8;

    /// <summary>How far above now, or above the first event, the agenda opens: an hour of what's just been, and a little room over the first event.</summary>
    static readonly TimeSpan BeforeNow = TimeSpan.FromHours(1);
    static readonly TimeSpan BeforeFirst = TimeSpan.FromMinutes(30);

    /// <summary>The days the agenda shows side by side for a view: three, or one (the list shows the agenda's day when it shows one).</summary>
    public static int Days(CalendarTabView view) => view == CalendarTabView.ThreeDays ? 3 : 1;

    /// <summary>The first day of the week <paramref name="date"/> is in, weeks starting on <paramref name="first"/> (the culture's).</summary>
    public static DateTime WeekStart(DateTime date, DayOfWeek first)
        => date.Date.AddDays(-(((int)date.DayOfWeek - (int)first + 7) % 7));

    /// <summary>The first day of the month's grid: the start of the week its first day is in.</summary>
    public static DateTime MonthGridStart(DateTime date, DayOfWeek first) => WeekStart(new DateTime(date.Year, date.Month, 1), first);

    /// <summary>The weeks the month <paramref name="date"/> is in takes in a grid: four, five or six.</summary>
    public static int MonthWeeks(DateTime date, DayOfWeek first)
    {
        var start = MonthGridStart(date, first);
        var end = new DateTime(date.Year, date.Month, 1).AddMonths(1);
        return (int)Math.Ceiling((end - start).TotalDays / 7);
    }

    /// <summary>
    /// The days whose events the tab keeps to hand: the whole of the picked day's month as its grid shows it (so the month
    /// and the week strip both have their dots), and on to the end of the agenda's days, which can run past it.
    /// </summary>
    public static (DateTime From, DateTime To) Range(DateTime selected, DayOfWeek first)
    {
        var from = MonthGridStart(selected, first);
        var to = from.AddDays(42);
        var agendaEnd = selected.Date.AddDays(3);
        return (from, agendaEnd > to ? agendaEnd : to);
    }

    /// <summary>The days in <paramref name="from"/> up to <paramref name="to"/> with something on, an event running over several days marking each.</summary>
    public static HashSet<DateTime> DaysWithEvents(IEnumerable<(DateTime Start, DateTime End)> events, DateTime from, DateTime to)
    {
        var days = new HashSet<DateTime>();
        foreach (var (start, end) in events)
        {
            // An event ending at midnight is over by the next day; one with no length is still on the day it's at.
            var last = end > start ? end.AddTicks(-1).Date : start.Date;
            var first = start.Date < from ? from : start.Date;
            for (var day = first; day <= last && day < to; day = day.AddDays(1))
                days.Add(day);
        }
        return days;
    }

    /// <summary>
    /// An event's end as the agenda draws it: one ending at midnight ends just before it, so it isn't drawn again as a sliver
    /// at the top of the next day (the agenda counts it on every day from the one it starts to the one it ends).
    /// </summary>
    public static DateTime AgendaEnd(DateTime start, DateTime end)
        => end > start && end.TimeOfDay == TimeSpan.Zero ? end.AddTicks(-1) : end;

    /// <summary>
    /// How far into the day the agenda opens scrolled: an hour before now on today, a little before the first timed event
    /// on another day, and the start of a working day when there's nothing timed to show.
    /// </summary>
    public static TimeSpan ScrollTo(DateTime day, DateTime now, IEnumerable<(DateTime Start, bool AllDay)> events)
    {
        if (day.Date == now.Date)
            return Clamp(now.TimeOfDay - BeforeNow);
        var first = events
            .Where(e => !e.AllDay && e.Start.Date == day.Date)
            .Select(e => (DateTime?)e.Start)
            .Min();
        return first is { } start ? Clamp(start.TimeOfDay - BeforeFirst) : TimeSpan.FromHours(DefaultHour);
    }

    static TimeSpan Clamp(TimeSpan time) => time < TimeSpan.Zero ? TimeSpan.Zero : time;

    /// <summary>The line under an event's title in the agenda: where it is, else who organised it; null when neither is known.</summary>
    public static string? SecondLine(string? location, string? organizer)
        => !String.IsNullOrWhiteSpace(location) ? location : String.IsNullOrWhiteSpace(organizer) ? null : organizer;
}

using System.Globalization;

namespace Notcho.Services;

/// <summary>Where a due task goes on Planned: what's gone by, today, tomorrow, the rest of the week, then later.</summary>
public enum TaskPlanned { Earlier, Today, Tomorrow, ThisWeek, Later }

/// <summary>
/// The rules of the task lists, without a clock or a view, so they're tested: which tasks a view shows, their order,
/// when a repeating task comes back, what My Day suggests and the reminder times offered.
/// </summary>
public static class TaskRules
{
    /// <summary>A reminder for the morning: the next day's, or next week's Monday.</summary>
    public static readonly TimeOnly Morning = new(9, 0);

    /// <summary>Whether a task is on a view: My Day only today's, Planned anything with a day, a list its own.</summary>
    public static bool InView(TaskItem task, string view, DateOnly today) => view switch
    {
        TaskViews.MyDay => task.MyDay == today,
        TaskViews.Important => task.Important,
        TaskViews.Planned => task.Due != null,
        TaskViews.All => true,
        _ => task.List == TaskViews.ListOf(view)
    };

    /// <summary>
    /// What's still to do in order. By due date: what's due first, soonest first (a task due on a day before one due at a
    /// time that day), then the rest in the order they were added. By importance: the starred first, each part by due date.
    /// </summary>
    public static IReadOnlyList<TaskItem> Sorted(IEnumerable<TaskItem> tasks, TaskSort sort, CultureInfo culture)
    {
        var list = tasks.ToList();
        return sort switch
        {
            TaskSort.Importance => ByDue(list.Where(t => t.Important)).Concat(ByDue(list.Where(t => !t.Important))).ToList(),
            TaskSort.Alphabetical => list.OrderBy(t => t.Text, StringComparer.Create(culture, ignoreCase: true)).ToList(),
            TaskSort.Created => list.OrderByDescending(t => t.Created).ToList(),
            _ => ByDue(list).ToList()
        };
    }

    static IEnumerable<TaskItem> ByDue(IEnumerable<TaskItem> tasks)
    {
        var list = tasks.ToList();
        return list
            .Where(t => t.Due != null)
            .OrderBy(t => t.Due)
            .ThenBy(t => t.At ?? TimeOnly.MinValue)
            .Concat(list.Where(t => t.Due == null).OrderBy(t => t.Created));
    }

    /// <summary>Where a task due on <paramref name="due"/> goes on Planned.</summary>
    public static TaskPlanned PlannedOf(DateOnly due, DateOnly today)
    {
        var days = due.DayNumber - today.DayNumber;
        return days switch
        {
            < 0 => TaskPlanned.Earlier,
            0 => TaskPlanned.Today,
            1 => TaskPlanned.Tomorrow,
            < 7 => TaskPlanned.ThisWeek,
            _ => TaskPlanned.Later
        };
    }

    /// <summary>The next day a task repeating so comes due after <paramref name="from"/>.</summary>
    public static DateOnly Next(TaskRepeat repeat, DateOnly from) => repeat switch
    {
        TaskRepeat.Daily => from.AddDays(1),
        TaskRepeat.Weekdays => from.DayOfWeek switch
        {
            DayOfWeek.Friday => from.AddDays(3),
            DayOfWeek.Saturday => from.AddDays(2),
            _ => from.AddDays(1)
        },
        TaskRepeat.Weekly => from.AddDays(7),
        TaskRepeat.Monthly => from.AddMonths(1),
        TaskRepeat.Yearly => from.AddYears(1),
        _ => from
    };

    /// <summary>
    /// The task that comes after a repeating one checked off: due the next time after the day it was due (today, if it had
    /// none), stepping on past days already gone, so one checked off late still comes back once, not for every day missed.
    /// Its reminder moves with it, by as many days; its steps start unchecked; it isn't on My Day. Null if it doesn't repeat.
    /// </summary>
    public static TaskItem? Repeated(TaskItem task, DateOnly today, string id, DateTimeOffset created)
    {
        if (task.Repeat == TaskRepeat.Never)
            return null;

        var from = task.Due ?? today;
        var next = Next(task.Repeat, from);
        while (next < today)
            next = Next(task.Repeat, next);

        var moved = next.DayNumber - from.DayNumber;
        return task with
        {
            Id = id,
            Created = created,
            Completed = null,
            Due = next,
            MyDay = null,
            Remind = task.Remind?.AddDays(moved),
            Reminded = false,
            Changed = null,
            Steps = task.Steps.Select(s => s with { Done = false }).ToList()
        };
    }

    /// <summary>
    /// What My Day suggests: tasks still to do that aren't on it today but are due today or overdue, or were on an earlier
    /// day's My Day and never done, soonest due first.
    /// </summary>
    public static IReadOnlyList<TaskItem> Suggestions(IEnumerable<TaskItem> tasks, DateOnly today)
        => ByDue(tasks.Where(t => !t.IsDone && t.MyDay != today && (t.Due <= today || t.MyDay < today))).ToList();

    /// <summary>A few hours from now, on the hour, while that's still this evening; null once it's late.</summary>
    public static DateTime? LaterToday(DateTime now)
    {
        var later = now.Date.AddHours(now.Hour + 3);
        return later.Date == now.Date && later.Hour <= 21 ? later : null;
    }

    public static DateTime TomorrowMorning(DateTime now) => now.Date.AddDays(1) + Morning.ToTimeSpan();

    /// <summary>Monday morning of next week.</summary>
    public static DateTime NextWeek(DateTime now)
    {
        var ahead = ((int)DayOfWeek.Monday - (int)now.DayOfWeek + 7) % 7;
        return now.Date.AddDays(ahead == 0 ? 7 : ahead) + Morning.ToTimeSpan();
    }

    /// <summary>Tasks whose reminder time has come and that haven't been reminded of.</summary>
    public static IEnumerable<TaskItem> ToRemind(IEnumerable<TaskItem> tasks, DateTime now)
        => tasks.Where(t => !t.IsDone && !t.Reminded && t.Remind <= now);

    /// <summary>
    /// A day, and perhaps a time, typed to pick when a task is due or reminds: "Friday 3pm", "tomorrow", "Jan 5", "5/1 9:30".
    /// Read as <see cref="TaskDue.Read"/> reads the end of a task, else as a date in <paramref name="culture"/>'s way.
    /// </summary>
    public static (DateOnly Day, TimeOnly? At)? ReadWhen(string typed, DateTime now, CultureInfo culture)
    {
        typed = typed.Trim();
        if (typed.Length == 0)
            return null;

        var read = TaskDue.Read("_ " + typed, now);
        if (read.Text == "_" && read.Due is { } due)
            return (due, read.At);

        // A time read off the end, and the date before it read the culture's way ("Dec 30 9:30 AM").
        var date = read.At != null && read.Text.Length > 2 ? read.Text[2..] : typed;
        if (DateTime.TryParse(date, culture, DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.NoCurrentDateDefault, out var parsed))
        {
            var day = DateOnly.FromDateTime(parsed);
            // A time alone is today's; a date without a year is this year's, or next year's once it's gone.
            // The parser fills a missing year from the computer's own clock, so it's put on the given clock's year here.
            if (day.Year == 1)
                day = DateOnly.FromDateTime(now);
            else if (!HasYear(date))
                day = InYearFrom(day.Month, day.Day, now);
            var at = read.At ?? (parsed.TimeOfDay == TimeSpan.Zero ? null : TimeOnly.FromTimeSpan(parsed.TimeOfDay));
            return (day, at);
        }
        return null;
    }

    /// <summary>
    /// The day of this month and day in the year of <paramref name="now"/>, or the next year it comes in once it's gone
    /// (a 29 February the next leap year's).
    /// </summary>
    static DateOnly InYearFrom(int month, int dayOfMonth, DateTime now)
    {
        var today = DateOnly.FromDateTime(now);
        var year = now.Year;
        while (month == 2 && dayOfMonth == 29 && !DateTime.IsLeapYear(year))
            year++;
        var day = new DateOnly(year, month, dayOfMonth);
        while (day < today)
        {
            year++;
            while (month == 2 && dayOfMonth == 29 && !DateTime.IsLeapYear(year))
                year++;
            day = new DateOnly(year, month, dayOfMonth);
        }
        return day;
    }

    static bool HasYear(string typed) => typed.Split(' ', '/', '-', '.').Any(p => p.Length == 4 && p.All(Char.IsAsciiDigit));
}

using System.Globalization;
using System.Text.RegularExpressions;

namespace Notcho.Services;

/// <summary>A task's text with when it's due read off its end: "Call Sam tomorrow 3pm" is "Call Sam", tomorrow at 15:00.</summary>
public sealed record TaskTyped(string Text, DateOnly? Due, TimeOnly? At);

/// <summary>
/// When a task is due, read from the end of what's typed, and said short on its row. Only the end is read, and only whole
/// words that can't be anything else (today, tomorrow, a weekday's full name, a time with its hours), so a task that only
/// mentions a day ("Book Friday's table") or a name ("Call Sam", a Saturday in French) keeps its words. English is always
/// understood, and French and Spanish too: a task can be typed in any of them whatever Notcho's language.
/// </summary>
public static partial class TaskDue
{
    static readonly string[] Today = ["today", "aujourd'hui", "aujourd’hui", "hoy"];
    static readonly string[] Tomorrow = ["tomorrow", "demain", "mañana", "manana"];

    /// <summary>Little words between the task and its day or time: "on Friday", "at 3pm", "le lundi", "à 15h", "a las 15:00", "el lunes".</summary>
    static readonly string[] Joining = ["on", "at", "by", "for", "le", "à", "a", "pour", "el", "las", "para", "de"];

    static readonly string[][] Weekdays =
    [
        ["sunday", "dimanche", "domingo"],
        ["monday", "lundi", "lunes"],
        ["tuesday", "mardi", "martes"],
        ["wednesday", "mercredi", "miércoles", "miercoles"],
        ["thursday", "jeudi", "jueves"],
        ["friday", "vendredi", "viernes"],
        ["saturday", "samedi", "sábado", "sabado"]
    ];

    /// <summary>"3pm", "3:30 pm", "15:00", "15h", "15h30", "noon", "midi", "mediodía".</summary>
    [GeneratedRegex(@"^(?:(?<h>\d{1,2})(?::(?<m>\d{2}))?\s?(?<ap>am|pm)|(?<h>\d{1,2}):(?<m>\d{2})|(?<h>\d{1,2})h(?<m>\d{2})?|(?<noon>noon|midday|midi|mediodía|mediodia))$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TimePattern();

    /// <summary>
    /// What's typed, with the day and time it ends with taken off. A time alone is today's if it's still to come, else
    /// tomorrow's; a weekday is the next one after today. Nothing is taken when nothing would be left of the task.
    /// </summary>
    public static TaskTyped Read(string typed, DateTime now)
    {
        var words = typed.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        var today = DateOnly.FromDateTime(now);
        DateOnly? due = null;
        TimeOnly? at = null;

        // Up to a day and a time, either way round, each perhaps after a joining word ("on Friday at 3pm").
        var taken = 0;
        var progress = true;
        while (progress && taken < 2 && words.Count > 1)
        {
            progress = false;
            var (time, used) = TimeAtEnd(words);
            if (at == null && time != null)
            {
                at = time;
                words.RemoveRange(words.Count - used, used);
                progress = true;
            }
            else if (due == null && DayAt(words[^1], today) is { } day)
            {
                due = day;
                words.RemoveAt(words.Count - 1);
                progress = true;
            }

            if (progress)
            {
                taken++;
                while (words.Count > 1 && Joining.Contains(words[^1].ToLowerInvariant()))
                    words.RemoveAt(words.Count - 1);
            }
        }

        if (words.Count == 0 || (due == null && at == null))
            return new TaskTyped(typed.Trim(), null, null);
        if (due == null && at is { } only)
            due = only > TimeOnly.FromDateTime(now) ? today : today.AddDays(1);
        return new TaskTyped(String.Join(' ', words), due, at);
    }

    /// <summary>A time at the end of the words, and how many words it took ("3pm" one, "3 pm" two).</summary>
    static (TimeOnly? Time, int Words) TimeAtEnd(List<string> words)
    {
        if (ParseTime(words[^1]) is { } one)
            return (one, 1);
        if (words.Count > 2 && ParseTime(words[^2] + words[^1]) is { } two)
            return (two, 2);
        return (null, 0);
    }

    static TimeOnly? ParseTime(string word)
    {
        // Dots gone, so "p.m." is "pm" and a full stop ending the task doesn't matter.
        var match = TimePattern().Match(word.Trim(',', ';').Replace(".", "", StringComparison.Ordinal));
        if (!match.Success)
            return null;
        if (match.Groups["noon"].Success)
            return new TimeOnly(12, 0);

        var hour = Int32.Parse(match.Groups["h"].Value, CultureInfo.InvariantCulture);
        var minute = match.Groups["m"].Success ? Int32.Parse(match.Groups["m"].Value, CultureInfo.InvariantCulture) : 0;
        if (match.Groups["ap"].Success)
        {
            if (hour is < 1 or > 12)
                return null;
            var pm = match.Groups["ap"].Value.StartsWith("p", StringComparison.OrdinalIgnoreCase);
            hour = hour % 12 + (pm ? 12 : 0);
        }
        return hour < 24 && minute < 60 ? new TimeOnly(hour, minute) : null;
    }

    static DateOnly? DayAt(string word, DateOnly today)
    {
        var bare = word.Trim(',', '.', ';').ToLowerInvariant();
        if (Today.Contains(bare))
            return today;
        if (Tomorrow.Contains(bare))
            return today.AddDays(1);
        var weekday = Array.FindIndex(Weekdays, names => names.Contains(bare));
        if (weekday < 0)
            return null;
        var ahead = ((weekday - (int)today.DayOfWeek) + 7) % 7;
        return today.AddDays(ahead == 0 ? 7 : ahead);
    }

    /// <summary>
    /// When it's due, short, for its row: "Today", "Tomorrow", "Yesterday", a weekday within the week either side, else the
    /// date; then its time, if it has one.
    /// </summary>
    public static string Say(DateOnly due, TimeOnly? at, DateOnly today, CultureInfo culture, string todayWord, string tomorrowWord, string yesterdayWord)
    {
        var days = due.DayNumber - today.DayNumber;
        var day = days switch
        {
            0 => todayWord,
            1 => tomorrowWord,
            -1 => yesterdayWord,
            > 1 and < 7 or < -1 and > -7 => due.ToString("ddd", culture),
            _ => due.ToString(culture.DateTimeFormat.MonthDayPattern.Replace("MMMM", "MMM", StringComparison.Ordinal), culture)
        };
        return at is { } time ? day + " " + time.ToString(culture.DateTimeFormat.ShortTimePattern, culture) : day;
    }

    /// <summary>Overdue: its day has gone, or it's today and its time has.</summary>
    public static bool IsOverdue(DateOnly due, TimeOnly? at, DateTime now)
    {
        var today = DateOnly.FromDateTime(now);
        return due < today || (due == today && at is { } time && time < TimeOnly.FromDateTime(now));
    }
}

using System.Globalization;
using System.Text;
using Notcho.Chips;

namespace Notcho.Services;

/// <summary>The day gathered for its wrap-up: what got done, the meetings and what's still open, each in its order.</summary>
public sealed record DayRecap(IReadOnlyList<DayRecapItem> Done, IReadOnlyList<DayRecapItem> Meetings, IReadOnlyList<DayRecapItem> Open)
{
    public static readonly DayRecap Empty = new([], [], []);

    /// <summary>Nothing done, met or left open: nothing to write about.</summary>
    public bool IsEmpty => this.Done.Count == 0 && this.Meetings.Count == 0 && this.Open.Count == 0;
}

/// <summary>The words the wrap-up's plain text is written with, in the language Notcho shows.</summary>
/// <param name="Title">Over it all, before the date ("Wrap-up").</param>
/// <param name="Overdue">Said after a task still open that was due before the day.</param>
public sealed record DayWrapUpWords(string Title, string Done, string Meetings, string Open, string Overdue);

/// <summary>
/// The rules of the end of the day's wrap-up, with no clock, view or model, so they're tested: when it's offered, how what
/// the chips gathered is put together, what the AI service is asked, how its answer is read, and the text that's copied.
/// </summary>
public static class DayWrapUp
{
    /// <summary>Five in the afternoon, to start with.</summary>
    public const int DefaultHour = 17;

    /// <summary>The hour that means never offering it: midnight would offer it all day.</summary>
    public const int Never = 0;

    /// <summary>The hours Settings offers, after <see cref="Never"/>.</summary>
    public static readonly IReadOnlyList<int> Hours = [15, 16, 17, 18, 19, 20, 21];

    /// <summary>Most of each kind told to the model: a long list of overdue tasks says no more than the first of them.</summary>
    public const int MostPerKind = 30;

    /// <summary>Most of a meeting's summary told to the model.</summary>
    public const int MostDetail = 1200;

    /// <summary>A meeting's minutes and its calendar event this far apart, by the same name, are the one meeting.</summary>
    static readonly TimeSpan SameMeeting = TimeSpan.FromHours(1);

    /// <summary>Whether Today offers the wrap-up at <paramref name="now"/>: from <paramref name="hour"/> until midnight, never for <see cref="Never"/>.</summary>
    public static bool IsOffered(DateTime now, double hour)
    {
        var from = (int)Math.Round(hour);
        return from is > Never and < 24 && now.Hour >= from;
    }

    /// <summary>
    /// Every source's items, put together: what's done by the time it was done, the meetings by when they were (minutes
    /// and their calendar event, by the same name within the hour, as one, with the minutes' summary), what's still open
    /// overdue first, then by its time and its words.
    /// </summary>
    /// <param name="items">Each item with its source's <see cref="IDayRecapSource.Order"/>.</param>
    public static DayRecap Arrange(IEnumerable<(int Order, DayRecapItem Item)> items)
    {
        var all = items.ToList();
        var done = all
            .Where(x => x.Item.Kind == DayRecapKind.Done)
            .OrderBy(x => x.Item.At ?? DateTime.MaxValue)
            .ThenBy(x => x.Order)
            .Select(x => x.Item)
            .ToList();
        var open = all
            .Where(x => x.Item.Kind == DayRecapKind.Open)
            .OrderByDescending(x => x.Item.Overdue)
            .ThenBy(x => x.Item.At ?? DateTime.MaxValue)
            .ThenBy(x => x.Order)
            .ThenBy(x => x.Item.Title, StringComparer.CurrentCultureIgnoreCase)
            .Select(x => x.Item)
            .ToList();
        var meetings = new List<DayRecapItem>();
        foreach (var meeting in all.Where(x => x.Item.Kind == DayRecapKind.Meeting).OrderBy(x => x.Item.At ?? DateTime.MaxValue).ThenBy(x => x.Order).Select(x => x.Item))
        {
            var same = meetings.FindIndex(m => IsSame(m, meeting));
            if (same < 0)
                meetings.Add(meeting);
            else if (meetings[same].Detail == null && meeting.Detail != null)
                meetings[same] = meetings[same] with { Detail = meeting.Detail };
        }
        return new DayRecap(done, meetings, open);
    }

    static bool IsSame(DayRecapItem a, DayRecapItem b)
        => String.Equals(a.Title.Trim(), b.Title.Trim(), StringComparison.CurrentCultureIgnoreCase)
            && (a.At == null || b.At == null || (a.At.Value - b.At.Value).Duration() <= SameMeeting);

    /// <summary>
    /// What the AI service is asked: a few sentences about the day, in Notcho's language, from what's listed and nothing
    /// else. Times are written on a 24-hour clock so the model reads them the same whatever the language.
    /// </summary>
    /// <param name="language">The language to write in, by its English name ("French").</param>
    public static string Prompt(DayRecap recap, DateOnly day, string language)
    {
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"You are writing someone's wrap-up of their working day, {day.ToString("dddd d MMMM yyyy", CultureInfo.InvariantCulture)}. Below is what they got done, the meetings they had (with a summary of what was said, where one was recorded) and what's still open.");
        text.AppendLine();
        text.AppendLine(CultureInfo.InvariantCulture, $"Write 2 to 4 sentences of plain text in {language}, speaking to them as \"you\": what the day was about, what got done, what was decided in the meetings, and what's left for tomorrow. Mention only what's listed below; never make anything up, give advice or add a greeting. No headings, lists or Markdown: just the sentences.");
        text.AppendLine();
        List(text, "Done", recap.Done, i => Line(i));
        List(text, "Meetings", recap.Meetings, i => Line(i) + (i.Detail is { } detail ? "\n  Summary: " + Cut(detail).ReplaceLineEndings(" ") : ""));
        List(text, "Still open", recap.Open, i => Line(i) + (i.Overdue ? " (overdue)" : ""));
        return text.ToString().TrimEnd();
    }

    static void List(StringBuilder text, string heading, IReadOnlyList<DayRecapItem> items, Func<DayRecapItem, string> line)
    {
        text.AppendLine(heading + ":");
        if (items.Count == 0)
            text.AppendLine("- Nothing");
        foreach (var item in items.Take(MostPerKind))
            text.AppendLine("- " + line(item));
        if (items.Count > MostPerKind)
            text.AppendLine(CultureInfo.InvariantCulture, $"- and {items.Count - MostPerKind} more");
        text.AppendLine();
    }

    static string Line(DayRecapItem item)
        => (item.At is { } at && !item.Overdue ? at.ToString("HH:mm", CultureInfo.InvariantCulture) + " " : "") + item.Title.Trim().ReplaceLineEndings(" ");

    static string Cut(string text) => text.Length <= MostDetail ? text.Trim() : text[..MostDetail].TrimEnd() + "…";

    /// <summary>
    /// The sentences from the model's answer, however it's dressed: code fences, Markdown headings and bold taken off, a
    /// label before it ("Summary:") dropped, quotes round it all taken away, and its lines joined into paragraphs. Null
    /// when nothing's left.
    /// </summary>
    public static string? ReadAnswer(string? answer)
    {
        if (String.IsNullOrWhiteSpace(answer))
            return null;
        var paragraphs = new List<string>();
        var current = new List<string>();
        var lines = answer.ReplaceLineEndings("\n").Split('\n')
            .Select(l => l.Trim())
            .Where(l => !l.StartsWith("```", StringComparison.Ordinal) && !l.StartsWith('#'))
            .Select(l => l.Replace("**", "").Replace("__", "").Trim());
        foreach (var line in lines)
        {
            if (line.Length > 0)
                current.Add(line);
            else if (current.Count > 0)
            {
                paragraphs.Add(String.Join(" ", current));
                current.Clear();
            }
        }
        if (current.Count > 0)
            paragraphs.Add(String.Join(" ", current));
        if (paragraphs.Count == 0)
            return null;
        paragraphs[0] = WithoutLabel(paragraphs[0]);
        var text = String.Join("\n\n", paragraphs.Where(p => p.Length > 0)).Trim().Trim('"', '“', '”', '«', '»').Trim();
        return text.Length == 0 ? null : text;
    }

    /// <summary>"Summary: You..." without its label: a word or two before a colon at the very start.</summary>
    static string WithoutLabel(string paragraph)
    {
        var colon = paragraph.IndexOf(':');
        if (colon <= 0 || colon > 24)
            return paragraph;
        var label = paragraph[..colon];
        return label.Count(c => c == ' ') <= 1 && label.All(c => Char.IsLetter(c) || c is ' ' or '-') ? paragraph[(colon + 1)..].Trim() : paragraph;
    }

    /// <summary>
    /// The wrap-up as plain text, for the clipboard: its title and the date, the summary when there's one, then each kind
    /// that has anything, a line an item.
    /// </summary>
    public static string PlainText(DayRecap recap, string? summary, DateOnly day, DayWrapUpWords words, CultureInfo culture)
    {
        var text = new StringBuilder();
        text.AppendLine(words.Title + " · " + day.ToString(culture.DateTimeFormat.LongDatePattern, culture));
        if (!String.IsNullOrWhiteSpace(summary))
        {
            text.AppendLine();
            text.AppendLine(summary.Trim());
        }
        Plain(text, words.Done, recap.Done, i => Said(i, culture));
        Plain(text, words.Meetings, recap.Meetings, i => Said(i, culture));
        Plain(text, words.Open, recap.Open, i => Said(i, culture) + (i.Overdue ? $" ({words.Overdue})" : ""));
        return text.ToString().TrimEnd();
    }

    static void Plain(StringBuilder text, string heading, IReadOnlyList<DayRecapItem> items, Func<DayRecapItem, string> line)
    {
        if (items.Count == 0)
            return;
        text.AppendLine();
        text.AppendLine(heading);
        foreach (var item in items)
            text.AppendLine("- " + line(item));
    }

    static string Said(DayRecapItem item, CultureInfo culture)
        => (item.At is { } at && item.Kind != DayRecapKind.Done && !item.Overdue ? at.ToString(culture.DateTimeFormat.ShortTimePattern, culture) + " " : "") + item.Title.Trim().ReplaceLineEndings(" ");
}

using Notcho.Chips;

namespace Notcho.Services;

/// <summary>
/// Today laid out: everything the sources offered, put where it goes. What's wrong first, then what's running, then the day
/// itself (all day, then by the clock, with where now falls), what's to do, what moved in the markets, tomorrow and something
/// to read.
/// </summary>
/// <param name="AllDay">Today's birthdays and all-day events, birthdays first.</param>
/// <param name="Timeline">Today's events and tasks at a time, in order.</param>
/// <param name="NowAt">How many of <paramref name="Timeline"/> have started: the line for now goes after them.</param>
/// <param name="ToDo">Tasks due today at no time, after the overdue ones, oldest first.</param>
/// <param name="Tomorrow">Tomorrow's all-day things, then the rest by the clock, then its tasks at no time.</param>
/// <param name="Markets">What moved today, in each source's own order (the biggest move first, for Stocks).</param>
public sealed record TodayPlan(
    IReadOnlyList<TodayGlance> Glances,
    IReadOnlyList<TodayEntry> Alerts,
    IReadOnlyList<TodayEntry> Running,
    IReadOnlyList<TodayEntry> AllDay,
    IReadOnlyList<TodayEntry> Timeline,
    int NowAt,
    IReadOnlyList<TodayEntry> ToDo,
    IReadOnlyList<TodayEntry> Tomorrow,
    IReadOnlyList<TodayEntry> Headlines,
    IReadOnlyList<TodayEntry> Markets)
{
    /// <summary>Nothing on today, by the clock or not.</summary>
    public bool DayIsEmpty => this.AllDay.Count == 0 && this.Timeline.Count == 0 && this.ToDo.Count == 0;

    /// <summary>
    /// What's shown, as text: the same key, the same tab. It carries where now falls and what each entry says, so a tab is
    /// built again only when something on it would look different.
    /// </summary>
    public string Key => String.Join('\n',
        this.Glances.Select(g => $"{g.Key}|{g.Value}|{g.Title}|{g.Detail}")
            .Concat(new[] { this.Alerts, this.Running, this.AllDay, this.Timeline, this.ToDo, this.Tomorrow, this.Headlines, this.Markets }
                .SelectMany((list, i) => list.Select(e => $"{i}|{e.Key}|{e.Title}|{e.Detail}|{e.Start:t}|{e.End:t}|{e.Urgent}|{e.Action?.Label}|{e.Figure}")))
            .Append(this.NowAt.ToString(System.Globalization.CultureInfo.InvariantCulture)));

    /// <summary>
    /// Puts each entry where it goes. <paramref name="offered"/> is each source's order with what it offered, so of two at
    /// the same time the lower source comes first (an event before a task).
    /// </summary>
    public static TodayPlan Arrange(IEnumerable<(int Order, TodayEntry Entry)> offered, IEnumerable<TodayGlance> glances, DateTime now)
    {
        var today = DateOnly.FromDateTime(now);
        var tomorrow = today.AddDays(1);
        var all = offered.ToList();

        IReadOnlyList<TodayEntry> Of(TodayKind kind) => all.Where(x => x.Entry.Kind == kind).OrderBy(x => x.Order).Select(x => x.Entry).ToList();
        IEnumerable<(int Order, TodayEntry Entry)> Dated(DateOnly day) => all.Where(x => x.Entry.Day == day && x.Entry.Kind is TodayKind.Event or TodayKind.Task or TodayKind.Birthday);

        var todays = Dated(today).ToList();
        var allDay = todays
            .Where(x => x.Entry.Start == null && x.Entry.Kind != TodayKind.Task)
            .OrderBy(x => x.Entry.Kind == TodayKind.Birthday ? 0 : 1)
            .ThenBy(x => x.Order)
            .Select(x => x.Entry)
            .ToList();
        var timeline = todays
            .Where(x => x.Entry.Start != null)
            .OrderBy(x => x.Entry.Start)
            .ThenBy(x => x.Order)
            .Select(x => x.Entry)
            .ToList();
        var toDo = all
            .Where(x => x.Entry.Kind == TodayKind.Task && x.Entry.Day <= today && (x.Entry.Day < today || x.Entry.Start == null))
            .OrderBy(x => x.Entry.Day)
            .ThenBy(x => x.Entry.Start ?? DateTime.MinValue)
            .Select(x => x.Entry)
            .ToList();
        var tomorrows = Dated(tomorrow)
            .OrderBy(x => x.Entry.Start == null && x.Entry.Kind != TodayKind.Task ? 0 : x.Entry.Start != null ? 1 : 2)
            .ThenBy(x => x.Entry.Kind == TodayKind.Birthday ? 0 : 1)
            .ThenBy(x => x.Entry.Start ?? DateTime.MinValue)
            .ThenBy(x => x.Order)
            .Select(x => x.Entry)
            .ToList();

        return new TodayPlan(
            glances.ToList(),
            Of(TodayKind.Alert),
            Of(TodayKind.Running),
            allDay,
            timeline,
            timeline.Count(e => e.Start <= now),
            toDo,
            tomorrows,
            Of(TodayKind.Headline),
            Of(TodayKind.Market));
    }
}

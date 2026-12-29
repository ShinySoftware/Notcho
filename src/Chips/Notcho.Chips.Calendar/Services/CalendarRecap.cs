using Notcho.Chips;

namespace Notcho.Services;

/// <summary>
/// The calendar's part of Today's wrap-up: the day's meetings, those already over too, read from the store as it's asked
/// for (the list the tab keeps lets go of an event as it ends).
/// </summary>
/// <remarks>Registered by <c>chip.DayRecap</c> alone: a <c>[Singleton]</c> as well would offer it twice.</remarks>
public sealed class CalendarRecap(CalendarService calendar) : IDayRecapSource
{
    public string Id => "calendar";

    public int Order => 10;

    public bool IsAvailable => calendar.IsAuthorized;

    public async Task<IReadOnlyList<DayRecapItem>> RecapAsync(DateOnly day, DateTime now, CancellationToken ct)
        => Of(await calendar.EventsOnAsync(day).ConfigureAwait(true), day, now);

    /// <summary>
    /// The meetings of <paramref name="day"/>: timed, titled events that started on it by <paramref name="now"/>, which is
    /// what was met. All-day events (a holiday, someone away) and what's still to come this evening are left out.
    /// </summary>
    public static IReadOnlyList<DayRecapItem> Of(IEnumerable<CalendarItem> events, DateOnly day, DateTime now)
        => events
            .Where(e => !e.AllDay && !String.IsNullOrWhiteSpace(e.Title) && DateOnly.FromDateTime(e.Start) == day && e.Start <= now)
            .OrderBy(e => e.Start)
            .Select(e => new DayRecapItem($"event:{e.Start:O}:{e.Title}", DayRecapKind.Meeting, e.Title.Trim()) { At = e.Start })
            .ToList();
}

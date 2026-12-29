using Notcho.Chips;

namespace Notcho.Services;

/// <summary>
/// Meeting minutes' part of Today's wrap-up: each meeting recorded on the day, by its name, with its summary once it's
/// written. What was said stays on this computer, as the minutes do: the wrap-up only keeps it in memory for the day.
/// </summary>
/// <remarks>Registered by <c>chip.DayRecap</c> alone: a <c>[Singleton]</c> as well would offer it twice.</remarks>
public sealed class MinutesRecap(MinutesService minutes, TimeProvider time) : IDayRecapSource
{
    public string Id => "minutes";

    public int Order => 30;

    public bool IsAvailable => minutes.IsSupported;

    public Task<IReadOnlyList<DayRecapItem>> RecapAsync(DateOnly day, DateTime now, CancellationToken ct)
        => Task.FromResult(Of(minutes.Meetings, day, time.LocalTimeZone));

    /// <summary>
    /// The meetings started on <paramref name="day"/> in <paramref name="zone"/>, in the order they were, each with its
    /// summary when there's one. One that failed with nothing recorded is left out; one still being recorded or
    /// transcribed is there by its name alone.
    /// </summary>
    public static IReadOnlyList<DayRecapItem> Of(IEnumerable<MinutesMeeting> meetings, DateOnly day, TimeZoneInfo zone)
        => meetings
            .Select(m => (Meeting: m, At: TimeZoneInfo.ConvertTime(m.Started, zone).DateTime))
            .Where(x => DateOnly.FromDateTime(x.At) == day && x.Meeting.State != MinutesState.Failed && !String.IsNullOrWhiteSpace(x.Meeting.Name))
            .OrderBy(x => x.At)
            .Select(x => new DayRecapItem("minutes:" + x.Meeting.Id, DayRecapKind.Meeting, x.Meeting.Name.Trim())
            {
                At = x.At,
                Detail = String.IsNullOrWhiteSpace(x.Meeting.Summary) ? null : x.Meeting.Summary.Trim()
            })
            .ToList();
}

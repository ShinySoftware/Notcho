using Notcho.Chips;

namespace Notcho.Services;

/// <summary>
/// The tasks' part of Today's wrap-up: those checked off on the day, and those still to do that were due on it or before,
/// which the wrap-up offers to move on to tomorrow (through <see cref="TasksService.PutOff"/>, so the change is stamped and
/// merges with another computer's as any other does).
/// </summary>
/// <remarks>Registered by <c>chip.DayRecap</c> alone: a <c>[Singleton]</c> as well would offer it twice.</remarks>
public sealed class TasksRecap(TasksService tasks, TimeProvider time) : IDayRecapSource
{
    const string KeyPrefix = "task:";

    public string Id => "tasks";

    public int Order => 20;

    public Task<IReadOnlyList<DayRecapItem>> RecapAsync(DateOnly day, DateTime now, CancellationToken ct)
        => Task.FromResult(Of(tasks.Tasks, day, time.LocalTimeZone));

    public void Move(IReadOnlyList<string> keys, DateOnly day)
        => tasks.PutOff(keys.Where(k => k.StartsWith(KeyPrefix, StringComparison.Ordinal)).Select(k => k[KeyPrefix.Length..]).ToList(), day);

    /// <summary>
    /// The day's tasks: each checked off on <paramref name="day"/> in <paramref name="zone"/> (the time it was), and each
    /// still to do with a due day on it or before (overdue before), which can be moved. A task with no day isn't open
    /// for the day: it was never due on it.
    /// </summary>
    public static IReadOnlyList<DayRecapItem> Of(IEnumerable<TaskItem> tasks, DateOnly day, TimeZoneInfo zone)
    {
        var all = tasks.Where(t => !t.Deleted).ToList();
        var done = all
            .Where(t => t.Completed is { } at && DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, zone).DateTime) == day)
            .Select(t => new DayRecapItem(KeyPrefix + t.Id, DayRecapKind.Done, t.Text) { At = TimeZoneInfo.ConvertTime(t.Completed!.Value, zone).DateTime });
        var open = all
            .Where(t => !t.IsDone && t.Due is { } due && due <= day)
            .Select(t => new DayRecapItem(KeyPrefix + t.Id, DayRecapKind.Open, t.Text)
            {
                At = t.At == null ? null : t.DueAt,
                Overdue = t.Due < day,
                CanMove = true
            });
        return done.Concat(open).ToList();
    }
}

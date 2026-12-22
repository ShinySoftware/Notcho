using System.Text.Json;

namespace Notcho.Services;

/// <summary>
/// Two computers' tasks and lists put together for Settings sync, so what's done on one isn't lost to the other: each task
/// and each list is kept as it was last changed on either (a deletion included, which is why one is kept a while rather
/// than removed). The answer is the same whichever side merges and in whichever order, and merging it again changes
/// nothing, so both computers come to the same and stop; ties go the same way everywhere, by what's written.
/// </summary>
public static class TaskMerge
{
    /// <summary>How long a deleted task or list is kept, for a computer that's been away to hear of it.</summary>
    public static readonly TimeSpan KeepDeleted = TimeSpan.FromDays(60);

    public static List<TaskItem> Tasks(IEnumerable<TaskItem> here, IEnumerable<TaskItem> there)
        => Order(here.Concat(there).GroupBy(t => t.Id, StringComparer.Ordinal).Select(g => g.Aggregate(Later)));

    public static List<TaskList> Lists(IEnumerable<TaskList> here, IEnumerable<TaskList> there)
        => Order(here.Concat(there).GroupBy(l => l.Id, StringComparer.Ordinal).Select(g => g.Aggregate(Later)));

    /// <summary>Tasks as they're saved: in the order they were made, so every computer writes them the same.</summary>
    public static List<TaskItem> Order(IEnumerable<TaskItem> tasks)
        => tasks.OrderBy(t => t.Created).ThenBy(t => t.Id, StringComparer.Ordinal).ToList();

    /// <summary>Lists as they're saved: the first, then in the order they were made.</summary>
    public static List<TaskList> Order(IEnumerable<TaskList> lists)
        => lists.OrderBy(l => l.Id == TaskLists.Default ? 0 : 1).ThenBy(l => l.Created).ThenBy(l => l.Id, StringComparer.Ordinal).ToList();

    static TaskItem Later(TaskItem a, TaskItem b)
    {
        var order = a.Touched.CompareTo(b.Touched);
        if (order == 0)
            order = String.CompareOrdinal(JsonSerializer.Serialize(a, TasksJson.Default.TaskItem), JsonSerializer.Serialize(b, TasksJson.Default.TaskItem));
        return order >= 0 ? a : b;
    }

    static TaskList Later(TaskList a, TaskList b)
    {
        var order = (a.Changed ?? a.Created).CompareTo(b.Changed ?? b.Created);
        if (order == 0)
            order = String.CompareOrdinal(JsonSerializer.Serialize(a, TasksJson.Default.TaskList), JsonSerializer.Serialize(b, TasksJson.Default.TaskList));
        return order >= 0 ? a : b;
    }
}

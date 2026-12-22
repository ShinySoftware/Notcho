using Notcho.Chips;
using Notcho.Views;
using Shiny;

namespace Notcho.Services;

/// <summary>
/// The tasks due today, tomorrow or already overdue, and those on today's My Day, for Today: each at its time in the day,
/// or on the list of what's to do, with a button that checks it off. Other tasks with no day stay on the Tasks tab.
/// </summary>
/// <remarks>Registered by <c>chip.Today</c> alone: a <c>[Singleton]</c> as well would offer it twice.</remarks>
public sealed class TasksToday(TasksService tasks, Notcho.Services.TasksTodayLocalized l) : ITodaySource
{
    public string Id => "tasks";

    public int Order => 20;

    public event EventHandler? Changed
    {
        add => tasks.Changed += value;
        remove => tasks.Changed -= value;
    }

    public IEnumerable<TodayEntry> Entries(DateOnly today, DateTime now)
        => tasks.Tasks
            .Where(t => !t.IsDone && (t.Due <= today.AddDays(1) || t.MyDay == today))
            .Select(t => new TodayEntry("task:" + t.Id, TodayKind.Task, t.Text, t.Due ?? today, "checklist", Ui.Orange)
            {
                Start = t.At == null ? null : t.DueAt,
                Tab = "Tasks",
                Urgent = t.Due is { } due && TaskDue.IsOverdue(due, t.At, now),
                Action = new TodayAction(l.Done, "circle", () => tasks.Toggle(t.Id))
            });
}

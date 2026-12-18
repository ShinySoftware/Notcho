using Shiny;

namespace Notcho.Services;

/// <summary>
/// The task list as another chip sees it (<see cref="ITaskSink"/>): Meeting minutes' action items go on the end of it,
/// without that chip knowing about this one.
/// </summary>
[Singleton]
public sealed class TasksSink(TasksService tasks, Notcho.Chips.TasksChipLocalized l) : ITaskSink
{
    public string Name => l.Tasks;

    public void Add(IReadOnlyList<string> items)
    {
        foreach (var item in items.Where(i => !String.IsNullOrWhiteSpace(i)))
            tasks.Add(item);
    }
}

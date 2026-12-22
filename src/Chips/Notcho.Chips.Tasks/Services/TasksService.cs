using System.Text.Json;
using System.Text.Json.Serialization;
using Shiny;

namespace Notcho.Services;

/// <param name="Completed">When it was checked off (UTC), or null while it's still to do.</param>
/// <param name="Due">The day it's due, or null for whenever.</param>
/// <param name="At">The time on <paramref name="Due"/> it's due, or null for any time that day.</param>
public sealed record TaskItem(string Id, string Text, DateTimeOffset Created, DateTimeOffset? Completed, DateOnly? Due = null, TimeOnly? At = null)
{
    public bool IsDone => this.Completed != null;

    /// <summary>When it's due as a local time: the start of its day when it has no time.</summary>
    [JsonIgnore]
    public DateTime? DueAt => this.Due?.ToDateTime(this.At ?? TimeOnly.MinValue);
}

[JsonSerializable(typeof(List<TaskItem>))]
sealed partial class TasksJson : JsonSerializerContext;

/// <summary>
/// A to-do list. Checking a task off keeps it - struck through - for a day, so a slip of the pointer can
/// be undone and the day's work stays in sight; after that it is deleted on its own.
/// </summary>
[Singleton]
public sealed class TasksService
{
    /// <summary>How long a checked-off task stays before it's cleared away.</summary>
    public static readonly TimeSpan KeepCompleted = TimeSpan.FromDays(1);

    readonly TasksSettings settings;
    readonly TimeProvider time;
    readonly List<TaskItem> tasks;

    public TasksService(TasksSettings settings, TimeProvider time)
    {
        this.settings = settings;
        this.time = time;
        this.tasks = Load(settings.Tasks);
        this.Prune();
    }

    /// <summary>A task was added, checked, unchecked, deleted or cleared away.</summary>
    public event EventHandler? Changed;

    /// <summary>
    /// What's still to do: what's due first, soonest first (a task due on a day before one due at a time that day), then
    /// the rest in the order they were added; then what's done, the latest first.
    /// </summary>
    public IReadOnlyList<TaskItem> Tasks => this.tasks
        .Where(t => !t.IsDone && t.Due != null)
        .OrderBy(t => t.Due)
        .ThenBy(t => t.At ?? TimeOnly.MinValue)
        .Concat(this.tasks.Where(t => !t.IsDone && t.Due == null))
        .Concat(this.tasks.Where(t => t.IsDone).OrderByDescending(t => t.Completed))
        .ToList();

    /// <summary>The task whose due date is being picked on the tab, if any.</summary>
    public string? Picking { get; private set; }

    /// <summary>Shows or hides the choices of a day and time under a task.</summary>
    public void PickDue(string? id)
    {
        this.Picking = this.Picking == id ? null : id;
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>When a task is due: a day, perhaps a time on it; a time without a day keeps the day it has, or is today's.</summary>
    public void SetDue(string id, DateOnly? due, TimeOnly? at)
    {
        var i = this.tasks.FindIndex(t => t.Id == id);
        if (i < 0)
            return;
        this.tasks[i] = this.tasks[i] with { Due = due, At = due == null ? null : at };
        this.Save();
    }

    public int Remaining => this.tasks.Count(t => !t.IsDone);

    /// <summary>Adds a task, due when its last words say ("Call Sam tomorrow 3pm"; see <see cref="TaskDue.Read"/>).</summary>
    public void Add(string text)
    {
        text = text.Trim();
        if (text.Length == 0)
            return;

        var typed = TaskDue.Read(text, this.time.GetLocalNow().DateTime);
        this.tasks.Add(new TaskItem(Guid.NewGuid().ToString("N"), typed.Text, this.time.GetUtcNow(), null, typed.Due, typed.At));
        this.Save();
    }

    /// <summary>Checks a task off, or puts a checked one back on the list.</summary>
    public void Toggle(string id)
    {
        var i = this.tasks.FindIndex(t => t.Id == id);
        if (i < 0)
            return;

        var task = this.tasks[i];
        this.tasks[i] = task with { Completed = task.IsDone ? null : this.time.GetUtcNow() };
        this.Save();
    }

    public void Delete(string id)
    {
        if (this.tasks.RemoveAll(t => t.Id == id) > 0)
            this.Save();
    }

    /// <summary>Deletes tasks checked off more than <see cref="KeepCompleted"/> ago. Cheap; called on the notch's clock.</summary>
    public void Prune()
    {
        var cutoff = this.time.GetUtcNow() - KeepCompleted;
        if (this.tasks.RemoveAll(t => t.Completed < cutoff) > 0)
            this.Save();
    }

    void Save()
    {
        this.settings.Tasks = JsonSerializer.Serialize(this.tasks, TasksJson.Default.ListTaskItem);
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    static List<TaskItem> Load(string? json)
    {
        if (String.IsNullOrWhiteSpace(json))
            return [];

        try
        {
            return JsonSerializer.Deserialize(json, TasksJson.Default.ListTaskItem) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}

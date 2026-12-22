using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using Notcho.Chips;

namespace Notcho.Services;

/// <summary>Tasks's settings, under the names they always had.</summary>
public sealed class TasksSettings : ChipSettings
{
    /// <summary>Which list this computer's tab was left on.</summary>
    static readonly HashSet<string> ThisComputer = [nameof(TasksView)];

    /// <summary>Changed task by task on each computer, so put together rather than the latest taken whole.</summary>
    static readonly HashSet<string> Merged = [nameof(Tasks), nameof(TasksLists)];

    public override IReadOnlySet<string> MachineKeys => ThisComputer;

    public override IReadOnlySet<string> MergedKeys => Merged;

    /// <summary>Another computer's tasks or lists put together with these, task by task (see <see cref="TaskMerge"/>).</summary>
    public override JsonNode? Merge(string key, JsonNode? here, JsonNode? there) => key switch
    {
        nameof(this.Tasks) => MergeJson(here, there, TasksJson.Default.ListTaskItem, TaskMerge.Tasks),
        nameof(this.TasksLists) => MergeJson(here, there, TasksJson.Default.ListTaskList, TaskMerge.Lists),
        _ => there
    };

    static JsonNode? MergeJson<T>(JsonNode? here, JsonNode? there, JsonTypeInfo<List<T>> info, Func<List<T>, List<T>, List<T>> merge)
    {
        var mine = Read(here, info);
        var theirs = Read(there, info);
        if (mine == null)
            return there;
        if (theirs == null)
            return here;
        return JsonValue.Create(JsonSerializer.Serialize(merge(mine, theirs), info));
    }

    /// <summary>The list a setting holds, or null when it's unset, empty or unreadable.</summary>
    static List<T>? Read<T>(JsonNode? node, JsonTypeInfo<List<T>> info)
    {
        if (node is not JsonValue value || !value.TryGetValue<string>(out var json) || String.IsNullOrWhiteSpace(json))
            return null;
        try
        {
            return JsonSerializer.Deserialize(json, info);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The tasks, as JSON (see <see cref="TasksService"/>), the deleted ones kept a while for Settings sync.</summary>
    public string? Tasks
    {
        get => this.Text(nameof(this.Tasks));
        set => this.Set(nameof(this.Tasks), value ?? "", notify: false);
    }

    /// <summary>The person's lists, as JSON; empty until one is added or the first renamed.</summary>
    public string? TasksLists
    {
        get => this.Text(nameof(this.TasksLists));
        set => this.Set(nameof(this.TasksLists), value ?? "", notify: false);
    }

    /// <summary>The list the tab shows (see <see cref="TaskViews"/>).</summary>
    public string TasksView
    {
        get => this.Text(nameof(this.TasksView)) ?? TaskViews.MyDay;
        set => this.Set(nameof(this.TasksView), value, notify: false);
    }

    public TaskSort TasksSort
    {
        get => Enum.TryParse<TaskSort>(this.Text(nameof(this.TasksSort)), out var sort) ? sort : TaskSort.Due;
        set => this.Set(nameof(this.TasksSort), value.ToString());
    }

    /// <summary>Days a checked-off task is kept before it's cleared away; 0 keeps them.</summary>
    public double TasksKeepDone
    {
        get => this.Double(nameof(this.TasksKeepDone), 1);
        set => this.Set(nameof(this.TasksKeepDone), value);
    }

    /// <summary>The smart lists (<see cref="TaskViews.Smart"/>) turned off in Settings.</summary>
    public string[] TasksHidden
    {
        get => this.List(nameof(this.TasksHidden)) ?? [];
        set => this.Set(nameof(this.TasksHidden), value);
    }

    /// <summary>A reminder plays the alert sound.</summary>
    public bool TasksRemindSound
    {
        get => this.Bool(nameof(this.TasksRemindSound), true);
        set => this.Set(nameof(this.TasksRemindSound), value);
    }

    /// <summary>A reminder opens the notch on the task.</summary>
    public bool TasksRemindOpen
    {
        get => this.Bool(nameof(this.TasksRemindOpen), true);
        set => this.Set(nameof(this.TasksRemindOpen), value);
    }
}

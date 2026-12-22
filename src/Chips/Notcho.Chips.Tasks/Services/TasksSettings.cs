using Notcho.Chips;

namespace Notcho.Services;

/// <summary>Tasks's settings, under the names they always had.</summary>
public sealed class TasksSettings : ChipSettings
{
    /// <summary>Never backed up: what you've made rather than chosen.</summary>
    static readonly HashSet<string> NotBackedUp = [nameof(Tasks), nameof(TasksLists)];

    /// <summary>Which list this computer's tab was left on.</summary>
    static readonly HashSet<string> ThisComputer = [nameof(TasksView)];

    public override IReadOnlySet<string> LocalKeys => NotBackedUp;

    public override IReadOnlySet<string> MachineKeys => ThisComputer;

    /// <summary>The tasks, as JSON (see <see cref="TasksService"/>).</summary>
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

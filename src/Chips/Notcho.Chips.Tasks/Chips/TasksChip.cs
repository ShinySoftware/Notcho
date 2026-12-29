using Notcho.Pages;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// Tasks: the person's lists and the smart ones over them (My Day, Important, Planned, All), typed in the quick entry popup;
/// steps, notes, due days, reminders and repeats; how many are left on the closed notch and the plate. Other chips put
/// things on it through <see cref="ITaskSink"/> (Meeting minutes' action items), and the Assistant reads and adds through
/// its tools.
/// </summary>
public sealed class TasksChip : NotchoChip
{
    public override string Id => "tasks";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddTasksChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<TasksSettings>();
        chip.Tab((sp, _) => new TasksTab(sp.GetRequiredService<TasksService>(), sp.GetRequiredService<TaskEntry>(), sp.GetRequiredService<TasksTabLocalized>(), sp.GetRequiredService<TasksChipLocalized>().Tasks, sp.GetRequiredService<TimeProvider>()), t =>
        {
            t.Id = "Tasks";
            t.Symbol = "checklist";
            t.Name = sp => sp.GetRequiredService<TasksChipLocalized>().Tasks;
            t.Keywords = sp => sp.GetRequiredService<TasksChipLocalized>().TasksKeywords;
            t.About = sp => sp.GetRequiredService<TasksChipLocalized>().TasksAbout;
            t.Group = TabGroup.Files;
            t.GroupOrder = 4;
            t.RebuildOn<TasksService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
        });
        chip.SettingsPage<TasksPage>();
        chip.Notch<TasksNotch>();
        chip.Item<TasksItem>();
        chip.Today<TasksToday>();
        chip.DayRecap<TasksRecap>();
        chip.AiTools<TasksAiTools>();
        // Reminders come on the minute, and checked-off tasks clear away on it.
        chip.Services.AddSingleton<TasksClock>();
        chip.Refresh<TasksClock>(TimeSpan.FromMinutes(1));
    }
}

/// <summary>
/// Typing a task, on the tab or in the popup, holds the panel open; done typing, it closes as usual. A reminder plays the alert and
/// pops the notch open on the task, as Settings says.
/// </summary>
sealed class TasksNotch(TaskEntry entry, TasksService tasks, TasksSettings settings, IPlatformShell shell) : NotchBehaviour
{
    /// <summary>How long a reminder holds the notch open.</summary>
    static readonly TimeSpan ReminderHold = TimeSpan.FromSeconds(10);

    public override void Attach(INotch notch)
    {
        this.On(h => entry.Closed += h, h => entry.Closed -= h, () => notch.CloseSoon());
        this.On(h => tasks.TypingChanged += h, h => tasks.TypingChanged -= h, () =>
        {
            if (!tasks.IsTyping)
                notch.CloseSoon();
        });
        this.On<TaskItem>(h => tasks.Reminding += h, h => tasks.Reminding -= h, _ =>
        {
            if (settings.TasksRemindSound)
                shell.PlayAlert();
            if (settings.TasksRemindOpen)
                notch.PopOpen("Tasks", ReminderHold);
        });
    }

    public override bool HoldsOpen(INotch notch) => entry.IsOpen || tasks.IsTyping;
}

/// <summary>How many tasks are left, on the closed notch and the plate (with the next one from Medium up).</summary>
sealed class TasksItem : NotchItem
{
    readonly TasksService tasks;
    readonly TasksChipLocalized l;

    public TasksItem(TasksService tasks, TasksChipLocalized l)
    {
        this.tasks = tasks;
        this.l = l;
        tasks.Changed += (_, _) => this.RaiseChanged();
    }

    public override string Id => "Tasks";
    public override string Name => this.l.ItemTasks;
    public override string Symbol => "checklist";
    public override Color Color => Ui.Orange;
    public override string Tab => "Tasks";
    public override int? PeekSettingsOrder => 15;
    public override int PeekOrder => 180;
    public override int? PlateSettingsOrder => 15;

    string? Next => this.tasks.Tasks.FirstOrDefault(t => !t.IsDone)?.Text;

    public override string Key => $"{this.tasks.Remaining}|{this.Next}";

    public override PeekPart? Peek(PeekKit kit)
        => this.tasks.Remaining > 0 ? PeekKit.BadgePart("checklist", Ui.Orange, PeekKit.Badged(this.tasks.Remaining), Ui.Text) : null;

    public override View? Plate(PlateKit kit)
    {
        var count = this.tasks.Remaining;
        if (count == 0)
            return null;
        var main = kit.Main(count > 99 ? "99+" : count.ToString());
        var sub = kit.Sub(this.Next ?? this.l.TasksLeft);
        sub.MaximumWidthRequest = kit.TitleWidth;
        var text = kit.M.TwoLines ? kit.Lines(main, sub) : kit.Row(main, kit.Sub(this.l.TasksLeft));
        return kit.Tile(this, kit.Row(kit.Symbol(this.Symbol, this.Color), text));
    }
}

/// <summary>The minute's reminders, and clean-up of checked-off tasks.</summary>
sealed class TasksClock(TasksService tasks) : IRefreshable
{
    public Task RefreshAsync(CancellationToken ct)
    {
        tasks.Prune();
        tasks.RemindDue();
        return Task.CompletedTask;
    }
}

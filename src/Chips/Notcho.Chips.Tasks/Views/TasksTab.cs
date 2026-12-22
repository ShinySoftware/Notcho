using System.Globalization;
using Notcho.Chips;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// The task list: a circle to check each one off (it's struck through, and cleared away a day later), when it's due (a
/// pill, red once it's overdue, or a calendar to give it a day), a cross to delete it, and a button that opens the quick
/// entry popup to type new ones - the notch itself never takes the keyboard. The pill or the calendar opens the days and
/// times to pick from under the task.
/// </summary>
sealed class TasksTab : VerticalStackLayout
{
    /// <summary>Rows shown before the list scrolls, so a long list doesn't push the panel off the screen. Dragging the panel taller shows more.</summary>
    const int RowsBeforeScrolling = 7;
    const double RowHeight = 30;

    /// <summary>The times offered once a task has a day: the morning, midday, the afternoon, the end of the day, the evening.</summary>
    static readonly TimeOnly[] Times = [new(9, 0), new(12, 0), new(15, 0), new(17, 0), new(20, 0)];

    readonly TasksTabLocalized l;
    readonly CultureInfo culture = CultureInfo.CurrentCulture;
    readonly DateTime now;

    public TasksTab(TasksService tasks, Action addTask, TasksTabLocalized l, TimeProvider time)
    {
        this.l = l;
        this.now = time.GetLocalNow().DateTime;
        this.Spacing = 8;
        var list = tasks.Tasks;

        var remaining = tasks.Remaining;
        this.Children.Add(new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children =
            {
                Ui.Caption(remaining switch
                {
                    0 when list.Count > 0 => l.AllDone,
                    0 => l.Tasks,
                    1 => l.OneToDo,
                    _ => l.ToDoFormat(remaining)
                }).CenteredVertically().At(column: 0),
                Ui.Chip(l.Add, addTask, selected: true, tint: Ui.Blue, symbol: "plus").At(column: 1)
            }
        });

        if (list.Count == 0)
        {
            this.Children.Add(Ui.Card(
                Ui.Label(l.NothingToDo, 12, color: Ui.Secondary).Centered(),
                new Thickness(12, 20)));
            return;
        }

        var rows = new VerticalStackLayout { Spacing = 0 };
        foreach (var task in list)
        {
            rows.Children.Add(this.Row(tasks, task));
            if (tasks.Picking == task.Id && !task.IsDone)
                rows.Children.Add(this.Picker(tasks, task));
        }

        View content = rows;
        if (list.Count > RowsBeforeScrolling)
            content = GrowingList.Attach(this, rows, RowsBeforeScrolling * RowHeight);
        this.Children.Add(Ui.Card(content, new Thickness(6, 4)));

        if (list.Any(t => t.IsDone))
            this.Children.Add(Ui.Label(l.CheckedOffClear, 10, color: Ui.Tertiary));
    }

    View Row(TasksService tasks, TaskItem task)
    {
        var text = Ui.Label(task.Text, 13, color: task.IsDone ? Ui.Tertiary : Ui.Text);
        text.VerticalOptions = LayoutOptions.Center;
        text.LineBreakMode = LineBreakMode.TailTruncation;
        text.MaxLines = 1;
        if (task.IsDone)
            text.TextDecorations = TextDecorations.Strikethrough;

        return new Grid
        {
            HeightRequest = RowHeight,
            ColumnSpacing = 4,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto)],
            Children =
            {
                Ui.SymbolButton(
                    task.IsDone ? "checkmark.circle.fill" : "circle",
                    () => tasks.Toggle(task.Id),
                    14,
                    task.IsDone ? Ui.Green : Ui.Secondary,
                    task.IsDone ? this.l.NotDone : this.l.Done,
                    padding: new Thickness(4)
                ).At(column: 0),
                text.At(column: 1),
                this.DueButton(tasks, task).At(column: 2),
                Ui.SymbolButton("xmark", () => tasks.Delete(task.Id), 9, Ui.Tertiary, this.l.Delete, padding: new Thickness(5)).At(column: 3)
            }
        };
    }

    /// <summary>When it's due as a pill, red once it's gone by; or a calendar to give it a day. Either opens the choices.</summary>
    View DueButton(TasksService tasks, TaskItem task)
    {
        if (task.IsDone)
            return new ContentView();
        if (task.Due is not { } due)
            return Ui.SymbolButton("calendar.badge.plus", () => tasks.PickDue(task.Id), 11, tasks.Picking == task.Id ? Ui.Blue : Ui.Tertiary, this.l.SetDue, padding: new Thickness(5));

        var overdue = TaskDue.IsOverdue(due, task.At, this.now);
        var said = TaskDue.Say(due, task.At, DateOnly.FromDateTime(this.now), this.culture, this.l.Today, this.l.Tomorrow, this.l.Yesterday);
        var tint = overdue ? Ui.Red : due == DateOnly.FromDateTime(this.now) ? Ui.Orange : Ui.Blue;
        var pill = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 6 },
            BackgroundColor = tint.WithAlpha(0.18f),
            Padding = new Thickness(6, 1),
            VerticalOptions = LayoutOptions.Center,
            Content = Ui.Label(said, 10, bold: true, color: tint)
        }.Pressable(() => tasks.PickDue(task.Id));
        SemanticProperties.SetDescription(pill, this.l.DueFormat(said));
        return pill;
    }

    /// <summary>The days to pick from (none, today, tomorrow and the five after), then, once it has one, the times.</summary>
    View Picker(TasksService tasks, TaskItem task)
    {
        var today = DateOnly.FromDateTime(this.now);
        var days = new List<View>
        {
            Ui.Chip(this.l.NoDate, () => tasks.SetDue(task.Id, null, null), selected: task.Due == null, tint: Ui.Secondary),
            Ui.Chip(this.l.Today, () => tasks.SetDue(task.Id, today, task.At), selected: task.Due == today, tint: Ui.Orange),
            Ui.Chip(this.l.Tomorrow, () => tasks.SetDue(task.Id, today.AddDays(1), task.At), selected: task.Due == today.AddDays(1), tint: Ui.Blue)
        };
        foreach (var ahead in Enumerable.Range(2, 5))
        {
            var day = today.AddDays(ahead);
            days.Add(Ui.Chip(day.ToString("ddd d", this.culture), () => tasks.SetDue(task.Id, day, task.At), selected: task.Due == day, tint: Ui.Blue));
        }
        var picker = new VerticalStackLayout { Spacing = 6, Padding = new Thickness(28, 2, 4, 8), Children = { SettingsKit.ChipRows(days, Ui.ContentWidth - 60) } };

        if (task.Due is { } due)
        {
            var times = new List<View> { Ui.Chip(this.l.AnyTime, () => tasks.SetDue(task.Id, due, null), selected: task.At == null, tint: Ui.Secondary) };
            times.AddRange(Times.Select(at => Ui.Chip(at.ToString(this.culture.DateTimeFormat.ShortTimePattern, this.culture), () => tasks.SetDue(task.Id, due, at), selected: task.At == at, tint: Ui.Teal)));
            picker.Children.Add(SettingsKit.ChipRows(times, Ui.ContentWidth - 60));
        }
        return picker;
    }
}

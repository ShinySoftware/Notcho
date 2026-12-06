using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// The task list: a circle to check each one off (it's struck through, and cleared away a day later), a
/// cross to delete it, and a button that opens the quick entry popup to type new ones - the notch
/// itself never takes the keyboard.
/// </summary>
sealed class TasksTab : VerticalStackLayout
{
    /// <summary>Rows shown before the list scrolls, so a long list doesn't push the panel off the screen. Dragging the panel taller shows more.</summary>
    const int RowsBeforeScrolling = 7;
    const double RowHeight = 30;

    readonly TasksTabLocalized l;

    public TasksTab(TasksService tasks, Action addTask, TasksTabLocalized l)
    {
        this.l = l;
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
            rows.Children.Add(this.Row(tasks, task));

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
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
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
                Ui.SymbolButton("xmark", () => tasks.Delete(task.Id), 9, Ui.Tertiary, this.l.Delete, padding: new Thickness(5)).At(column: 2)
            }
        };
    }
}

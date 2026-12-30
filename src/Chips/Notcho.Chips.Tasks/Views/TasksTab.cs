using System.Globalization;
using Notcho.Chips;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// The task lists. Along the top, what's shown and how many are left, then search and sort; under them the lists to pick
/// from, the smart ones (My Day, Important, Planned, All) first, then the person's own and a button for a new one; then a
/// box to add a task. Each task has a circle to check it off, its star, and when it's due (a pill, red once it's overdue);
/// a line under its text says what else it has. A click on it opens it in full: its name to change, its steps, its note,
/// My Day, when it's due, a reminder, a repeat, its list and deleting. My Day suggests what's due or left from before;
/// what's checked off folds away under Completed. Text is typed in boxes on the tab (<see cref="TaskBox"/>); where the
/// panel can't take the keyboard (Linux on Wayland itself) an Add button and the chips open the quick entry popup instead.
/// </summary>
sealed class TasksTab : VerticalStackLayout
{
    /// <summary>Rows shown before the list scrolls, so a long list doesn't push the panel off the screen. Dragging the panel taller shows more.</summary>
    const int RowsBeforeScrolling = 7;
    const double RowHeight = 34;

    /// <summary>What's opened under a task is indented past its circle, and its chips wrap at what's left.</summary>
    const double Indent = 28;
    static double ChipWidth => Ui.ContentWidth - 60;

    /// <summary>The times offered once a task has a day: the morning, midday, the afternoon, the end of the day, the evening.</summary>
    static readonly TimeOnly[] Times = [new(9, 0), new(12, 0), new(15, 0), new(17, 0), new(20, 0)];

    const string AddKey = "add";
    const string SearchKey = "search";
    const string NewListKey = "list.new";
    const string RenameListKey = "list.rename";

    /// <summary>Text is typed on the tab where the panel can be; elsewhere the panel can't take the keyboard, and the popup asks.</summary>
    static bool Inline => Ui.Platform.CanTypeInPanel;

    readonly TasksService tasks;
    readonly TaskEntry entry;
    readonly TasksTabLocalized l;
    readonly string firstListName;
    readonly CultureInfo culture = CultureInfo.CurrentCulture;
    readonly DateTime now;
    readonly DateOnly today;
    readonly string view;

    public TasksTab(TasksService tasks, TaskEntry entry, TasksTabLocalized l, string firstListName, TimeProvider time)
    {
        this.tasks = tasks;
        this.entry = entry;
        this.l = l;
        this.firstListName = firstListName;
        this.now = time.GetLocalNow().DateTime;
        this.today = DateOnly.FromDateTime(this.now);
        this.view = tasks.View;
        this.Spacing = 8;

        var searching = tasks.Search != null;
        var toDo = searching ? tasks.Found.Where(t => !t.IsDone).ToList() : tasks.ToDo(this.view);
        var done = searching ? tasks.Found.Where(t => t.IsDone).ToList() : tasks.Done(this.view);

        this.Children.Add(this.Header(toDo.Count, done.Count));
        if (tasks.ShowingSort)
            this.Children.Add(this.SortChoices());
        if (Inline && (searching || tasks.Asking == SearchKey))
            this.Children.Add(this.SearchBox());
        else if (searching)
            this.Children.Add(this.SearchBar(tasks.Search!));
        else
            this.Children.Add(this.ViewChips());
        if (!searching && tasks.Asking == NewListKey)
            this.Children.Add(new TaskBox(tasks, NewListKey, l.ListPrompt, null, tasks.AddList, symbol: "list.bullet"));
        if (!searching && tasks.EditingList && TaskViews.ListOf(this.view) is { } listId && tasks.ListNamed(listId) is { } list)
            this.Children.Add(this.ListOptions(list));
        if (Inline && !searching)
            this.Children.Add(new TaskBox(tasks, AddKey, l.AddPrompt, null, typed => tasks.Add(typed, this.view), keepGoing: true, symbol: "plus"));

        var rows = new VerticalStackLayout { Spacing = 0 };
        var count = 0;
        if (this.view == TaskViews.Planned && !searching)
        {
            foreach (var group in toDo.GroupBy(t => TaskRules.PlannedOf(t.Due!.Value, this.today)).OrderBy(g => g.Key))
            {
                rows.Children.Add(this.GroupCaption(this.PlannedName(group.Key), group.Key == TaskPlanned.Earlier ? Ui.Red : Ui.Secondary));
                count += this.AddRows(rows, group);
            }
        }
        else
            count += this.AddRows(rows, toDo);

        if (this.view == TaskViews.MyDay && !searching)
            count += this.AddSuggestions(rows);

        if (done.Count > 0)
        {
            rows.Children.Add(this.Fold(l.CompletedFormat(done.Count), tasks.ShowingDone, tasks.ShowDone, "tasks.completed"));
            if (tasks.ShowingDone)
                count += this.AddRows(rows, done);
        }

        if (toDo.Count == 0 && done.Count == 0 && rows.Children.Count == 0)
        {
            this.Children.Add(Ui.Card(Ui.Label(this.Empty(searching), 12, color: Ui.Secondary).Centered(), new Thickness(12, 20)));
            return;
        }

        if (toDo.Count == 0)
            rows.Children.Insert(0, Ui.Label(searching ? l.NothingFound : l.AllDone, 12, color: Ui.Secondary).Centered());

        View content = rows;
        if (count > RowsBeforeScrolling)
            content = GrowingList.Attach(this, rows, RowsBeforeScrolling * RowHeight);
        this.Children.Add(Ui.Card(content, new Thickness(6, 4)));

        if (done.Count > 0 && this.ClearNote() is { } note)
            this.Children.Add(Ui.Label(note, 10, color: Ui.Tertiary));
    }

    #region The top

    View Header(int toDo, int done)
    {
        var title = this.tasks.Search != null ? this.l.Search : this.ViewName(this.view);
        var said = toDo switch
        {
            0 when done > 0 => this.l.AllDone,
            0 => null,
            1 => this.l.OneToDo,
            _ => this.l.ToDoFormat(toDo)
        };
        return new Grid
        {
            ColumnSpacing = 4,
            ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto)],
            Children =
            {
                Ui.Caption(said == null ? title : title + " · " + said).CenteredVertically().At(column: 0),
                Ui.SymbolButton("magnifyingglass", () => this.Type(SearchKey, this.l.SearchPrompt, this.tasks.Search, this.tasks.SetSearch), 12, this.tasks.Asking == SearchKey ? Ui.Blue : Ui.Secondary, this.l.Search, padding: new Thickness(6)).Named("tasks.search").CenteredVertically().At(column: 1),
                Ui.SymbolButton("line.3.horizontal", this.tasks.ShowSort, 12, this.tasks.ShowingSort ? Ui.Blue : Ui.Secondary, this.l.Sort, padding: new Thickness(6)).Named("tasks.sort").CenteredVertically().At(column: 2),
                // Where the panel takes typing, the box under the lists adds them.
                Inline ? new ContentView() : Chip(this.l.Add, this.entry.Show, selected: true, tint: Ui.Blue, symbol: "plus").Named("tasks.add").At(column: 3)
            }
        };
    }

    /// <summary>The search typed on the tab: Return finds, Clear goes back to the lists.</summary>
    View SearchBox()
        => new Grid
        {
            ColumnSpacing = 6,
            ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)],
            Children =
            {
                new TaskBox(this.tasks, SearchKey, this.l.SearchPrompt, this.tasks.Search, this.tasks.SetSearch, symbol: "magnifyingglass").At(column: 0),
                Chip(this.l.ClearSearch, () =>
                {
                    this.tasks.Ask(null);
                    this.tasks.SetSearch(null);
                }, symbol: "xmark").Named("tasks.search.clear").At(column: 1)
            }
        };

    View SortChoices()
    {
        (TaskSort Sort, string Text)[] sorts =
        [
            (TaskSort.Due, this.l.SortDue), (TaskSort.Importance, this.l.SortImportance),
            (TaskSort.Alphabetical, this.l.SortAlphabetical), (TaskSort.Created, this.l.SortCreated)
        ];
        return SettingsKit.ChipRows(sorts.Select(s => Chip(s.Text, () => this.tasks.SetSort(s.Sort), selected: this.tasks.Sort == s.Sort, tint: Ui.Teal)), Ui.ContentWidth);
    }

    View SearchBar(string search)
        => new Grid
        {
            ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)],
            Children =
            {
                Ui.Label(this.l.FoundFormat(search), 12, color: Ui.Secondary).CenteredVertically().At(column: 0),
                Chip(this.l.ClearSearch, () => this.tasks.SetSearch(null), symbol: "xmark").Named("tasks.search.clear").At(column: 1)
            }
        };

    /// <summary>The smart lists Settings shows, then the person's lists, each with how many are left, and New list.</summary>
    View ViewChips()
    {
        var chips = new List<View>();
        foreach (var smart in this.tasks.SmartViews)
        {
            var (symbol, tint) = SmartLook(smart);
            chips.Add(this.ViewChip(smart, this.ViewName(smart), symbol, tint));
        }
        foreach (var list in this.tasks.Lists)
            chips.Add(this.ViewChip(TaskViews.Of(list.Id), this.tasks.NameOf(list, this.firstListName), "list.bullet", TaskLists.ColourOf(list)));
        chips.Add(Sized(Ui.SymbolButton("plus", () => this.Type(NewListKey, this.l.ListPrompt, null, this.tasks.AddList), 11, this.tasks.Asking == NewListKey ? Ui.Blue : Ui.Secondary, this.l.NewList, background: Ui.Raised, padding: new Thickness(8, 7)), 11, 8).Named("tasks.list.new"));
        return SettingsKit.ChipRows(chips, Ui.ContentWidth);
    }

    View ViewChip(string view, string name, string symbol, Color tint)
    {
        var count = this.tasks.Count(view);
        var text = count > 0 ? $"{name} {count}" : name;
        var picked = view == this.view;
        // A list of the person's own: a second press on it opens its options.
        Action tapped = picked && TaskViews.ListOf(view) != null ? this.tasks.EditList : () => this.tasks.SetView(view);
        return Chip(text, tapped, selected: picked, tint: tint, symbol: symbol, id: "tasks.view").Named(TaskViews.ListOf(view) == null ? "tasks.view." + view : "tasks.view.list");
    }

    /// <summary>A list's name, colour and Delete (twice), opened by pressing the list it shows again.</summary>
    View ListOptions(TaskList list)
    {
        var chips = new List<View>
        {
            Chip(this.l.RenameList, () => this.Type(RenameListKey, this.l.ListPrompt, this.tasks.NameOf(list, this.firstListName), name => this.tasks.RenameList(list.Id, name)), selected: this.tasks.Asking == RenameListKey, tint: Ui.Blue, symbol: "pencil").Named("tasks.list.rename")
        };
        for (var i = 0; i < TaskLists.Colours.Length; i++)
        {
            var colour = i;
            var size = list.Colour == colour ? 16 : 12;
            chips.Add(Sized(Ui.SymbolButton("circle.fill", () => this.tasks.SetListColour(list.Id, colour), size, TaskLists.Colours[i], padding: new Thickness(4)), size, 4).Named("tasks.list.colour"));
        }
        if (list.Id != TaskLists.Default)
        {
            var confirming = this.tasks.Confirming == list.Id;
            var count = this.tasks.Tasks.Count(t => t.List == list.Id);
            chips.Add(Chip(confirming ? this.l.ConfirmDeleteListFormat(count) : this.l.DeleteList, () =>
            {
                if (this.tasks.Confirm(list.Id))
                    this.tasks.DeleteList(list.Id);
            }, selected: confirming, tint: Ui.Red, symbol: "trash").Named("tasks.list.delete"));
        }
        var options = new VerticalStackLayout { Spacing = 8, Children = { SettingsKit.ChipRows(chips, Ui.ContentWidth - 20) } };
        if (this.tasks.Asking == RenameListKey)
            options.Children.Add(new TaskBox(this.tasks, RenameListKey, this.l.ListPrompt, this.tasks.NameOf(list, this.firstListName), name => this.tasks.RenameList(list.Id, name), symbol: "pencil"));
        return Ui.Card(options, new Thickness(10, 8));
    }

    #endregion

    #region The rows

    int AddRows(VerticalStackLayout rows, IEnumerable<TaskItem> list)
    {
        var count = 0;
        foreach (var task in list)
        {
            rows.Children.Add(this.Row(task));
            count++;
            if (this.tasks.Opened == task.Id && !task.IsDone)
                rows.Children.Add(this.Details(task));
        }
        return count;
    }

    View Row(TaskItem task, bool suggested = false)
    {
        var text = Ui.Label(task.Text, 13, color: task.IsDone ? Ui.Tertiary : Ui.Text);
        text.LineBreakMode = LineBreakMode.TailTruncation;
        text.MaxLines = 1;
        if (task.IsDone)
            text.TextDecorations = TextDecorations.Strikethrough;
        var words = new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center, Children = { text } };
        if (this.Meta(task) is { } meta)
            words.Children.Add(meta);

        var opens = new Border { StrokeThickness = 0, BackgroundColor = Colors.Transparent, Padding = new Thickness(2, 3), Content = words }
            .Pressable(() => this.tasks.Open(task.Id))
            .Named("tasks.task");

        var grid = new Grid
        {
            MinimumHeightRequest = RowHeight - 4,
            ColumnSpacing = 2,
            ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto), new(GridLength.Auto), new(GridLength.Auto)],
            BackgroundColor = this.tasks.Opened == task.Id ? Ui.Raised.WithAlpha(0.6f) : Colors.Transparent,
            Children =
            {
                Ui.SymbolButton(
                    task.IsDone ? "checkmark.circle.fill" : "circle",
                    () => this.tasks.Toggle(task.Id),
                    14,
                    task.IsDone ? Ui.Green : task.Important ? Ui.Yellow : Ui.Secondary,
                    task.IsDone ? this.l.NotDone : this.l.Done,
                    padding: new Thickness(4)
                ).Named("tasks.check").CenteredVertically().At(column: 0),
                opens.At(column: 1),
                this.DuePill(task).At(column: 2)
            }
        };

        if (suggested)
            grid.Children.Add(Ui.SymbolButton("plus", () => this.tasks.ToggleMyDay(task.Id), 11, Ui.Blue, this.l.AddToMyDay, padding: new Thickness(6)).Named("tasks.suggestion.add").CenteredVertically().At(column: 4));
        else if (task.IsDone)
            grid.Children.Add(Ui.SymbolButton("xmark", () => this.tasks.Delete(task.Id), 9, Ui.Tertiary, this.l.Delete, padding: new Thickness(6)).Named("tasks.delete").CenteredVertically().At(column: 4));
        else
            grid.Children.Add(Ui.SymbolButton(task.Important ? "star.fill" : "star", () => this.tasks.ToggleImportant(task.Id), 12, task.Important ? Ui.Yellow : Ui.Tertiary, task.Important ? this.l.NotImportant : this.l.MarkImportant, padding: new Thickness(6)).Named("tasks.star").CenteredVertically().At(column: 3));
        return grid;
    }

    /// <summary>
    /// The small line under a task: its list (where several lists show together), My Day, its steps done of all of them,
    /// and a symbol each for a note, a reminder still to come and a repeat. Null when there's nothing to say.
    /// </summary>
    View? Meta(TaskItem task)
    {
        var line = new HorizontalStackLayout { Spacing = 5 };
        void Add(string? symbol, string? text, Color? tint = null)
        {
            if (symbol != null)
                line.Children.Add(Ui.Symbol(symbol, 9, tint ?? Ui.Tertiary).CenteredVertically());
            if (text != null)
                line.Children.Add(Ui.Label(text, 10, color: tint ?? Ui.Tertiary).CenteredVertically());
        }

        var several = TaskViews.ListOf(this.view) == null || this.tasks.Search != null;
        if (several && this.tasks.Lists.Count > 1 && this.tasks.ListNamed(task.List) is { } list)
            Add(null, this.tasks.NameOf(list, this.firstListName), TaskLists.ColourOf(list));
        if (task.MyDay == this.today && this.view != TaskViews.MyDay)
            Add("sun.max.fill", this.l.MyDay);
        if (task.Steps.Count > 0)
            Add("checklist", this.l.StepsFormat(task.Steps.Count(s => s.Done), task.Steps.Count));
        if (task.Notes != null)
            Add("text.alignleft", null);
        if (task.Remind is { } remind && !task.Reminded && !task.IsDone)
            Add("bell.fill", this.When(DateOnly.FromDateTime(remind), TimeOnly.FromDateTime(remind)));
        if (task.Repeat != TaskRepeat.Never)
            Add("arrow.triangle.2.circlepath", null);
        return line.Children.Count == 0 ? null : line;
    }

    /// <summary>When it's due as a pill, red once it's gone by, which opens the task; nothing for a task with no day.</summary>
    View DuePill(TaskItem task)
    {
        if (task.IsDone || task.Due is not { } due)
            return new ContentView();

        var overdue = TaskDue.IsOverdue(due, task.At, this.now);
        var said = this.When(due, task.At);
        var tint = overdue ? Ui.Red : due == this.today ? Ui.Orange : Ui.Blue;
        var pill = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 6 },
            BackgroundColor = tint.WithAlpha(0.18f),
            Padding = new Thickness(6, 1),
            VerticalOptions = LayoutOptions.Center,
            Content = Ui.Label(said, 10, bold: true, color: tint)
        }.Pressable(() => this.tasks.Open(task.Id)).Named("tasks.due");
        SemanticProperties.SetDescription(pill, this.l.DueFormat(said));
        return pill;
    }

    string When(DateOnly day, TimeOnly? at) => TaskDue.Say(day, at, this.today, this.culture, this.l.Today, this.l.Tomorrow, this.l.Yesterday);

    View GroupCaption(string text, Color tint)
        => new ContentView { Padding = new Thickness(6, 8, 0, 2), Content = Ui.Label(text, 10, bold: true, color: tint) };

    /// <summary>A heading that folds what's under it away (Completed, Suggestions).</summary>
    View Fold(string text, bool open, Action tapped, string name)
    {
        var row = new HorizontalStackLayout
        {
            Spacing = 5,
            Children =
            {
                Ui.Symbol(open ? "chevron.down" : "chevron.right", 9, Ui.Secondary).CenteredVertically(),
                Ui.Label(text, 11, bold: true, color: Ui.Secondary).CenteredVertically()
            }
        };
        return new Border { StrokeThickness = 0, BackgroundColor = Colors.Transparent, Padding = new Thickness(6, 8, 6, 4), Content = row }
            .Pressable(tapped)
            .Named(name);
    }

    int AddSuggestions(VerticalStackLayout rows)
    {
        var suggestions = this.tasks.Suggestions;
        if (suggestions.Count == 0)
            return 0;
        rows.Children.Add(this.Fold(this.l.SuggestionsFormat(suggestions.Count), this.tasks.ShowingSuggestions, this.tasks.ShowSuggestions, "tasks.suggestions"));
        if (!this.tasks.ShowingSuggestions)
            return 0;
        foreach (var task in suggestions)
            rows.Children.Add(this.Row(task, suggested: true));
        return suggestions.Count;
    }

    #endregion

    #region A task opened

    /// <summary>Everything about a task, under its row.</summary>
    View Details(TaskItem task)
    {
        var details = new VerticalStackLayout { Spacing = 6, Padding = new Thickness(Indent, 4, 4, 10) };
        // Where the panel takes typing, its name is a box: Return renames it.
        if (Inline)
            details.Children.Add(new TaskBox(this.tasks, "rename:" + task.Id, this.l.RenamePrompt, task.Text, t => this.tasks.Rename(task.Id, t), symbol: "pencil"));

        var confirming = this.tasks.Confirming == task.Id;
        var actions = new List<View>
        {
            Chip(this.l.MyDay, () => this.tasks.ToggleMyDay(task.Id), selected: task.MyDay == this.today, tint: Ui.Yellow, symbol: "sun.max.fill").Named("tasks.myday")
        };
        if (!Inline)
        {
            actions.Add(Chip(this.l.AddStep, () => this.entry.Ask(this.l.StepPrompt, null, s => this.tasks.AddStep(task.Id, s)), symbol: "plus").Named("tasks.step.add"));
            actions.Add(Chip(this.l.Notes, () => this.entry.Ask(this.l.NotesPrompt, task.Notes, n => this.tasks.SetNotes(task.Id, n)), symbol: "text.alignleft").Named("tasks.notes"));
            actions.Add(Chip(this.l.Rename, () => this.entry.Ask(this.l.RenamePrompt, task.Text, t => this.tasks.Rename(task.Id, t)), symbol: "pencil").Named("tasks.rename"));
        }
        actions.Add(Chip(confirming ? this.l.ConfirmDelete : this.l.Delete, () =>
        {
            if (this.tasks.Confirm(task.Id))
                this.tasks.Delete(task.Id);
        }, selected: confirming, tint: Ui.Red, symbol: "trash").Named("tasks.delete"));
        details.Children.Add(SettingsKit.ChipRows(actions, ChipWidth));

        foreach (var step in task.Steps)
            details.Children.Add(this.Step(task, step));
        if (Inline)
        {
            details.Children.Add(new TaskBox(this.tasks, "step:" + task.Id, this.l.StepPrompt, null, s => this.tasks.AddStep(task.Id, s), keepGoing: true, symbol: "plus", size: 12));
            details.Children.Add(new Grid
            {
                ColumnSpacing = 2,
                ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)],
                Children =
                {
                    new TaskBox(this.tasks, "notes:" + task.Id, this.l.NotesPrompt, task.Notes, n => this.tasks.SetNotes(task.Id, n), symbol: "text.alignleft", size: 12).At(column: 0),
                    task.Notes == null
                        ? new ContentView()
                        : Ui.SymbolButton("xmark", () => this.tasks.SetNotes(task.Id, null), 8, Ui.Tertiary, this.l.RemoveNote, padding: new Thickness(5)).Named("tasks.notes.remove").CenteredVertically().At(column: 1)
                }
            });
        }
        else if (task.Notes is { } notes)
        {
            var note = Ui.Label(notes, 11, color: Ui.Secondary);
            note.MaxLines = 4;
            note.LineBreakMode = LineBreakMode.TailTruncation;
            details.Children.Add(new Grid
            {
                ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)],
                Children =
                {
                    note.At(column: 0),
                    Ui.SymbolButton("xmark", () => this.tasks.SetNotes(task.Id, null), 8, Ui.Tertiary, this.l.RemoveNote, padding: new Thickness(5)).Named("tasks.notes.remove").At(column: 1)
                }
            });
        }

        details.Children.Add(this.Caption(this.l.WhenDue));
        details.Children.Add(this.DueDays(task));
        if (task.Due is { } due)
        {
            var times = new List<View> { Chip(this.l.AnyTime, () => this.tasks.SetDue(task.Id, due, null), selected: task.At == null, tint: Ui.Secondary) };
            times.AddRange(Times.Select(at => Chip(this.Time(at), () => this.tasks.SetDue(task.Id, due, at), selected: task.At == at, tint: Ui.Teal)));
            details.Children.Add(SettingsKit.ChipRows(times, ChipWidth));
        }

        details.Children.Add(this.Caption(this.l.RemindMe));
        details.Children.Add(this.Reminders(task));

        details.Children.Add(this.Caption(this.l.Repeat));
        (TaskRepeat Repeat, string Text)[] repeats =
        [
            (TaskRepeat.Never, this.l.Never), (TaskRepeat.Daily, this.l.Daily), (TaskRepeat.Weekdays, this.l.Weekdays),
            (TaskRepeat.Weekly, this.l.Weekly), (TaskRepeat.Monthly, this.l.Monthly), (TaskRepeat.Yearly, this.l.Yearly)
        ];
        details.Children.Add(SettingsKit.ChipRows(repeats.Select(r => Chip(r.Text, () => this.tasks.SetRepeat(task.Id, r.Repeat), selected: task.Repeat == r.Repeat, tint: r.Repeat == TaskRepeat.Never ? Ui.Secondary : Ui.Purple)), ChipWidth));

        if (this.tasks.Lists.Count > 1)
        {
            details.Children.Add(this.Caption(this.l.List));
            details.Children.Add(SettingsKit.ChipRows(this.tasks.Lists.Select(list =>
                Chip(this.tasks.NameOf(list, this.firstListName), () => this.tasks.Move(task.Id, list.Id), selected: task.List == list.Id, tint: TaskLists.ColourOf(list), id: "tasks.move").Named("tasks.move")), ChipWidth));
        }
        return details;
    }

    View Step(TaskItem task, TaskStep step)
    {
        var text = Ui.Label(step.Text, 12, color: step.Done ? Ui.Tertiary : Ui.Text);
        text.LineBreakMode = LineBreakMode.TailTruncation;
        text.MaxLines = 1;
        if (step.Done)
            text.TextDecorations = TextDecorations.Strikethrough;
        return new Grid
        {
            ColumnSpacing = 2,
            ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)],
            Children =
            {
                Ui.SymbolButton(step.Done ? "checkmark.circle.fill" : "circle", () => this.tasks.ToggleStep(task.Id, step.Id), 11, step.Done ? Ui.Green : Ui.Secondary, step.Done ? this.l.NotDone : this.l.Done, padding: new Thickness(3)).Named("tasks.step.check").At(column: 0),
                text.CenteredVertically().At(column: 1),
                Ui.SymbolButton("xmark", () => this.tasks.DeleteStep(task.Id, step.Id), 8, Ui.Tertiary, this.l.Delete, padding: new Thickness(5)).Named("tasks.step.delete").At(column: 2)
            }
        };
    }

    /// <summary>The days to pick from: none, today, tomorrow and the five after, and any other typed.</summary>
    View DueDays(TaskItem task)
    {
        var days = new List<View>
        {
            Chip(this.l.NoDate, () => this.tasks.SetDue(task.Id, null, null), selected: task.Due == null, tint: Ui.Secondary),
            Chip(this.l.Today, () => this.tasks.SetDue(task.Id, this.today, task.At), selected: task.Due == this.today, tint: Ui.Orange),
            Chip(this.l.Tomorrow, () => this.tasks.SetDue(task.Id, this.today.AddDays(1), task.At), selected: task.Due == this.today.AddDays(1), tint: Ui.Blue)
        };
        foreach (var ahead in Enumerable.Range(2, 5))
        {
            var day = this.today.AddDays(ahead);
            days.Add(Chip(day.ToString("ddd d", this.culture), () => this.tasks.SetDue(task.Id, day, task.At), selected: task.Due == day, tint: Ui.Blue));
        }
        // A day further off, shown with the rest once it's picked.
        var other = task.Due is { } due && (due < this.today || due > this.today.AddDays(6));
        var key = "due:" + task.Id;
        void Typed(string typed)
        {
            if (TaskRules.ReadWhen(typed, this.now, this.culture) is { } when)
                this.tasks.SetDue(task.Id, when.Day, when.At ?? task.At);
        }
        days.Add(Chip(other ? this.When(task.Due!.Value, null) : this.l.OtherDay, () => this.Type(key, this.l.WhenPrompt, null, Typed), selected: other || this.tasks.Asking == key, tint: Ui.Blue, symbol: "calendar", id: "tasks.due.other").Named("tasks.due.other"));
        return this.WithBox(SettingsKit.ChipRows(days, ChipWidth), key, Typed);
    }

    /// <summary>None, a few hours from now, tomorrow and next week in the morning, when it's due, and any other typed.</summary>
    View Reminders(TaskItem task)
    {
        var choices = new List<(DateTime At, string Text)>();
        if (TaskRules.LaterToday(this.now) is { } later)
            choices.Add((later, this.l.LaterTodayFormat(this.Time(TimeOnly.FromDateTime(later)))));
        var morning = TaskRules.TomorrowMorning(this.now);
        choices.Add((morning, this.l.Tomorrow + " " + this.Time(TimeOnly.FromDateTime(morning))));
        choices.Add((TaskRules.NextWeek(this.now), this.l.NextWeek));
        if (task.Due is { } due && task.At is { } at && due.ToDateTime(at) > this.now)
            choices.Add((due.ToDateTime(at), this.l.WhenItsDue));

        var chips = new List<View> { Chip(this.l.NoReminder, () => this.tasks.SetRemind(task.Id, null), selected: task.Remind == null, tint: Ui.Secondary) };
        chips.AddRange(choices.Select(c => Chip(c.Text, () => this.tasks.SetRemind(task.Id, c.At), selected: task.Remind == c.At, tint: Ui.Pink, id: "tasks.remind").Named("tasks.remind")));

        var other = task.Remind is { } remind && !choices.Any(c => c.At == remind);
        var key = "remind:" + task.Id;
        void Typed(string typed)
        {
            if (TaskRules.ReadWhen(typed, this.now, this.culture) is { } when)
                this.tasks.SetRemind(task.Id, when.Day.ToDateTime(when.At ?? TaskRules.Morning));
        }
        chips.Add(Chip(other ? this.When(DateOnly.FromDateTime(task.Remind!.Value), TimeOnly.FromDateTime(task.Remind.Value)) : this.l.OtherDay, () => this.Type(key, this.l.WhenPrompt, null, Typed), selected: other || this.tasks.Asking == key, tint: Ui.Pink, symbol: "bell.fill", id: "tasks.remind.other").Named("tasks.remind.other"));
        return this.WithBox(SettingsKit.ChipRows(chips, ChipWidth), key, Typed);
    }

    /// <summary>
    /// A chip as wide as its text, as <see cref="SettingsKit.ChipRows"/> packs them by their width: one without a width
    /// counted as narrower than it was, and the rows ran past the tab's edge.
    /// </summary>
    static View Chip(string text, Action tapped, bool selected = false, Color? tint = null, string? symbol = null, string? id = null)
    {
        var chip = Ui.Chip(text, tapped, selected, tint, symbol, id: id);
        chip.WidthRequest = Math.Ceiling(Ui.Platform.TextWidth(text, 12, bold: true)) + 24 + (symbol != null ? 16 : 0);
        return chip;
    }

    /// <summary>A symbol button in a row of chips, with the width it takes there.</summary>
    static View Sized(Border button, double size, double padding)
    {
        button.WidthRequest = Ui.SymbolBox(size) + 2 * padding;
        return button;
    }

    /// <summary>Where the panel takes typing, the box a day is typed in, under the chips while it's asked for.</summary>
    View WithBox(View chips, string key, Action<string> typed)
        => this.tasks.Asking == key
            ? new VerticalStackLayout { Spacing = 6, Children = { chips, new TaskBox(this.tasks, key, this.l.WhenPrompt, null, typed, symbol: "calendar", size: 12) } }
            : chips;

    /// <summary>Typing asked for: a box on the tab where the panel takes typing, else the quick entry popup.</summary>
    void Type(string key, string placeholder, string? text, Action<string> sent)
    {
        if (Inline)
            this.tasks.Ask(key);
        else
            this.entry.Ask(placeholder, text, sent);
    }

    View Caption(string text) => Ui.Label(text, 10, bold: true, color: Ui.Tertiary);

    string Time(TimeOnly at) => at.ToString(this.culture.DateTimeFormat.ShortTimePattern, this.culture);

    #endregion

    #region Words

    static (string Symbol, Color Tint) SmartLook(string view) => view switch
    {
        TaskViews.MyDay => ("sun.max.fill", Ui.Yellow),
        TaskViews.Important => ("star.fill", Ui.Pink),
        TaskViews.Planned => ("calendar", Ui.Teal),
        _ => ("infinity", Ui.Indigo)
    };

    string ViewName(string view) => view switch
    {
        TaskViews.MyDay => this.l.MyDay,
        TaskViews.Important => this.l.Important,
        TaskViews.Planned => this.l.Planned,
        TaskViews.All => this.l.All,
        _ => TaskViews.ListOf(view) is { } id && this.tasks.ListNamed(id) is { } list ? this.tasks.NameOf(list, this.firstListName) : this.firstListName
    };

    string PlannedName(TaskPlanned planned) => planned switch
    {
        TaskPlanned.Earlier => this.l.Earlier,
        TaskPlanned.Today => this.l.Today,
        TaskPlanned.Tomorrow => this.l.Tomorrow,
        TaskPlanned.ThisWeek => this.l.ThisWeek,
        _ => this.l.Later
    };

    string Empty(bool searching) => searching ? this.l.NothingFound : this.view switch
    {
        TaskViews.MyDay => this.l.EmptyMyDay,
        TaskViews.Important => this.l.EmptyImportant,
        TaskViews.Planned => this.l.EmptyPlanned,
        _ => this.l.NothingToDo
    };

    string? ClearNote() => this.tasks.Search != null ? null : (int)Math.Round(this.tasks.KeepDone) switch
    {
        <= 0 => null,
        1 => this.l.CheckedOffDay,
        7 => this.l.CheckedOffWeek,
        _ => this.l.CheckedOffMonth
    };

    #endregion
}

using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// A text box on the Tasks tab, where the panel can be typed in (<see cref="IPlatformUi.CanTypeInPanel"/>): a new task,
/// a task's name, a step, a note, a list's name, a day. Return sends what's typed. The panel may take the keyboard only
/// while the pointer is on the box or it's typed in, as the panel's search does, so a click on anything else in the panel
/// never takes the keyboard from the app in front. The tab is built again on every change, this box with it, so what's
/// typed and which box has the keyboard are kept in <see cref="TasksService"/>, and the new box takes over: adding one
/// task after another goes on without a click.
/// </summary>
sealed class TaskBox : Border
{
    /// <summary>Long enough for the tab built again to put its own box in, which takes the typing over.</summary>
    static readonly TimeSpan LetGoAfter = TimeSpan.FromMilliseconds(200);

    readonly TasksService tasks;
    readonly string key;
    readonly Entry entry;
    bool pointerOn;
    bool mayType;

    /// <param name="key">Which box it is, the same each time the tab is built: <c>add</c>, <c>step:&lt;task&gt;</c>.</param>
    /// <param name="text">What it starts with: a task's name, its note.</param>
    /// <param name="keepGoing">Cleared and kept for the next one after Return (a task, a step), rather than done with.</param>
    public TaskBox(TasksService tasks, string key, string placeholder, string? text, Action<string> sent, bool keepGoing = false, string? symbol = null, double size = 13)
    {
        this.tasks = tasks;
        this.key = key;
        // The text field draws itself, as the panel's search does: a surface round it showed as a box in a box.
        this.StrokeThickness = 0;
        this.BackgroundColor = Colors.Transparent;
        this.Padding = 0;

        this.entry = new Entry
        {
            AutomationId = "tasks-box-" + key.Split(':')[0],
            Text = tasks.Draft(key) ?? text ?? "",
            Placeholder = placeholder,
            FontSize = size,
            TextColor = Ui.Text,
            PlaceholderColor = Ui.Tertiary,
            BackgroundColor = Colors.Transparent,
            ClearButtonVisibility = ClearButtonVisibility.WhileEditing,
            ReturnType = ReturnType.Done
        };
        this.entry.TextChanged += (_, e) => tasks.SetDraft(key, e.NewTextValue ?? "");
        this.entry.Completed += (_, _) =>
        {
            var typed = this.entry.Text ?? "";
            if (typed.Trim().Length == 0)
                return;
            tasks.Answered(key);
            if (keepGoing)
            {
                this.entry.Text = "";
                tasks.HandOver(key);
            }
            else
            {
                // Done with: the tab built again for what's sent mustn't give the keyboard back.
                tasks.StopTyping(this);
                this.entry.Unfocus();
            }
            sent(typed);
        };
        this.entry.Focused += (_, _) =>
        {
            this.Let(true);
            tasks.StartTyping(this, () => this.HasKeyboard);
        };
        this.entry.Unfocused += (_, _) =>
        {
            this.Let(this.pointerOn);
            this.Dispatcher.DispatchDelayed(LetGoAfter, () =>
            {
                if (!this.entry.IsFocused)
                    tasks.StopTyping(this);
            });
        };
        this.entry.Loaded += (_, _) => this.TakeOver();
        this.entry.Unloaded += (_, _) =>
        {
            this.Let(false);
            tasks.StopTyping(this);
        };

        if (symbol == null)
            this.Content = this.entry;
        else
        {
            this.Content = new Grid
            {
                ColumnSpacing = 6,
                ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star)],
                Children = { Ui.Symbol(symbol, 12, Ui.Secondary).CenteredVertically().At(column: 0), this.entry.At(column: 1) }
            };
        }
        Ui.Platform.TrackHover(this, over =>
        {
            this.pointerOn = over;
            this.Let(over || this.entry.IsFocused);
        });
    }

    /// <summary>In the panel, focused, and allowed the keyboard: typed in now.</summary>
    bool HasKeyboard => this.mayType && this.entry.IsFocused && this.entry.Window != null;

    /// <summary>The box handed the keyboard just now (the next task after Return, a box just asked for) takes it.</summary>
    void TakeOver()
    {
        if (!this.tasks.TakesOver(this.key))
            return;
        this.Let(true);
        Ui.Platform.TakeKeyboard(this.entry);
    }

    void Let(bool may)
    {
        if (may == this.mayType)
            return;
        this.mayType = may;
        Ui.Platform.AllowTyping(this.entry, may, this.entry.Unfocus);
    }
}

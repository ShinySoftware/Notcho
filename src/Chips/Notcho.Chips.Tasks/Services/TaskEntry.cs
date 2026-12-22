using Shiny;
using Shiny.Maui.Controls.QuickEntry;
using Notcho.Platform;
using Notcho.Views;

namespace Notcho.Services;

/// <summary>
/// Typing for the task lists. The notch window never takes the keyboard, so a new task, a step, a note, a list's name or
/// a day is typed into Shiny's quick entry popup: a window of its own, over whatever app is in front. Adding tasks, Return
/// adds one and clears the box for the next; anything else is one answer, and Return closes it. Escape or clicking away
/// closes it. The popup is shared (see <see cref="EntryWindow"/>).
/// </summary>
[Singleton]
public sealed class TaskEntry
{
    readonly IQuickEntryService quickEntry;
    readonly TasksService tasks;
    readonly TaskEntryLocalized l;

    public TaskEntry(IQuickEntryService quickEntry, TasksService tasks, IPlatformShell shell, Notcho.Services.TaskEntryLocalized l)
    {
        this.l = l;
        this.quickEntry = quickEntry;
        this.tasks = tasks;
        // The popup is a floating window and the notch a status-bar one, so it opened under the panel.
        // Raised here for every use of the shared popup, not just a task's.
        quickEntry.Opened += (_, _) => shell.RaiseAboveNotch(EntryWindow.Title);

        var options = quickEntry.Options;
        options.DismissOnFocusLost = true;
        options.DismissOnEscape = true;
    }

    PromptView Prompt(string placeholder, string? text, bool clear)
        => new()
        {
            Placeholder = placeholder,
            Text = text ?? "",
            ShowMicrophone = false,
            ClearOnSubmit = clear,
            AccentColor = Ui.Blue,
            SurfaceColor = Ui.Surface,
            TextColor = Ui.Text,
            PlaceholderColor = Ui.Tertiary
        };

    public bool IsOpen => this.quickEntry.IsOpen;

    /// <summary>The popup closed, whichever way.</summary>
    public event EventHandler? Closed
    {
        add => this.quickEntry.Closed += value;
        remove => this.quickEntry.Closed -= value;
    }

    /// <summary>Adding tasks to the list the tab shows, one after another.</summary>
    public void Show() => EntryWindow.Show(this.quickEntry, 520, () =>
    {
        var view = this.tasks.View;
        var prompt = this.Prompt(this.l.Prompt, null, clear: true);
        prompt.Submitted += (_, e) => this.tasks.Add(e.Text, view);
        return prompt;
    });

    /// <summary>One answer typed, starting from <paramref name="text"/>: Return hands it over and closes the popup.</summary>
    public void Ask(string placeholder, string? text, Action<string> answered) => EntryWindow.Show(this.quickEntry, 520, () =>
    {
        var prompt = this.Prompt(placeholder, text, clear: false);
        prompt.Submitted += (_, e) =>
        {
            this.quickEntry.Hide();
            answered(e.Text);
        };
        return prompt;
    });
}

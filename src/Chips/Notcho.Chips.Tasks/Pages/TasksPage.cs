using Notcho.Chips;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// Tasks in Settings: which smart lists the tab offers, how long checked-off tasks stay, and what a reminder does. The
/// lists themselves, and everything about a task, are on the tab.
/// </summary>
sealed class TasksPage(TasksSettings settings, TasksPageLocalized l) : ChipSettingsPage
{
    public override string Id => "Tasks";
    public override string Title => l.Title;
    public override string Keywords => l.Keywords;
    public override string? Description => l.Description;
    public override SettingsGroup Group => SettingsGroup.Tools;
    public override bool ShowsInPanel => true;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        sections.Add(this.SmartSection());
        sections.Add(this.DoneSection());
        sections.Add(this.RemindSection());
    }

    TableSection SmartSection()
    {
        var section = Section(l.SmartTitle, l.SmartFooter);
        section.Cells.Add(this.Smart(TaskViews.MyDay, l.MyDay, "sun.max.fill", Ui.Yellow));
        section.Cells.Add(this.Smart(TaskViews.Important, l.Important, "star.fill", Ui.Pink));
        section.Cells.Add(this.Smart(TaskViews.Planned, l.Planned, "calendar", Ui.Teal));
        section.Cells.Add(this.Smart(TaskViews.All, l.All, "infinity", Ui.Indigo));
        return section;
    }

    Shiny.Maui.Controls.Cells.SwitchCell Smart(string view, string title, string symbol, Color tint)
        => Switch(title, symbol, tint, !settings.TasksHidden.Contains(view), on =>
            settings.TasksHidden = on
                ? settings.TasksHidden.Where(v => v != view).ToArray()
                : [.. settings.TasksHidden.Where(v => v != view), view]);

    TableSection DoneSection()
    {
        var section = Section(l.DoneTitle, l.DoneFooter);
        (double Days, string Text)[] keep = [(1, l.ADay), (7, l.AWeek), (30, l.AMonth), (0, l.Always)];
        section.Cells.Add(ChoiceCell(l.KeepDone, "checkmark.circle.fill", Ui.Green, keep, settings.TasksKeepDone, days => settings.TasksKeepDone = days));
        return section;
    }

    TableSection RemindSection()
    {
        var section = Section(l.RemindTitle, l.RemindFooter);
        section.Cells.Add(Switch(l.RemindSound, "bell.fill", Ui.Pink, settings.TasksRemindSound, on => settings.TasksRemindSound = on));
        section.Cells.Add(Switch(l.RemindOpen, "checklist", Ui.Orange, settings.TasksRemindOpen, on => settings.TasksRemindOpen = on));
        return section;
    }
}

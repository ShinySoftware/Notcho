using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// The Timer in Settings: a focus session's work and break lengths, when the long break comes, whether the next phase
/// starts on its own, and Focus (Do Not Disturb) during work where the system lets Notcho set it.
/// </summary>
sealed class TimerPage : ChipSettingsPage
{
    readonly TimerSettings settings;
    readonly FocusModeService focus;
    readonly TimerPageLocalized l;

    public TimerPage(TimerSettings settings, FocusModeService focus, TimerPageLocalized l)
    {
        this.settings = settings;
        this.focus = focus;
        this.l = l;
    }

    public override string Id => "Timer";
    public override string Title => this.l.Title;
    public override string Keywords => this.l.Keywords;
    public override string? Description => this.l.Description;
    public override SettingsGroup Group => SettingsGroup.Glance;
    public override int Order => 97;
    public override bool ShowsInPanel => true;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        sections.Add(this.SessionSection());
        if (this.focus.IsSupported)
            sections.Add(this.FocusSection(page));
    }

    TableSection SessionSection()
    {
        var s = this.settings;
        var section = Section(this.l.SessionsTitle, this.l.SessionsFooter);
        section.Cells.Add(StepperCell(this.l.Work, "lightbulb.fill", Ui.Red, s.TimerFocusWork, TimerSettings.MinWork, TimerSettings.MaxWork, 1, this.l.Minutes, v => s.TimerFocusWork = v));
        section.Cells.Add(StepperCell(this.l.ShortBreak, "cup.and.saucer.fill", Ui.Green, s.TimerFocusShortBreak, TimerSettings.MinBreak, TimerSettings.MaxBreak, 1, this.l.Minutes, v => s.TimerFocusShortBreak = v));
        section.Cells.Add(StepperCell(this.l.LongBreak, "cup.and.saucer.fill", Ui.Teal, s.TimerFocusLongBreak, TimerSettings.MinBreak, TimerSettings.MaxBreak, 1, this.l.Minutes, v => s.TimerFocusLongBreak = v));
        section.Cells.Add(StepperCell(this.l.LongEvery, "arrow.triangle.2.circlepath", Ui.Blue, s.TimerFocusLongEvery, TimerSettings.MinLongEvery, TimerSettings.MaxLongEvery, 1, this.l.Sessions, v => s.TimerFocusLongEvery = v));
        var auto = Switch(this.l.AutoStart, "play.fill", Ui.Green, s.TimerFocusAutoStart, on => s.TimerFocusAutoStart = on);
        auto.Description = this.l.AutoStartNote;
        section.Cells.Add(auto);
        return section;
    }

    /// <summary>
    /// Focus during work. On a Mac it's the two shortcuts presentation mode uses too: until both are made it says so, and
    /// once it's switched on there's a button for each missing one that opens Shortcuts on it.
    /// </summary>
    TableSection FocusSection(SettingsPageHost page)
    {
        var dnd = this.focus.Kind == DesktopFocus.DoNotDisturb;
        var missing = this.focus.ShortcutsMissing;
        var section = Section(dnd ? this.l.DoNotDisturbTitle : this.l.FocusTitle, null);
        var cell = Switch(dnd ? this.l.DoNotDisturb : this.l.Focus, "moon.fill", Ui.Purple, this.settings.TimerFocusDoNotDisturb, on =>
        {
            this.settings.TimerFocusDoNotDisturb = on;
            page.RebuildPage();
        });
        cell.Description = dnd
            ? this.l.DoNotDisturbNote
            : missing.Count > 0 ? this.l.FocusSetUp : this.l.FocusReady;
        section.Cells.Add(cell);

        var buttons = this.settings.TimerFocusDoNotDisturb ? missing : [];
        foreach (var name in buttons)
        {
            section.Cells.Add(Button(this.l.MakeShortcutFormat(name), () =>
            {
                this.focus.MakeShortcut(name);
                page.Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(3), page.RebuildPage);
            }));
        }
        return section;
    }
}

using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// The calendar in Settings: calendar access (above, from <see cref="Notcho.Chips.CalendarPermission"/>), whether meetings
/// with a link carry a Join button, Focus (Do Not Disturb) while one is on where the system lets Notcho set it, and
/// CalendarDAV: the calendars served to phones, with the server and devices it shares with ContactDAV. Only where there's
/// a calendar to read.
/// </summary>
sealed class CalendarPage : ChipSettingsPage
{
    readonly CalendarSettings settings;
    readonly CalendarService calendar;
    readonly FocusModeService focus;
    readonly DavSettings dav;
    readonly DavSections davSections;
    readonly CalendarPageLocalized l;

    public CalendarPage(CalendarSettings settings, CalendarService calendar, FocusModeService focus, DavSettings dav, DavSections davSections, CalendarPageLocalized l)
    {
        this.settings = settings;
        this.calendar = calendar;
        this.focus = focus;
        this.dav = dav;
        this.davSections = davSections;
        this.l = l;
    }

    public override string Id => "Calendar";
    public override string Title => this.l.Title;
    public override string Keywords => this.l.Keywords;
    public override string? Description => this.l.Description;
    public override SettingsGroup Group => SettingsGroup.Glance;
    public override int Order => 70;
    public override bool IsShown => this.calendar.IsSupported;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        var section = Section(this.l.JoinTitle, this.l.JoinFooter);
        section.Cells.Add(Switch(this.l.ShowJoin, "video.fill", Ui.Green, this.settings.CalendarShowJoin, on => this.settings.CalendarShowJoin = on));
        sections.Add(section);
        if (this.focus.IsSupported)
            sections.Add(this.FocusSection(page));
        this.AddDavSections(sections, page);
    }

    public override void Appearing(SettingsPageHost page) => this.davSections.Appearing(page);

    public override void Disappearing() => this.davSections.Disappearing();

    /// <summary>CalendarDAV's switch, and while it's on, the server and the devices it shares with ContactDAV.</summary>
    void AddDavSections(IList<TableSection> sections, SettingsPageHost page)
    {
        var on = this.dav.DavCalendars;
        var share = Section(this.l.DavTitle, this.l.DavFooter);
        var toggle = Switch(this.l.ShareCalendars, "calendar", Ui.Red, on, value => this.dav.DavCalendars = value);
        toggle.Description = this.calendar.IsAuthorized ? this.l.ShareCalendarsNote : this.l.CalendarsNotAllowed;
        share.Cells.Add(toggle);
        this.davSections.Build(sections, page, share, on);
    }

    /// <summary>
    /// Focus during meetings. On a Mac it's the two shortcuts presentation mode and the Timer use too: until both are made
    /// it says so, and once it's switched on there's a button for each missing one that opens Shortcuts on it.
    /// </summary>
    TableSection FocusSection(SettingsPageHost page)
    {
        var dnd = this.focus.Kind == DesktopFocus.DoNotDisturb;
        var missing = this.focus.ShortcutsMissing;
        var section = Section(dnd ? this.l.DoNotDisturbTitle : this.l.FocusTitle, null);
        var cell = Switch(dnd ? this.l.MeetingDoNotDisturb : this.l.MeetingFocus, "moon.fill", Ui.Purple, this.settings.CalendarMeetingFocus, on =>
        {
            this.settings.CalendarMeetingFocus = on;
            page.RebuildPage();
        });
        cell.Description = dnd
            ? this.l.DoNotDisturbNote
            : missing.Count > 0 ? this.l.FocusSetUp : this.l.FocusReady;
        section.Cells.Add(cell);

        var buttons = this.settings.CalendarMeetingFocus ? missing : [];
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

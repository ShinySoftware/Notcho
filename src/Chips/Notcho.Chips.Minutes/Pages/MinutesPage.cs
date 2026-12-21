using Notcho.Chips;
using Notcho.Platform;
using Notcho.Views;
using Notcho.Services;
using static Notcho.Chips.SettingsKit;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// Settings ▸ Meeting minutes: what the system has to allow (at the top, while it hasn't), what's recorded (the
/// computer's sound, which microphone), what happens afterwards (action items to the task list, the recording kept or
/// not), and a shortcut to start and stop. Every one acts at once.
/// </summary>
sealed class MinutesPage : ChipSettingsPage
{
    readonly MinutesService minutes;
    readonly MinutesSettings settings;
    readonly MinutesStart start;
    readonly IEnumerable<IChipPermission> permissions;
    readonly MinutesPageLocalized l;

    public MinutesPage(MinutesService minutes, MinutesSettings settings, MinutesStart start, IEnumerable<IChipPermission> permissions, MinutesPageLocalized l)
    {
        this.minutes = minutes;
        this.settings = settings;
        this.start = start;
        this.permissions = permissions;
        this.l = l;
    }

    public override string Id => MinutesService.TabId;
    public override string Title => this.l.Title;
    public override string Keywords => this.l.Keywords;
    public override string? Description => this.l.Description;
    public override SettingsGroup Group => SettingsGroup.Voice;
    public override bool ShowsInPanel => true;
    public override int Order => 40;
    public override string? Symbol => "person.2.wave.2.fill";
    public override bool IsShown => this.minutes.IsSupported;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        var mine = this.permissions.Where(p => p is MinutesComputerPermission or MinutesMicrophonePermission).Where(p => p.IsSupported && !p.IsAuthorized).ToList();
        if (mine.Count > 0)
            sections.Add(PermissionsSection(mine, this.l.PermissionFooter, () => page.Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(2), page.RebuildPage)));

        sections.Add(this.RecordingSection(page));
        sections.Add(this.AfterSection());
        if (this.start.CanWatch)
            sections.Add(this.KeySection());
    }

    /// <summary>What's recorded: the computer's sound with the microphone, and which microphone.</summary>
    TableSection RecordingSection(SettingsPageHost page)
    {
        var section = Section(this.l.RecordingTitle, this.l.RecordingFooter);
        section.Cells.Add(Switch(this.l.ComputerSound, "speaker.wave.2.fill", Ui.Blue, this.settings.MinutesComputerSound, on =>
        {
            this.settings.MinutesComputerSound = on;
            page.RebuildPage();
        }));

        var connected = this.minutes.Recorder?.Microphones ?? [];
        List<(string Value, string Text)> choices = [("", this.l.SystemDefault)];
        choices.AddRange(connected.Select(m => (m.Id + "|" + m.Name, m.Name)));
        // A microphone picked that isn't plugged in now stays a choice, by the name it had.
        var picked = this.settings.MinutesMicrophone;
        var pickedId = this.settings.MicrophoneId;
        var current = picked;
        if (pickedId != null && connected.All(m => m.Id != pickedId))
            choices.Add((picked, this.l.NotConnectedFormat(this.settings.MicrophoneName ?? pickedId)));
        else if (pickedId != null)
            current = choices.First(c => c.Value.StartsWith(pickedId + "|", StringComparison.Ordinal)).Value;
        section.Cells.Add(ChoiceCell(this.l.Microphone, "mic.fill", Ui.Red, choices, current, value => this.settings.MinutesMicrophone = value));
        return section;
    }

    /// <summary>What happens once it's written: the action items to the task list, and the recording kept or not.</summary>
    TableSection AfterSection()
    {
        var section = Section(this.l.AfterTitle, this.l.AfterFooter);
        if (this.minutes.Tasks is { } tasks)
            section.Cells.Add(Switch(this.l.AddToTasksFormat(tasks.Name), "checklist", Ui.Orange, this.settings.MinutesAddTasks, on => this.settings.MinutesAddTasks = on));
        section.Cells.Add(Switch(this.l.KeepRecording, "waveform", Ui.Pink, this.settings.MinutesKeepRecording, on => this.settings.MinutesKeepRecording = on));
        return section;
    }

    /// <summary>A shortcut from any app, none to start with.</summary>
    TableSection KeySection()
    {
        var section = Section(this.l.KeyTitle, this.l.KeyFooter);
        List<(string Value, string Text)> choices = [("", this.l.NoKey)];
        var mac = OperatingSystem.IsMacOS();
        choices.AddRange(MinutesSettings.KeyChoices.Select(k => (k, KeyShortcuts.Parse(k) is { } shortcut ? KeyShortcuts.Label(shortcut, mac) : k)));
        var current = this.settings.MinutesKey;
        section.Cells.Add(ChoiceCell(this.l.Key, "keyboard", Ui.Purple, choices, choices.Any(c => c.Value == current) ? current : "", value => this.settings.MinutesKey = value));
        return section;
    }
}

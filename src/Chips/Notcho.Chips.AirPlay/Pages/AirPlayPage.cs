using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using ButtonCell = Shiny.Maui.Controls.Cells.ButtonCell;
using CommandCell = Shiny.Maui.Controls.Cells.CommandCell;
using RadioCell = Shiny.Maui.Controls.Cells.RadioCell;
using CellBase = Shiny.Maui.Controls.Cells.CellBase;
using CustomCell = Shiny.Maui.Controls.Cells.CustomCell;
using EntryCell = Shiny.Maui.Controls.Cells.EntryCell;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using SwitchCell = Shiny.Maui.Controls.Cells.SwitchCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;
using Slider = Shiny.Maui.Controls.Slider;

namespace Notcho.Pages;

sealed class AirPlayPage : ChipSettingsPage
{
    readonly AirPlaySettings settings;
    readonly AirPlayService receiver;
    readonly AirPlayPageLocalized l;
    SettingsPageHost page = null!;
    /// <summary>The name box's form: saved by Save or Return, never as it's typed.</summary>
    static readonly SettingsForm form = new();
    /// <summary>The status line of the page as last built, kept current while the page shows.</summary>
    LabelCell? status;

    public AirPlayPage(AirPlaySettings settings, AirPlayService receiver, Notcho.Pages.AirPlayPageLocalized l)
    {
        this.settings = settings;
        this.receiver = receiver;
        this.l = l;
    }

    public override string Id => "AirPlay";
    public override string Title => this.l.CategoryAirPlay;
    public override string Keywords => this.l.Keywords;
    public override string? Description => this.l.Description;
    public override SettingsGroup Group => SettingsGroup.Screen;
    public override int Order => 160;
    public override bool IsShown => this.receiver.IsAvailable;

    // One subscription while the page shows, however often it's built: a cell's Unloaded isn't sent on every head.
    public override void Appearing(SettingsPageHost page)
    {
        this.page = page;
        this.receiver.Changed += this.OnChanged;
        // What changed while it was hidden.
        this.OnChanged(this, EventArgs.Empty);
    }

    public override void Disappearing()
    {
        this.receiver.Changed -= this.OnChanged;
    }

    void OnChanged(object? sender, EventArgs e)
    {
        if (this.status is { } status)
            status.Title = this.AirPlayStatus(this.settings, this.receiver);
    }

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.page = page;
        sections.Add(this.AirPlaySection(this.settings, this.receiver));
        sections.Add(this.AirPlayRecordingSection(this.settings));
    }

    /// <summary>
    /// AirPlay: on or off, the name devices list it under, and how it's doing, updated in place as devices
    /// come and go.
    /// </summary>
    TableSection AirPlaySection(AirPlaySettings settings, AirPlayService receiver)
    {
        var section = Section(this.l.CategoryAirPlay, this.l.AirPlayFooter);
        section.Cells.Add(Switch(this.l.AirPlayOn, "airplayvideo", Ui.Blue, settings.AirPlayEnabled, on => settings.AirPlayEnabled = on));
        form.Begin();
        section.Cells.Add(form.Entry("name", this.l.AirPlayName, settings.AirPlayName, "Notcho", name => settings.AirPlayName = name));
        form.AddSaveRow(section, this.page.RebuildPage);

        var status = this.status = new LabelCell { Title = this.AirPlayStatus(settings, receiver), Description = "", IconSource = Ui.SymbolSource("dot.radiowaves.left.and.right", 16, Ui.Secondary), IsSelectable = false };
        section.Cells.Add(status);

        section.Cells.Add(ChoiceCell(this.l.AirPlayResolution, "rectangle.on.rectangle", Ui.Teal, [("720", "720p"), ("1080", "1080p"), ("1440", "1440p"), ("2160", "4K")], settings.AirPlayResolution, v => settings.AirPlayResolution = v));
        var code = Switch(this.l.AirPlayRequireCode, "lock.fill", Ui.Orange, settings.AirPlayRequireCode, on => settings.AirPlayRequireCode = on);
        code.Description = this.l.AirPlayRequireCodeHint;
        section.Cells.Add(code);
        section.Cells.Add(Button(this.l.AirPlayOpenLog, () => _ = Launcher.OpenAsync(new OpenFileRequest(this.l.AirPlayOpenLog, new ReadOnlyFile(AirPlayService.LogPath)))));
        return section;
    }

    /// <summary>How a device is recorded: its own stream, or re-encoded onto a canvas of a size and colour.</summary>
    TableSection AirPlayRecordingSection(AirPlaySettings settings)
    {
        var section = Section(this.l.AirPlayRecordingSection, this.l.AirPlayRecordingFooter);
        section.Cells.Add(ChoiceCell(this.l.AirPlayRecordingMode, "record.circle", Ui.Red, [("Original", this.l.AirPlayModeOriginal), ("Canvas", this.l.AirPlayModeCanvas)], settings.AirPlayRecordingMode, v => settings.AirPlayRecordingMode = v));
        section.Cells.Add(ChoiceCell(this.l.AirPlayCanvas, "aspectratio", Ui.Purple, [("1920x1080", "16:9"), ("1080x1920", "9:16"), ("1080x1080", "1:1"), ("1280x720", "720p")], settings.AirPlayCanvas, v => settings.AirPlayCanvas = v));
        section.Cells.Add(ChoiceCell(this.l.AirPlayBackground, "paintpalette.fill", Ui.Pink, [("#000000", this.l.AirPlayBlack), ("#FFFFFF", this.l.AirPlayWhite), ("#3A3A3C", this.l.AirPlayGrey), ("#00B140", this.l.AirPlayGreen)], settings.AirPlayBackground, v => settings.AirPlayBackground = v));
        return section;
    }

    string AirPlayStatus(AirPlaySettings settings, AirPlayService receiver)
    {
        if (!settings.AirPlayEnabled)
            return this.l.AirPlayStatusOff;
        if (receiver.Error is { } error)
            return this.l.AirPlayStatusErrorFormat(error);
        if (!receiver.IsRunning)
            return this.l.AirPlayStatusStarting;

        if (receiver.IsHelperMissing)
            return this.l.AirPlayHelperMissing;

        var devices = receiver.Devices.Select(d => d.Name).ToList();
        return devices.Count == 0
            ? this.l.AirPlayStatusOnFormat(receiver.AdvertisedName ?? settings.AirPlayName, receiver.Port)
            : this.l.AirPlayStatusDevicesFormat(receiver.AdvertisedName ?? settings.AirPlayName, receiver.Port, string.Join(", ", devices));
    }
}

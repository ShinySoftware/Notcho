using Notcho.Services;
using Notcho.Views;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho;

public sealed partial class SettingsPage
{
    /// <summary>
    /// AirPlay: on or off, the name devices list it under, and how it's doing, updated in place as devices
    /// come and go.
    /// </summary>
    TableSection AirPlaySection(AppSettings settings, AirPlayService receiver)
    {
        var section = Section(this.l.CategoryAirPlay, this.l.AirPlayFooter);
        section.Cells.Add(Switch(this.l.AirPlayOn, "airplayvideo", Ui.Blue, settings.AirPlayEnabled, on => settings.AirPlayEnabled = on));
        section.Cells.Add(this.DebouncedEntry(this.l.AirPlayName, settings.AirPlayName, "Notcho", name => settings.AirPlayName = name));

        var status = new LabelCell { Title = "", Description = "", IconSource = Ui.SymbolSource("dot.radiowaves.left.and.right", 16, Ui.Secondary), IsSelectable = false };
        void Show() => status.Title = this.AirPlayStatus(settings, receiver);
        Show();
        EventHandler changed = (_, _) => Show();
        receiver.Changed += changed;
        status.Unloaded += (_, _) => receiver.Changed -= changed;
        section.Cells.Add(status);

        section.Cells.Add(ChoiceCell(this.l.AirPlayResolution, "rectangle.on.rectangle", Ui.Teal, [("720", "720p"), ("1080", "1080p"), ("1440", "1440p"), ("2160", "4K")], settings.AirPlayResolution, v => settings.AirPlayResolution = v));
        var code = Switch(this.l.AirPlayRequireCode, "lock.fill", Ui.Orange, settings.AirPlayRequireCode, on => settings.AirPlayRequireCode = on);
        code.Description = this.l.AirPlayRequireCodeHint;
        section.Cells.Add(code);
        section.Cells.Add(Button(this.l.AirPlayOpenLog, () => _ = Launcher.OpenAsync(new OpenFileRequest(this.l.AirPlayOpenLog, new ReadOnlyFile(AirPlayService.LogPath)))));
        return section;
    }

    /// <summary>How a device is recorded: its own stream, or re-encoded onto a canvas of a size and colour.</summary>
    TableSection AirPlayRecordingSection(AppSettings settings)
    {
        var section = Section(this.l.AirPlayRecordingSection, this.l.AirPlayRecordingFooter);
        section.Cells.Add(ChoiceCell(this.l.AirPlayRecordingMode, "record.circle", Ui.Red, [("Original", this.l.AirPlayModeOriginal), ("Canvas", this.l.AirPlayModeCanvas)], settings.AirPlayRecordingMode, v => settings.AirPlayRecordingMode = v));
        section.Cells.Add(ChoiceCell(this.l.AirPlayCanvas, "aspectratio", Ui.Purple, [("1920x1080", "16:9"), ("1080x1920", "9:16"), ("1080x1080", "1:1"), ("1280x720", "720p")], settings.AirPlayCanvas, v => settings.AirPlayCanvas = v));
        section.Cells.Add(ChoiceCell(this.l.AirPlayBackground, "paintpalette.fill", Ui.Pink, [("#000000", this.l.AirPlayBlack), ("#FFFFFF", this.l.AirPlayWhite), ("#3A3A3C", this.l.AirPlayGrey), ("#00B140", this.l.AirPlayGreen)], settings.AirPlayBackground, v => settings.AirPlayBackground = v));
        return section;
    }

    string AirPlayStatus(AppSettings settings, AirPlayService receiver)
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

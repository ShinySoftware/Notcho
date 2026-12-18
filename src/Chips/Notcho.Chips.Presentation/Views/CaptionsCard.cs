using Notcho.Services;
using static Notcho.Chips.SettingsKit;

namespace Notcho.Views;

/// <summary>
/// The Presentation tab's live captions card: their switch and what they're doing, where they listen (this computer or a
/// phone on NotchoDeck's Microphone page), and the way into Settings ▸ Presentation for how they look and where they sit.
/// Captions stay up until they're turned off here, on the deck key or the shortcut, or by the end of a slide show that
/// turned them on.
/// </summary>
/// <remarks>Built again whole with the tab when <see cref="CaptionsService.StatusChanged"/> says so.</remarks>
sealed class CaptionsCard
{
    // Not static only because its strings are looked up by this type.
    CaptionsCard()
    {
    }

    /// <param name="rebuild">Builds the tab again, for a choice that changes what the card says while captions are off.</param>
    /// <param name="openSettings">Opens Settings ▸ Presentation, where the captions' look, place and shortcut are.</param>
    public static View Build(CaptionsService captions, DesktopSettings settings, Action rebuild, Action openSettings, CaptionsCardLocalized l)
    {
        var on = captions.IsOn;
        var title = Ui.Label(l.LiveCaptions, 15, bold: true);
        var about = Ui.Label(captions.Status, 12, color: captions.Problem != null ? Ui.Orange : Ui.Secondary);
        about.LineBreakMode = LineBreakMode.WordWrap;
        about.MaxLines = 3;
        var toggle = Ui.Chip(on ? l.Hide : l.Show, () => _ = captions.ToggleAsync(), selected: on, tint: Ui.Yellow,
            symbol: on ? "stop.fill" : "captions.bubble", id: "CaptionsToggle");
        toggle.VerticalOptions = LayoutOptions.Center;
        var header = new Grid
        {
            ColumnSpacing = 12,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children =
            {
                new VerticalStackLayout { Spacing = 2, Children = { title, about } }.At(column: 0),
                toggle.At(column: 1)
            }
        };

        var phone = settings.CaptionsSource == CaptionsSource.Phone;
        List<View> chips =
        [
            Ui.Chip(l.ThisComputer, () => Pick(settings, CaptionsSource.Computer, rebuild), selected: !phone, tint: Ui.Red, symbol: "mic.fill"),
            Ui.Chip(l.APhone, () => Pick(settings, CaptionsSource.Phone, rebuild), selected: phone, tint: Ui.Red, symbol: "iphone"),
            Ui.Chip(l.LookAndPlace, openSettings, tint: Ui.Blue, symbol: "textformat")
        ];
        var body = new VerticalStackLayout { Spacing = 10, Children = { header, ChipRows(chips, SettingsKit.WindowWidth - 60) } };
        return Ui.Card(body, background: Ui.Raised);
    }

    /// <summary>Where captions listen from now on; the tab is built again so the card says what they wait for.</summary>
    static void Pick(DesktopSettings settings, CaptionsSource source, Action rebuild)
    {
        if (settings.CaptionsSource == source)
            return;
        settings.CaptionsSource = source;
        rebuild();
    }
}

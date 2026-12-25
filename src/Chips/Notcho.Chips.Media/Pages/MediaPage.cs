using Notcho.Chips;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// Now Playing in Settings: whether its tab draws the music as it plays, how, and hearing the computer, which it needs.
/// Shown only where the computer can hear what it plays.
/// </summary>
sealed class MediaPage(MediaSettings settings, ComputerSound sound, MediaPageLocalized l) : ChipSettingsPage
{
    public override string Id => "Media";
    public override string Title => l.Title;
    public override string Keywords => l.Keywords;
    public override string? Description => l.Description;
    public override SettingsGroup Group => SettingsGroup.Glance;
    public override bool ShowsInPanel => true;
    public override bool IsShown => sound.IsSupported;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        var section = Section(l.VisualizerTitle, l.VisualizerFooter);
        section.Cells.Add(Switch(l.ShowMusic, "waveform", Ui.Red, settings.MediaVisualizer, on =>
        {
            settings.MediaVisualizer = on;
            page.RebuildPage();
        }));
        if (settings.MediaVisualizer)
        {
            (SoundLook, string)[] looks = [(SoundLook.Bars, l.Bars), (SoundLook.Wave, l.Wave)];
            section.Cells.Add(ChoiceCell(l.Look, "chart.bar.fill", Ui.Red, looks, settings.MediaVisualizerStyle, look => settings.MediaVisualizerStyle = look));
            if (sound.CanHear)
            {
                section.Cells.Add(new LabelCell { Title = l.Allowed, IsSelectable = false, TitleColor = Ui.Secondary, IconSource = Ui.SymbolSource("checkmark.circle.fill", 16, Ui.Green) });
            }
            else
            {
                section.Cells.Add(Button(sound.Denied ? l.OpenSettings : l.Allow, async () =>
                {
                    await sound.RequestAsync();
                    page.RebuildPage();
                }));
            }
        }
        sections.Add(section);
    }
}

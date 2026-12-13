using Notcho.Platform;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using CustomCell = Shiny.Maui.Controls.Cells.CustomCell;

namespace Notcho.Chips;

/// <summary>
/// Presentation mode lighting the edge light, the one thing that does: nothing else turns it on. On when it starts, off
/// when it stops; how it looks has a section of its own on the Presentation tab. On a Mac with an Edge Light of its own,
/// ours steps aside while the Mac's is showing (see <see cref="EdgeLightService"/>), and the tab has a button to the Mac's
/// menu. Nothing is written down to put back: the light goes out with Notcho.
/// </summary>
sealed class EdgeLightPresentationStep(EdgeLightService light, DesktopSettings settings, EdgeLightPresentationStepLocalized l) : IPresentationStep
{
    /// <summary>This run lit it.</summary>
    bool turnedOn;

    readonly PresentationOption<bool> include = settings.PresentOptions.Flag(nameof(DesktopSettings.PresentEdgeLight), () => settings.PresentEdgeLight, v => settings.PresentEdgeLight = v);

    public string Id => "desktop.edgelight";
    public int Order => 45;
    public int SettingsOrder => 85;
    public bool CanDo => light.IsAvailable;

    public IEnumerable<IPresentationOption> Options => [this.include];

    public bool IsIncluded(string profileId) => this.include[profileId] && light.IsAvailable;

    public string? Describe(string profileId) => this.IsIncluded(profileId) ? l.TurnsOn : null;

    public void BuildSettings(PresentationSettings page)
    {
        var include = Switch(l.PresentEdgeLight, "lightbulb.fill", Ui.Yellow, this.include[page.ProfileId], on =>
        {
            this.include.Set(page.ProfileId, on);
            page.Rebuild();
        });
        page.WhenItStarts.Cells.Add(include);

        if (light.HasSystemLight)
        {
            // The Mac's own: Control Center's to switch, so a way there, and what ours does about it.
            include.Description = l.MacEdgeLightNote;
            page.WhenItStarts.Cells.Add(Button(l.MacOpenControls, light.ShowSystemControls));
        }

        var section = page.AddSection(l.EdgeLight, l.EdgeLightFooter);
        section.Cells.Add(Percent(l.Brightness, "sun.max.fill", settings.EdgeLightBrightness, EdgeLightLook.MinBrightness, 1, v => settings.EdgeLightBrightness = v));
        section.Cells.Add(Percent(l.Warmth, "thermometer.medium", settings.EdgeLightWarmth, 0, 1, v => settings.EdgeLightWarmth = v));
        section.Cells.Add(SliderCell(l.Width, "square.dashed", Ui.Yellow, settings.EdgeLightWidth, EdgeLightLook.MaxWidth, [], v => settings.EdgeLightWidth = v, EdgeLightLook.MinWidth));
        section.Cells.Add(Switch(l.AllDisplays, "display", Ui.Yellow, settings.EdgeLightAllDisplays, on => settings.EdgeLightAllDisplays = on));
    }

    /// <summary>A slider shown as a percentage, saved in whole percent: every save redraws a light that's on, and a drag sends many.</summary>
    static CustomCell Percent(string title, string symbol, double value, double min, double max, Action<double> changed)
    {
        var shown = new Label { Text = $"{value:0%}", TextColor = Ui.Secondary, FontSize = 12, WidthRequest = 44, HorizontalTextAlignment = TextAlignment.End, VerticalOptions = LayoutOptions.Center };
        var slider = Ui.Slider(min * 100, max * 100, value * 100, 1, Ui.Yellow, Ui.Orange);
        slider.WidthRequest = 220;
        var last = Math.Round(value * 100);
        slider.ValueChangedEvent += (_, v) =>
        {
            var rounded = Math.Round(v);
            if (rounded == last)
                return;
            last = rounded;
            shown.Text = $"{rounded / 100:0%}";
            changed(rounded / 100);
        };
        return new CustomCell
        {
            Title = title,
            IconSource = Ui.SymbolSource(symbol, 16, Ui.Yellow),
            IsSelectable = false,
            CustomContent = new HorizontalStackLayout { Spacing = 8, HorizontalOptions = LayoutOptions.End, Children = { slider, shown } }
        };
    }

    public Task StartAsync(string profileId, PresentationReport report, CancellationToken ct)
    {
        light.Set(true);
        this.turnedOn = light.IsOn;
        if (this.turnedOn)
            report.Did(l.On);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        if (this.turnedOn)
            light.Set(false);
        this.turnedOn = false;
        return Task.CompletedTask;
    }

    public void PutBackNow() => light.Set(false);

    public Task PutBackLeftoversAsync(CancellationToken ct) => Task.CompletedTask;
}

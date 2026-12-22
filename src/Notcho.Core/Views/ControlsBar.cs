using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;
using Slider = Shiny.Maui.Controls.Slider;

namespace Notcho.Views;

/// <summary>
/// The controls under every tab: play/pause and the quick tools picked in Settings (a screenshot, a pen), then volume and
/// brightness. Kept current in place - the keys and Control Centre move volume and brightness too, and a tool lights while
/// it's going. Either slider can be turned off in Settings, and the other then takes the whole width; with neither, no
/// play button and no tools, the bar isn't shown at all.
/// </summary>
sealed class ControlsBar : Grid, ILiveView
{
    const double PlaySize = 13;
    /// <summary>Its strings: built by the notch's controller with <c>new</c>, so looked up here (see <see cref="Strings"/>).</summary>
    static readonly ControlsBarLocalized L = new(Strings.For<ControlsBar>());

    readonly INowPlayingService media;
    readonly SystemControlsService controls;
    readonly Border? play;
    readonly Border? mute;
    readonly Slider? volume;
    readonly Slider? brightness;
    /// <summary>The brightness slider's card, the last column, in the bar only while there's a brightness to set.</summary>
    readonly View? brightnessCard;
    readonly QuickToolsService? quick;
    /// <summary>Each quick tool's button, by its id, restyled in place as it lights or goes out.</summary>
    readonly List<(string Id, Border Button)> tools = [];
    bool syncing;

    /// <param name="showPlay">False on the Media tab, which has its own transport right above.</param>
    /// <param name="showVolume">The volume slider is on in Settings.</param>
    /// <param name="showBrightness">
    /// The brightness slider is on in Settings; it shows only while a brightness can be set: the built-in panel's, or
    /// the monitors' own, whose first reading can come after the bar is built.
    /// </param>
    /// <param name="quick">The quick tools, those in <see cref="QuickToolsService.Bar"/> shown after the play button; null for none.</param>
    /// <param name="foldAway">Folds the panel away, for a tool that wants the screen clear.</param>
    public ControlsBar(INowPlayingService media, SystemControlsService controls, bool showPlay, bool showVolume, bool showBrightness, QuickToolsService? quick = null, Action? foldAway = null)
    {
        this.media = media;
        this.controls = controls;
        this.quick = quick;
        this.ColumnSpacing = 8;

        // The play button, then a star column for each slider shown: one alone fills the width.
        var cards = new List<View>();
        if (showVolume)
        {
            this.mute = Ui.SymbolButton(this.VolumeSymbol(), controls.ToggleMute, 13, Ui.Secondary, L.Mute, padding: new Thickness(2));
            cards.Add(this.SliderCard(this.mute, controls.Volume ?? 0, Ui.Teal, Ui.Purple, v => controls.SetVolume((float)v), out var volume));
            this.volume = volume;
        }
        if (showBrightness)
        {
            this.brightnessCard = this.SliderCard(Ui.Symbol("sun.max.fill", 13, Ui.Secondary), controls.DisplayBrightness ?? 0, Ui.Red, Ui.Yellow, v => controls.SetBrightness((float)v), out var slider);
            this.brightness = slider;
        }

        this.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        foreach (var card in cards)
        {
            this.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            this.Children.Add(card.At(column: this.ColumnDefinitions.Count - 1));
        }
        this.ShowBrightness();

        // The play button and the tools, side by side in the first column: with no sliders beside them, they sit at the
        // start of the bar rather than stretched across it.
        var lead = new HorizontalStackLayout { Spacing = 6, HorizontalOptions = LayoutOptions.Start };
        if (showPlay && media.Current is { } now)
        {
            this.play = Ui.SymbolButton(now.IsPlaying ? "pause.fill" : "play.fill", media.PlayPause, PlaySize, hint: L.PlayOrPause, background: Ui.Surface, padding: new Thickness(9));
            lead.Children.Add(this.play);
        }
        foreach (var tool in quick?.Bar ?? [])
        {
            var id = tool.Id;
            var button = Ui.SymbolButton(tool.Symbol, () =>
            {
                // As it is now, not as it was when the bar was made: a press on a lit tool stops it.
                if (quick?.Bar.FirstOrDefault(t => t.Id == id) is { } current)
                {
                    Usage.Action("quicktool", ("tool", id), ("from", "bar"));
                    current.Run(foldAway ?? (() => { }));
                }
            }, PlaySize, Ui.Text, tool.Name, Ui.Surface, new Thickness(9));
            ToolTipProperties.SetText(button, tool.Name);
            Style(button, tool);
            this.tools.Add((id, button));
            lead.Children.Add(button);
        }
        if (lead.Children.Count > 0)
            this.Children.Add(lead.At(column: 0));

        this.Fit();
    }

    /// <summary>
    /// Puts the brightness slider in the bar, as its last column, while there's a brightness to set, and takes it out
    /// when there isn't, so the volume slider has the width (a hidden column would still keep its spacing).
    /// </summary>
    void ShowBrightness()
    {
        if (this.brightnessCard == null)
            return;
        var wanted = this.controls.DisplayBrightness != null;
        var shown = this.Children.Contains(this.brightnessCard);
        if (wanted == shown)
            return;
        if (wanted)
        {
            this.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            this.Children.Add(this.brightnessCard.At(column: this.ColumnDefinitions.Count - 1));
        }
        else
        {
            this.Children.Remove(this.brightnessCard);
            this.ColumnDefinitions.RemoveAt(this.ColumnDefinitions.Count - 1);
        }
        this.Fit();
    }

    /// <summary>A tool's button lit in its colour while it's going, plain otherwise.</summary>
    static void Style(Border button, QuickTool tool)
    {
        button.SetSymbol(tool.Symbol, PlaySize, tool.IsOn ? tool.Tint : Ui.Text);
        button.BackgroundColor = tool.IsOn ? tool.Tint.WithAlpha(0.25f) : Ui.Surface;
    }

    /// <summary>The bar shows only with something in it: the play button, a tool, or a slider that's showing.</summary>
    void Fit() => this.IsVisible = this.Children.OfType<View>().Any(c => c.IsVisible);

    View SliderCard(View icon, double value, Color cold, Color hot, Action<double> changed, out Slider slider)
    {
        // A fine step: the keys move volume and brightness in sixteenths, and finer still with ⌥⇧.
        slider = Ui.Slider(0, 1, value, 0.01, cold, hot);
        slider.ValueChangedEvent += (_, v) =>
        {
            if (!this.syncing)
                changed(v);
        };

        return Ui.Card(new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            Children = { icon.At(column: 0), slider.At(column: 1) }
        }, new Thickness(10, 4));
    }

    string VolumeSymbol()
    {
        var v = this.controls.Volume ?? 0;
        return this.controls.IsMuted || v <= 0.001 ? "speaker.slash.fill" : v < 0.34 ? "speaker.wave.1.fill" : v < 0.67 ? "speaker.wave.2.fill" : "speaker.wave.3.fill";
    }

    public void Tick()
    {
        // Only a real difference is pushed, so a drag (which sets the value itself) isn't fought by the
        // reading that comes back.
        this.syncing = true;
        if (this.volume != null)
            Sync(this.volume, this.controls.Volume);
        if (this.brightness != null)
            Sync(this.brightness, this.controls.DisplayBrightness);
        this.syncing = false;
        this.ShowBrightness();

        this.mute?.SetSymbol(this.VolumeSymbol(), 13, Ui.Secondary);
        if (this.tools.Count > 0 && this.quick != null)
        {
            var current = this.quick.Bar;
            foreach (var (id, button) in this.tools)
            {
                if (current.FirstOrDefault(t => t.Id == id) is { } tool)
                    Style(button, tool);
            }
        }
        if (this.play != null && this.media.Current is { } now)
            this.play.SetSymbol(now.IsPlaying ? "pause.fill" : "play.fill", PlaySize);
    }

    static void Sync(Slider slider, float? value)
    {
        if (value is { } v && Math.Abs(slider.Value - v) > 0.005)
            slider.Value = v;
    }
}

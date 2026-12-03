using Notcho.Platform;
using Notcho.Services;
using Slider = Shiny.Maui.Controls.Slider;

namespace Notcho.Views;

/// <summary>
/// The controls under every tab: play/pause, volume and brightness. Kept current in place - the keys
/// and Control Centre move volume and brightness too. Either slider can be turned off in Settings, and
/// the other then takes the whole width; with neither, and no play button, the bar isn't shown at all.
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
    bool syncing;

    /// <param name="showPlay">False on the Media tab, which has its own transport right above.</param>
    /// <param name="showVolume">The volume slider is on in Settings.</param>
    /// <param name="showBrightness">The brightness slider is on in Settings; it shows only where the display's brightness can be set.</param>
    public ControlsBar(INowPlayingService media, SystemControlsService controls, bool showPlay, bool showVolume, bool showBrightness)
    {
        this.media = media;
        this.controls = controls;
        this.ColumnSpacing = 8;

        // The play button, then a star column for each slider shown: one alone fills the width.
        var cards = new List<View>();
        if (showVolume)
        {
            this.mute = Ui.SymbolButton(this.VolumeSymbol(), controls.ToggleMute, 13, Ui.Secondary, L.Mute, padding: new Thickness(2));
            cards.Add(this.SliderCard(this.mute, controls.Volume ?? 0, Ui.Teal, Ui.Purple, v => controls.SetVolume((float)v), out var volume));
            this.volume = volume;
        }
        var level = showBrightness ? controls.DisplayBrightness : null;
        if (level is { } brightness)
        {
            cards.Add(this.SliderCard(Ui.Symbol("sun.max.fill", 13, Ui.Secondary), brightness, Ui.Red, Ui.Yellow, v => controls.SetBrightness((float)v), out var slider));
            this.brightness = slider;
        }

        this.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        foreach (var card in cards)
        {
            this.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            this.Children.Add(card.At(column: this.ColumnDefinitions.Count - 1));
        }

        if (showPlay && media.Current is { } now)
        {
            this.play = Ui.SymbolButton(now.IsPlaying ? "pause.fill" : "play.fill", media.PlayPause, PlaySize, hint: L.PlayOrPause, background: Ui.Surface, padding: new Thickness(9));
            // With no sliders beside it, it sits at the start of the bar rather than stretched across it.
            this.play.HorizontalOptions = LayoutOptions.Start;
            this.Children.Add(this.play.At(column: 0));
        }

        this.IsVisible = this.Children.Count > 0;
    }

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

        this.mute?.SetSymbol(this.VolumeSymbol(), 13, Ui.Secondary);
        if (this.play != null && this.media.Current is { } now)
            this.play.SetSymbol(now.IsPlaying ? "pause.fill" : "play.fill", PlaySize);
    }

    static void Sync(Slider slider, float? value)
    {
        if (value is { } v && Math.Abs(slider.Value - v) > 0.005)
            slider.Value = v;
    }
}

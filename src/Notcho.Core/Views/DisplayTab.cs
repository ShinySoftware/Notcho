using Notcho.Platform;
using Notcho.Services;
using Slider = Shiny.Maui.Controls.Slider;

namespace Notcho.Views;

/// <summary>
/// Every connected monitor on a card of its own: its name and resolution, brightness and contrast sliders
/// where it answers to them (a short reason in their place where it doesn't), and its resolutions as
/// chips. A new resolution is a trial: a banner over the cards counts down to it going back, with Keep
/// and Revert. The countdown and the built-in panel's brightness (the keys move it too) update in place;
/// the cards are built again when the monitors are read again.
/// </summary>
sealed class DisplayTab : VerticalStackLayout, ILiveView
{
    const int ChipColumns = 4;
    /// <summary>Two cards show whole; more scroll, or show when the panel is dragged taller.</summary>
    const int CardsBeforeScrolling = 2;
    const double CardHeight = 168;

    readonly DisplayService display;
    readonly List<Slider> systemSliders = [];
    readonly Label? countdown;
    bool syncing;

    public DisplayTab(DisplayService display)
    {
        this.display = display;
        this.Spacing = 8;
        display.RefreshIfStale();

        if (!display.IsSupported)
        {
            this.Children.Add(TabParts.Message("Brightness, contrast and resolution can't be changed from here on this system."));
            return;
        }

        if (display.Pending is { } pending)
            this.Children.Add(this.Banner(pending, out this.countdown));
        else if (display.Problem is { } problem)
            this.Children.Add(Ui.Label(problem, 11, color: Ui.Orange));

        if (display.IsLoading)
        {
            this.Children.Add(TabParts.Message("Reading your displays…"));
            return;
        }
        if (display.Monitors.Count == 0)
        {
            this.Children.Add(TabParts.Message("No displays answered. Try again in a moment."));
            return;
        }

        var cards = new VerticalStackLayout { Spacing = 8 };
        foreach (var monitor in display.Monitors)
            cards.Children.Add(this.Card(monitor));

        this.Children.Add(display.Monitors.Count > CardsBeforeScrolling
            ? GrowingList.Attach(this, cards, CardsBeforeScrolling * CardHeight + 8)
            : cards);

        this.Tick();
    }

    /// <summary>"Keep this resolution?", the seconds left, and the two ways out.</summary>
    View Banner(PendingResolution pending, out Label countdown)
    {
        countdown = Ui.Label("", 11, color: Ui.Secondary);
        var text = new VerticalStackLayout
        {
            Spacing = 1,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                Ui.Label($"Keep {DisplayModes.Describe(pending.Mode)} on {pending.MonitorName}?", 13, bold: true),
                countdown
            }
        };
        var buttons = new HorizontalStackLayout
        {
            Spacing = 8,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                Ui.Chip("Revert", this.display.RevertMode, symbol: "arrow.uturn.backward"),
                Ui.Chip("Keep", this.display.KeepMode, selected: true, tint: Ui.Green, symbol: "checkmark")
            }
        };
        return Ui.Card(new Grid
        {
            ColumnSpacing = 10,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { Ui.Symbol("display", 18, Ui.Yellow).At(column: 0), text.At(column: 1), buttons.At(column: 2) }
        }, wash: Ui.Yellow);
    }

    View Card(MonitorState monitor)
    {
        var info = monitor.Info;
        var rows = new VerticalStackLayout { Spacing = 6 };

        var current = monitor.Current;
        var detail = current == null ? ""
            : current.RefreshRate > 0 ? $"{DisplayModes.Describe(current)} · {current.RefreshRate:0} Hz"
            : DisplayModes.Describe(current);
        var detailLabel = Ui.Label(detail, 11, color: Ui.Tertiary);
        detailLabel.HorizontalOptions = LayoutOptions.End;
        rows.Children.Add(new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children =
            {
                Ui.Symbol(info.IsBuiltIn ? "laptopcomputer" : "display", 14, Ui.Teal).At(column: 0),
                Ui.Label(monitor.Name, 13, bold: true).At(column: 1),
                detailLabel.At(column: 2)
            }
        });

        rows.Children.Add(this.SliderRow("sun.max.fill", info.CanControlBrightness, monitor.Brightness, info.BrightnessNote ?? "No brightness control", Ui.Red, Ui.Yellow,
            v => this.display.SetBrightness(monitor, v), info.Brightness == BrightnessVia.System));
        rows.Children.Add(this.SliderRow("circle.lefthalf.filled", info.CanControlContrast, monitor.Contrast, info.ContrastNote ?? "No contrast control", Ui.Indigo, Ui.Teal,
            v => this.display.SetContrast(monitor, v), false));

        rows.Children.Add(this.Resolutions(monitor));
        return Ui.Card(rows, new Thickness(12, 10));
    }

    /// <summary>An icon and a slider, or the icon dimmed and why there's no slider.</summary>
    View SliderRow(string symbol, bool enabled, float? value, string note, Color cold, Color hot, Action<float> changed, bool system)
    {
        View control;
        if (enabled)
        {
            var slider = Ui.Slider(0, 1, value ?? 0.5, 0.01, cold, hot);
            slider.ValueChangedEvent += (_, v) =>
            {
                if (!this.syncing)
                    changed((float)v);
            };
            if (system)
                this.systemSliders.Add(slider);
            control = slider;
        }
        else
        {
            control = Ui.Label(note, 11, color: Ui.Tertiary);
        }

        return new Grid
        {
            ColumnSpacing = 8,
            HeightRequest = 22,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            Children = { Ui.Symbol(symbol, 12, enabled ? Ui.Secondary : Ui.Tertiary).At(column: 0), control.At(column: 1) }
        };
    }

    /// <summary>The sensible resolutions as chips, four across, the current one filled and the native one starred.</summary>
    View Resolutions(MonitorState monitor)
    {
        var info = monitor.Info;
        if (!info.CanChangeResolution)
            return Ui.Label(info.ResolutionNote ?? "Resolution can't be changed here", 11, color: Ui.Tertiary);

        var hiDpi = monitor.Modes.Any(m => m.IsHiDpi);
        var grid = new Grid { ColumnSpacing = 6, RowSpacing = 6 };
        for (var c = 0; c < ChipColumns; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        var rowCount = (monitor.Modes.Count + ChipColumns - 1) / ChipColumns;
        for (var r = 0; r < rowCount; r++)
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

        var trying = this.display.Pending != null;
        for (var i = 0; i < monitor.Modes.Count; i++)
        {
            var mode = monitor.Modes[i];
            var chip = Ui.Chip(
                DisplayModes.Describe(mode),
                () => this.display.SetMode(monitor, mode),
                selected: mode.IsCurrent,
                tint: Ui.Teal,
                symbol: mode.IsNative || mode.IsDefault ? "star.fill" : null
            );
            // One trial at a time: the others wait for it to be kept or reverted.
            chip.Opacity = trying && !mode.IsCurrent ? 0.4 : 1;
            grid.Children.Add(chip.At(row: i / ChipColumns, column: i % ChipColumns));
        }

        var caption = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children =
            {
                Ui.Caption(hiDpi ? "Looks like" : "Resolution").At(column: 0),
                new HorizontalStackLayout
                {
                    Spacing = 3,
                    Children = { Ui.Symbol("star.fill", 8, Ui.Tertiary), Ui.Label(hiDpi ? "default" : "native", 10, color: Ui.Tertiary) }
                }.At(column: 1)
            }
        };
        return new VerticalStackLayout { Spacing = 4, Children = { caption, grid } };
    }

    public void Tick()
    {
        if (this.countdown != null)
        {
            var seconds = (int)Math.Ceiling(this.display.PendingRemaining.TotalSeconds);
            this.countdown.Text = seconds == 1 ? "Going back in 1 second" : $"Going back in {seconds} seconds";
        }

        // The keys and the controls bar move the built-in panel too; only a real difference is pushed, so
        // a drag isn't fought by the reading that comes back.
        if (this.systemSliders.Count > 0 && this.display.SystemBrightness is { } brightness)
        {
            this.syncing = true;
            foreach (var slider in this.systemSliders.Where(s => Math.Abs(s.Value - brightness) > 0.005))
                slider.Value = brightness;
            this.syncing = false;
        }
    }
}

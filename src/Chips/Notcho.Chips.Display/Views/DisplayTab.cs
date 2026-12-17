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
/// <para>
/// Where the system can make virtual displays, each one Notcho made gets a card of its own (its size, a window to
/// show it in, Remove), and a card at the end adds one.
/// </para>
/// </summary>
sealed class DisplayTab : VerticalStackLayout, ILiveView
{
    const int ChipColumns = 4;
    /// <summary>Two cards show whole; more scroll, or show when the panel is dragged taller.</summary>
    const int CardsBeforeScrolling = 2;
    const double CardHeight = 168;

    readonly DisplayService display;
    readonly VirtualDisplayService virtualDisplays;
    readonly DisplayTabLocalized l;
    readonly List<Slider> systemSliders = [];
    readonly Label? countdown;
    bool syncing;

    public DisplayTab(DisplayService display, VirtualDisplayService virtualDisplays, DisplayTabLocalized l)
    {
        this.display = display;
        this.virtualDisplays = virtualDisplays;
        this.l = l;
        this.Spacing = 8;
        display.RefreshIfStale();

        if (!display.IsSupported)
        {
            this.Children.Add(TabParts.Message(l.Unsupported));
            return;
        }

        if (display.Pending is { } pending)
            this.Children.Add(this.Banner(pending, out this.countdown));
        else if (display.Problem is { } problem)
            this.Children.Add(Ui.Label(problem, 11, color: Ui.Orange));

        if (display.IsLoading)
        {
            this.Children.Add(TabParts.Message(l.Reading));
            return;
        }
        if (display.Monitors.Count == 0)
        {
            this.Children.Add(TabParts.Message(l.NoDisplays));
            return;
        }

        var cards = new VerticalStackLayout { Spacing = 8 };
        foreach (var monitor in display.Monitors)
            cards.Children.Add(virtualDisplays.Find(monitor.Info.Id) is { } spec ? this.VirtualCard(spec, monitor) : this.Card(monitor));
        // Made, but not in the monitors read yet: they're read again in a moment.
        var listed = display.Monitors.Select(m => virtualDisplays.Find(m.Info.Id)?.Serial).ToHashSet();
        foreach (var spec in virtualDisplays.Displays.Where(d => !listed.Contains(d.Serial)))
            cards.Children.Add(this.VirtualCard(spec, null));
        if (virtualDisplays.IsSupported)
            cards.Children.Add(this.AddCard());

        this.Children.Add(cards.Children.Count > CardsBeforeScrolling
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
                Ui.Label(this.l.KeepModeOnFormat(DisplayModes.Describe(pending.Mode), pending.MonitorName), 13, bold: true),
                countdown
            }
        };
        var buttons = new HorizontalStackLayout
        {
            Spacing = 8,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                Ui.Chip(this.l.Revert, this.display.RevertMode, symbol: "arrow.uturn.backward"),
                Ui.Chip(this.l.Keep, this.display.KeepMode, selected: true, tint: Ui.Green, symbol: "checkmark")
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
            : current.RefreshRate > 0 ? this.l.ModeAtRateFormat(DisplayModes.Describe(current), current.RefreshRate.ToString("0"))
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

        rows.Children.Add(this.SliderRow("sun.max.fill", info.CanControlBrightness, monitor.Brightness, info.BrightnessNote ?? this.l.NoBrightness, Ui.Red, Ui.Yellow,
            v => this.display.SetBrightness(monitor, v), info.Brightness == BrightnessVia.System));
        rows.Children.Add(this.SliderRow("circle.lefthalf.filled", info.CanControlContrast, monitor.Contrast, info.ContrastNote ?? this.l.NoContrast, Ui.Indigo, Ui.Teal,
            v => this.display.SetContrast(monitor, v), false));

        rows.Children.Add(this.Resolutions(monitor));
        return Ui.Card(rows, new Thickness(12, 10));
    }

    /// <summary>
    /// One of Notcho's virtual displays: its size (changed by making it again), a window to show it in, and Remove.
    /// No brightness or contrast: there's no panel. <paramref name="monitor"/> is null until it's been read.
    /// </summary>
    View VirtualCard(VirtualDisplaySpec spec, MonitorState? monitor)
    {
        var serial = spec.Serial;
        var shown = this.virtualDisplays.HasWindow(serial);
        var pill = Ui.Label(this.l.Virtual, 10, bold: true, color: Ui.Purple);
        // Linux's never show among the monitors, so theirs is the size asked for straight away.
        var waiting = monitor == null && this.virtualDisplays.ListedAsMonitor;
        var detail = Ui.Label(waiting ? this.l.SettingUp : VirtualDisplayPlan.Describe(spec), 11, color: Ui.Tertiary);
        detail.HorizontalOptions = LayoutOptions.End;
        var heading = new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children =
            {
                Ui.Symbol("display", 14, Ui.Purple).At(column: 0),
                Ui.Label(monitor?.Name ?? this.l.VirtualNameFormat(VirtualDisplayPlan.Describe(spec)), 13, bold: true).At(column: 1),
                pill.CenteredVertically().At(column: 2),
                detail.At(column: 3)
            }
        };

        var actions = new HorizontalStackLayout
        {
            Spacing = 6,
            Children =
            {
                Ui.Chip(shown ? this.l.HideWindow : this.l.ShowWindow, () =>
                {
                    if (this.virtualDisplays.HasWindow(serial))
                        _ = this.virtualDisplays.HideWindowAsync(serial);
                    else
                        this.virtualDisplays.ShowWindow(serial);
                }, selected: shown, tint: Ui.Purple, symbol: "macwindow", id: "VirtualDisplayWindow")
            }
        };
        if (shown)
            actions.Children.Add(Ui.Chip(this.l.OnTop, () => this.virtualDisplays.ToggleOnTop(serial), selected: this.virtualDisplays.IsOnTop(serial), symbol: "pin.fill", id: "VirtualDisplayOnTop"));
        actions.Children.Add(Ui.Chip(this.l.Remove, () => _ = this.virtualDisplays.RemoveAsync(serial), tint: Ui.Red, symbol: "xmark", id: "VirtualDisplayRemove"));

        var rows = new VerticalStackLayout { Spacing = 8, Children = { heading, actions, this.Sizes(spec) } };
        if (this.virtualDisplays.Note(serial) is { } note)
            rows.Children.Add(TabParts.Wrapped(Ui.Label(note, 11, color: Ui.Secondary)));
        if (this.virtualDisplays.WindowProblem(serial) is { } problem)
            rows.Children.Add(TabParts.Wrapped(Ui.Label(problem, 11, color: Ui.Orange)));
        return Ui.Card(rows, new Thickness(12, 10));
    }

    /// <summary>The sizes a virtual display can be, as chips, four across: the current one filled, or every one to add a display at.</summary>
    View Sizes(VirtualDisplaySpec? current)
    {
        var abilities = this.virtualDisplays.Abilities;
        var choices = VirtualDisplayPlan.Offered(abilities, false).Select(s => (s.Width, s.Height, HiDpi: false))
            .Concat(VirtualDisplayPlan.Offered(abilities, true).Select(s => (s.Width, s.Height, HiDpi: true)))
            .ToList();

        var grid = new Grid { ColumnSpacing = 6, RowSpacing = 6 };
        for (var c = 0; c < ChipColumns; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        for (var r = 0; r < (choices.Count + ChipColumns - 1) / ChipColumns; r++)
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

        for (var i = 0; i < choices.Count; i++)
        {
            var (width, height, hiDpi) = choices[i];
            var isCurrent = current is { } spec && spec.Width == width && spec.Height == height && spec.HiDpi == hiDpi;
            var text = VirtualDisplayPlan.Describe(new VirtualDisplaySpec(0, width, height, hiDpi));
            Action tapped = current is { } existing
                ? () =>
                {
                    if (!isCurrent)
                        _ = this.virtualDisplays.ResizeAsync(existing.Serial, width, height, hiDpi);
                }
                : () => _ = this.virtualDisplays.AddAsync(width, height, hiDpi);
            var chip = Ui.Chip(text, tapped, selected: isCurrent, tint: current == null ? Ui.Purple : Ui.Teal, symbol: current == null ? "plus" : null, id: $"VirtualDisplaySize{width}x{height}{(hiDpi ? "HiDpi" : "")}");
            grid.Children.Add(chip.At(row: i / ChipColumns, column: i % ChipColumns));
        }
        return grid;
    }

    /// <summary>
    /// Adding a virtual display: what it's for, a chip per size, and whether they come back when Notcho starts. Where
    /// the platform needs something first (Windows' driver), what's missing and the button that sees to it instead of
    /// the sizes.
    /// </summary>
    View AddCard()
    {
        var bringBack = this.virtualDisplays.BringBack;
        var heading = new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children =
            {
                Ui.Symbol("plus.rectangle.on.rectangle", 14, Ui.Purple).At(column: 0),
                Ui.Label(this.l.AddVirtual, 13, bold: true).At(column: 1),
                Ui.Chip(this.l.BringBack, () => this.virtualDisplays.BringBack = !bringBack, selected: bringBack, symbol: "arrow.clockwise", id: "VirtualDisplayBringBack").At(column: 2)
            }
        };
        var rows = new VerticalStackLayout
        {
            Spacing = 8,
            Children = { heading, TabParts.Wrapped(Ui.Label(this.l.AddVirtualHint, 11, color: Ui.Secondary)) }
        };
        if (this.virtualDisplays.Setup is { } setup)
            rows.Children.Add(this.SetupRow(setup));
        else if (this.virtualDisplays.IsBusy)
            rows.Children.Add(TabParts.Wrapped(Ui.Label(this.l.Changing, 11, color: Ui.Tertiary)));
        else if (this.virtualDisplays.CanAdd)
            rows.Children.Add(this.Sizes(null));
        else
            rows.Children.Add(TabParts.Wrapped(Ui.Label(this.l.AllInUse, 11, color: Ui.Tertiary)));
        if (this.virtualDisplays.Problem is { } problem)
            rows.Children.Add(TabParts.Wrapped(Ui.Label(problem, 11, color: Ui.Orange)));
        return Ui.Card(rows, new Thickness(12, 10));
    }

    /// <summary>What the platform needs before a display can be made, and the button that sees to it (or that it's under way).</summary>
    View SetupRow(VirtualDisplaySetup setup)
    {
        var rows = new VerticalStackLayout { Spacing = 6, Children = { TabParts.Wrapped(Ui.Label(setup.Reason, 11, color: Ui.Orange)) } };
        if (this.virtualDisplays.IsInstalling)
            rows.Children.Add(TabParts.Wrapped(Ui.Label(this.l.Installing, 11, color: Ui.Tertiary)));
        else if (setup.Action is { } action)
        {
            var install = Ui.Chip(action, () => _ = this.virtualDisplays.InstallAsync(), tint: Ui.Purple, symbol: "arrow.down.circle", id: "VirtualDisplayInstall");
            install.HorizontalOptions = LayoutOptions.Start;
            rows.Children.Add(install);
        }
        return rows;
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
            return Ui.Label(info.ResolutionNote ?? this.l.NoResolution, 11, color: Ui.Tertiary);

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
                Ui.Caption(hiDpi ? this.l.LooksLike : this.l.Resolution).At(column: 0),
                new HorizontalStackLayout
                {
                    Spacing = 3,
                    Children = { Ui.Symbol("star.fill", 8, Ui.Tertiary), Ui.Label(hiDpi ? this.l.Default : this.l.Native, 10, color: Ui.Tertiary) }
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
            this.countdown.Text = seconds == 1 ? this.l.GoingBackOne : this.l.GoingBackFormat(seconds)
;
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

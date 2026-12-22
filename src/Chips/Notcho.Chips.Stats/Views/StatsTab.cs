using Notcho.Platform;
using Notcho.Services;
using Shiny.Controls.Gauge;
using SpeedGauge = Shiny.Maui.Controls.Gauge;

namespace Notcho.Views;

/// <summary>
/// System: CPU, GPU and memory as rings, recent CPU as a chart, then network and disk rates. Sampled once
/// a second, and only while this tab is the one on screen. Then who the computer is on the network: its host name,
/// its local address and the one the internet sees, each copied by a click, and how long it's been up. Under them, side by
/// side, the space on each drive and the speed test, whose gauge shows the last result and revs with the readings while a
/// test runs, with the tests before it as bars under it.
/// </summary>
/// <remarks>
/// The panel gives a tab at least the height it needs and can be dragged taller, so the last row takes
/// whatever room is left over and the two cards there stretch to fill it together.
/// </remarks>
sealed class StatsTab : Grid, ILiveView, IDisposable
{
    const double RingSize = 46;

    /// <summary>The speed gauge's dial, square: room for its ticks, readout and units in half a card's width.</summary>
    const double GaugeSize = 124;

    /// <summary>More drives than this and the rest are left off: the tab would run off the screen.</summary>
    const int MaxDrives = 6;

    /// <summary>The width of a card in the lower row, inside its padding, for drawings that fill it.</summary>
    const double HalfWidth = (Ui.ContentWidth - 8) / 2 - 24;

    readonly SystemStatsService stats;
    readonly SpeedTestService speedTest;
    readonly NetworkIdentity identity;
    readonly IClipboardWatcher clipboard;
    readonly AddressCell host, local, internet, uptime;
    readonly StatsTabLocalized l;
    readonly RingCard cpu, gpu, memory;
    readonly SparkDrawable spark = new() { Stroke = Ui.Teal };
    readonly GraphicsView sparkView;
    readonly Label cpuNow, netIn, netOut, diskRead, diskWrite;

    // The drives: the ones the rows were built for, by mount, and a row for each. A drive coming or going
    // builds the rows again in their host, and leaves the rest of the tab, the speed gauge mid-swing among it, alone.
    readonly ContentView drivesHost = new();
    readonly List<DriveRow> driveRows = [];
    string? builtDrives;

    // The speed test. The buttons and the progress bar are always there, shown or hidden as a test starts
    // and stops, so the gauge carries on through both rather than being built again from rest.
    readonly SpeedGauge gauge;
    readonly Label download, upload, latency, jitter, speedStatus;
    readonly CapsuleDrawable progress = new() { Fill = Ui.Teal, Track = Ui.Raised };
    readonly GraphicsView progressView;
    readonly SpeedHistoryDrawable history = new();
    readonly GraphicsView historyView;
    readonly Label historyCaption;
    readonly View historyBlock;
    readonly View startButton, stopButton;
    bool wasRunning;
    bool subscribed;
    bool disposed;

    sealed record RingCard(RingDrawable Ring, GraphicsView View, Label Value, Label Detail);

    /// <summary>One of the addresses: what it is, the value a click copies, and a line under it.</summary>
    sealed record AddressCell(View View, Label Value, Label Detail);

    sealed record DriveRow(View Row, CapsuleDrawable Bar, GraphicsView BarView, Label Detail, Color Tint);

    public StatsTab(SystemStatsService stats, NetworkIdentity identity, IClipboardWatcher clipboard, StatsTabLocalized l)
    {
        this.stats = stats;
        this.identity = identity;
        this.clipboard = clipboard;
        this.l = l;
        this.speedTest = stats.SpeedTest;
        this.RowSpacing = 10;
        this.RowDefinitions =
        [
            new RowDefinition(GridLength.Auto),
            new RowDefinition(GridLength.Auto),
            new RowDefinition(GridLength.Auto),
            new RowDefinition(GridLength.Auto),
            new RowDefinition(GridLength.Star)
        ];

        RingCard NewRing(string name, Color color, out View card)
        {
            var ring = new RingDrawable { Fill = color, Thickness = 5 };
            var view = Drawing.View(ring, RingSize, RingSize);
            var value = Ui.Label("—", 17, bold: true);
            var detail = Ui.Label("", 10, color: Ui.Tertiary);
            card = Ui.Card(new HorizontalStackLayout
            {
                Spacing = 10,
                Children =
                {
                    view,
                    new VerticalStackLayout { Spacing = 0, VerticalOptions = LayoutOptions.Center, Children = { Ui.Caption(name, color), value, detail } }
                }
            }, new Thickness(10));
            return new RingCard(ring, view, value, detail);
        }

        this.cpu = NewRing(l.Cpu, Ui.Teal, out var cpuCard);
        this.gpu = NewRing(l.Gpu, Ui.Purple, out var gpuCard);
        this.memory = NewRing(l.Memory, Ui.Green, out var memoryCard);
        this.Children.Add(new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)],
            Children = { cpuCard.At(column: 0), gpuCard.At(column: 1), memoryCard.At(column: 2) }
        }.At(row: 0));

        this.cpuNow = Ui.Label("", 10, bold: true, color: Ui.Teal);
        this.cpuNow.HorizontalOptions = LayoutOptions.End;
        this.sparkView = Drawing.View(this.spark, Ui.ContentWidth - 24, 40);
        this.sparkView.HorizontalOptions = LayoutOptions.Fill;
        this.Children.Add(Ui.Card(new VerticalStackLayout
        {
            Spacing = 6,
            Children =
            {
                new Grid
                {
                    ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
                    Children = { Ui.Caption(l.CpuHistory).At(column: 0), this.cpuNow.At(column: 1) }
                },
                this.sparkView
            }
        }).At(row: 1));

        View Rate(string symbol, Color color, out Label value)
        {
            value = Ui.Label("—", 12, bold: true);
            return new HorizontalStackLayout { Spacing = 6, Children = { Ui.Symbol(symbol, 12, color), value } };
        }

        View Pair(string caption, View first, View second)
            => Ui.Card(new VerticalStackLayout
            {
                Spacing = 4,
                Children = { Ui.Caption(caption), new HorizontalStackLayout { Spacing = 18, Children = { first, second } } }
            });

        this.Children.Add(new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)],
            Children =
            {
                Pair(l.Network, Rate("arrow.down.circle.fill", Ui.Blue, out this.netIn), Rate("arrow.up.circle.fill", Ui.Pink, out this.netOut)).At(column: 0),
                Pair(l.Disk, Rate("arrow.down.doc.fill", Ui.Orange, out this.diskRead), Rate("arrow.up.doc.fill", Ui.Yellow, out this.diskWrite)).At(column: 1)
            }
        }.At(row: 2));

        this.host = this.NewAddress(l.HostName, "desktopcomputer", Ui.Teal);
        this.local = this.NewAddress(l.LocalNetwork, "network", Ui.Green);
        this.internet = this.NewAddress(l.Internet, "globe", Ui.Blue);
        this.uptime = this.NewAddress(l.Uptime, "clock", Ui.Orange, copies: false);
        this.Children.Add(Ui.Card(new Grid
        {
            ColumnSpacing = 12,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star), new ColumnDefinition(new GridLength(0.8, GridUnitType.Star))],
            Children = { this.host.View.At(column: 0), this.local.View.At(column: 1), this.internet.View.At(column: 2), this.uptime.View.At(column: 3) }
        }, new Thickness(12, 8)).At(row: 3));
        this.ShowAddresses();
        this.ShowUptime();

        // The drives on the left, the speed test on the right.
        stats.RefreshDrives();
        this.drivesHost.Content = this.BuildDrives();
        var drivesCard = Ui.Card(new VerticalStackLayout { Spacing = 8, Children = { Ui.Caption(l.Drives), this.drivesHost } });

        this.gauge = this.NewGauge();
        this.FitGauge(this.speedTest.Last is { } last ? SpeedTestMath.GaugeMaximum(last.DownloadMbps) : SpeedTestMath.DefaultGaugeMaximum);
        this.download = Ui.Label("—", 15, bold: true);
        this.upload = Ui.Label("—", 15, bold: true);
        this.latency = Ui.Label("—", 15, bold: true);
        this.jitter = Ui.Label("", 10, color: Ui.Tertiary);
        this.jitter.VerticalOptions = LayoutOptions.Center;
        this.speedStatus = TabParts.Wrapped(Ui.Label("", 10, color: Ui.Secondary), lines: 2);
        this.progressView = Drawing.View(this.progress, HalfWidth, 3);
        this.progressView.HorizontalOptions = LayoutOptions.Fill;
        this.historyView = Drawing.View(this.history, HalfWidth, 30);
        this.historyView.HorizontalOptions = LayoutOptions.Fill;
        this.historyCaption = Ui.Label("", 10, color: Ui.Tertiary);
        this.historyCaption.LineBreakMode = LineBreakMode.TailTruncation;
        this.historyBlock = new VerticalStackLayout { Spacing = 3, Margin = new Thickness(0, 4, 0, 0), Children = { this.historyView, this.historyCaption } };
        this.startButton = Ui.Chip(l.TestSpeed, this.speedTest.Toggle, tint: Ui.Teal, symbol: "speedometer");
        this.stopButton = Ui.Chip(l.Stop, this.speedTest.Toggle, symbol: "stop.fill");
        this.wasRunning = this.speedTest.IsRunning;
        var speedCard = Ui.Card(this.BuildSpeed());

        this.Children.Add(new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Star)],
            Children = { drivesCard.At(column: 0), speedCard.At(column: 1) }
        }.At(row: 4));

        this.ShowSpeed();
        // Listening only while on screen, as the deck's keys do: a tab swapped out stops, one put back starts again.
        this.Subscribe(true);
        this.Loaded += (_, _) => this.Subscribe(true);
        this.Unloaded += (_, _) => this.Subscribe(false);

        // No sample here: Begin takes the baseline, and the first rates need a second of counters after it.
        stats.Begin();
        if (stats.Current is { } resumed)
            this.Show(resumed);
    }

    public void Tick()
    {
        this.Show(this.stats.Sample());
        this.TickDrives();
        this.identity.Tick();
        this.ShowUptime();
        // "Tested 2 minutes ago" keeps up with the clock. A test under way updates as it reports.
        if (!this.speedTest.IsRunning)
            this.ShowSpeed();
    }

    void Show(SystemStats s)
    {
        void Set(RingCard card, double? percent, string detail)
        {
            card.Ring.Value = (percent ?? 0) / 100;
            card.View.Invalidate();
            card.Value.Text = percent is { } p ? this.l.PercentFormat(p.ToString("0")) : "—";
            card.Detail.Text = detail;
        }

        Set(this.cpu, s.CpuPercent, this.l.InUse);
        Set(this.gpu, s.GpuPercent, s.GpuPercent == null ? this.l.NotReported : this.l.InUse);
        Set(this.memory, s.MemoryPercent, this.l.UsedOfTotalFormat(SystemStatsService.Bytes(s.MemoryUsed), SystemStatsService.Bytes(s.MemoryTotal)));

        this.spark.Values = this.stats.CpuHistory;
        this.sparkView.Invalidate();
        this.cpuNow.Text = this.l.PercentFormat(s.CpuPercent.ToString("0"));

        this.netIn.Text = this.l.PerSecondFormat(SystemStatsService.Bytes(s.NetInPerSec));
        this.netOut.Text = this.l.PerSecondFormat(SystemStatsService.Bytes(s.NetOutPerSec));
        this.diskRead.Text = this.l.PerSecondFormat(SystemStatsService.Bytes(s.DiskReadPerSec));
        this.diskWrite.Text = this.l.PerSecondFormat(SystemStatsService.Bytes(s.DiskWritePerSec));
    }

    // ---------------------------------------------------------------------------------------------
    // Addresses
    // ---------------------------------------------------------------------------------------------

    AddressCell NewAddress(string caption, string symbol, Color color, bool copies = true)
    {
        var value = Ui.Label("—", 13, bold: true);
        value.LineBreakMode = LineBreakMode.MiddleTruncation;
        value.MaxLines = 1;
        var detail = Ui.Label("", 10, color: Ui.Tertiary);
        detail.LineBreakMode = LineBreakMode.MiddleTruncation;
        detail.MaxLines = 1;
        var stack = new VerticalStackLayout
        {
            Spacing = 1,
            Children =
            {
                new HorizontalStackLayout { Spacing = 4, Children = { Ui.Symbol(symbol, 10, color), Ui.Caption(caption, color) } },
                value,
                detail
            }
        };
        AddressCell? cell = null;
        var border = new Border { StrokeThickness = 0, BackgroundColor = Colors.Transparent, Content = stack };
        var view = copies ? border.Pressable(() => this.Copy(cell!)) : border;
        cell = new AddressCell(view, value, detail);
        return cell;
    }

    /// <summary>The host name, the best local address and the internet's, each with what more there is to say under it.</summary>
    void ShowAddresses()
    {
        var name = NetworkIdentity.HostName;
        var shortName = name.Split('.')[0];
        Set(this.host, shortName, name == shortName ? "" : name, name);

        var local = this.identity.Local;
        if (local.Count == 0)
            Set(this.local, null, this.l.NotConnected, null);
        else
            Set(this.local, local[0].Address.ToString(), local.Count == 1 ? local[0].Interface : this.l.AndMoreFormat(local[0].Interface, local.Count - 1),
                String.Join("\n", local.Select(a => $"{a.Address}  {a.Interface}")));

        var internet = this.identity.Internet;
        var main = internet?.V4 ?? internet?.V6;
        var other = internet?.V4 != null ? internet.V6 : null;
        var detail = other?.ToString() ?? (this.identity.InternetFailed ? this.l.NoAnswer : internet == null ? this.l.Asking : "");
        Set(this.internet, main?.ToString(), detail, internet == null ? null : String.Join("\n", new[] { internet.V4, internet.V6 }.Where(a => a != null)));

        void Set(AddressCell cell, string? value, string under, string? tip)
        {
            cell.Value.Text = value ?? "—";
            cell.Value.TextColor = value == null ? Ui.Tertiary : Ui.Text;
            cell.Detail.Text = under;
            ToolTipProperties.SetText(cell.View, tip == null ? "" : this.l.ClickToCopyFormat(tip));
        }
    }

    /// <summary>How long since the computer started, and when that was: a day and time within the week, else the date.</summary>
    void ShowUptime()
    {
        if (this.stats.BootTime() is not { } boot)
        {
            this.uptime.Value.Text = "—";
            this.uptime.Detail.Text = "";
            return;
        }
        var now = DateTimeOffset.Now;
        var up = Services.Uptime.Since(boot, now);
        this.uptime.Value.Text = up.Say(
            (d, h) => this.l.UptimeDaysFormat(d, h),
            (h, m) => this.l.UptimeHoursFormat(h, m),
            m => this.l.UptimeMinutesFormat(m));
        var local = boot.ToLocalTime();
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        var when = now - boot < TimeSpan.FromDays(6)
            ? local.ToString("ddd " + culture.DateTimeFormat.ShortTimePattern, culture)
            : local.ToString(culture.DateTimeFormat.MonthDayPattern, culture);
        this.uptime.Detail.Text = this.l.SinceFormat(when);
        ToolTipProperties.SetText(this.uptime.View, local.ToString("f", culture));
    }

    /// <summary>Copies the address shown, and says so under it for a moment.</summary>
    void Copy(AddressCell cell)
    {
        var value = cell.Value.Text;
        if (String.IsNullOrEmpty(value) || value == "—")
            return;
        this.clipboard.SetText(value);
        cell.Detail.Text = this.l.Copied;
        cell.Detail.TextColor = Ui.Green;
        this.Dispatcher.StartTimer(TimeSpan.FromSeconds(1.5), () =>
        {
            cell.Detail.TextColor = Ui.Tertiary;
            this.ShowAddresses();
            return false;
        });
    }

    // ---------------------------------------------------------------------------------------------
    // Drives
    // ---------------------------------------------------------------------------------------------

    /// <summary>Which drives a list holds, to tell when one has come or gone. Null before the first reading.</summary>
    static string? DrivesKey(IReadOnlyList<VolumeReading>? drives)
        => drives == null ? null : String.Join('\n', drives.Take(MaxDrives).Select(d => d.Mount));

    View BuildDrives()
    {
        var drives = this.stats.Drives;
        this.builtDrives = DrivesKey(drives);
        this.driveRows.Clear();

        if (drives == null || drives.Count == 0)
            return Ui.Label(drives == null ? this.l.ReadingDrives : this.l.NoDrives, 11, color: Ui.Tertiary);

        var list = new VerticalStackLayout { Spacing = 10 };
        foreach (var drive in drives.Take(MaxDrives))
            list.Children.Add(this.BuildDrive(drive));
        return list;
    }

    /// <summary>A drive's name and how much is free on one line, with the bar under it. The longer description is its tooltip.</summary>
    View BuildDrive(VolumeReading drive)
    {
        var tint = drive.Kind switch
        {
            VolumeKind.Network => Ui.Indigo,
            VolumeKind.External => Ui.Orange,
            _ => Ui.Teal
        };
        var symbol = drive.Kind == VolumeKind.Network ? "network" : "externaldrive.fill";

        var name = Ui.Label(drive.Name, 12, bold: true);
        name.LineBreakMode = LineBreakMode.MiddleTruncation;
        var detail = Ui.Label("", 10, color: Ui.Secondary);
        detail.HorizontalOptions = LayoutOptions.End;
        detail.HorizontalTextAlignment = TextAlignment.End;
        detail.VerticalOptions = LayoutOptions.Center;

        var bar = new CapsuleDrawable { Fill = tint, Track = Ui.Raised };
        var barView = Drawing.View(bar, HalfWidth, 6);
        barView.HorizontalOptions = LayoutOptions.Fill;

        var view = new VerticalStackLayout
        {
            Spacing = 5,
            Children =
            {
                new Grid
                {
                    ColumnSpacing = 6,
                    ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
                    Children = { Ui.Symbol(symbol, 12, tint).At(column: 0), name.At(column: 1), detail.At(column: 2) }
                },
                barView
            }
        };

        var row = new DriveRow(view, bar, barView, detail, tint);
        this.driveRows.Add(row);
        ShowDrive(row, drive);
        return view;
    }

    /// <summary>Nearly full shows in orange, then red, whatever kind of drive it is.</summary>
    static void ShowDrive(DriveRow row, VolumeReading drive)
    {
        var used = drive.UsedFraction;
        row.Bar.Value = used;
        row.Bar.Fill = used >= 0.95 ? Ui.Red : used >= 0.85 ? Ui.Orange : row.Tint;
        row.BarView.Invalidate();
        row.Detail.Text = DriveFilter.Free(drive);
        ToolTipProperties.SetText(row.Row, DriveFilter.Describe(drive));
    }

    /// <summary>
    /// Asks for a fresh reading when the last is old (it's taken off the main thread), and shows whatever
    /// reading is there: in place when it's the same drives, or by building the rows again when a drive
    /// has come or gone.
    /// </summary>
    void TickDrives()
    {
        this.stats.RefreshDrives();
        var drives = this.stats.Drives;
        if (DrivesKey(drives) != this.builtDrives)
        {
            this.drivesHost.Content = this.BuildDrives();
            return;
        }

        foreach (var (row, drive) in this.driveRows.Zip(drives ?? []))
            ShowDrive(row, drive);
    }

    // ---------------------------------------------------------------------------------------------
    // Speed test
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// The speed gauge. A lively spring, so with the readings coming in ten times a second while a test runs
    /// the needle swings up and down with them like a rev counter, carrying its momentum from one to the next,
    /// and settles with a little overshoot on the result. It draws nothing behind itself: it sits on the card.
    /// </summary>
    SpeedGauge NewGauge() => new()
    {
        WidthRequest = GaugeSize,
        HeightRequest = GaugeSize,
        VerticalOptions = LayoutOptions.Center,
        Minimum = 0,
        Animation = GaugeAnimation.Spring,
        AnimationDuration = TimeSpan.FromMilliseconds(650),
        SpringDamping = 0.5,
        TrackThickness = 7,
        TrackColor = Ui.Raised,
        ValueArcColor = Ui.Blue,
        MinorTicksPerMajor = 1,
        TickColor = Ui.Tertiary,
        TickLabelFormat = "{0:0}",
        NeedleColor = Ui.Text,
        HubColor = Ui.Text,
        TextColor = Ui.Text,
        Units = "Mbps",
        Title = this.l.Download
    };

    /// <summary>
    /// The card's contents: the caption with the button beside it, the gauge with the figures beside it, a
    /// progress bar seen only while a test runs, and a line on when the last test was taken.
    /// </summary>
    View BuildSpeed()
    {
        static View Figure(string caption, Color color, string symbol, View value)
            => new VerticalStackLayout
            {
                Spacing = 0,
                Children =
                {
                    new HorizontalStackLayout { Spacing = 4, Children = { Ui.Symbol(symbol, 10, color), Ui.Caption(caption, color) } },
                    value
                }
            };

        var figures = new VerticalStackLayout
        {
            Spacing = 6,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                Figure(this.l.Download, Ui.Blue, "arrow.down.circle.fill", this.download),
                Figure(this.l.Upload, Ui.Pink, "arrow.up.circle.fill", this.upload),
                Figure(this.l.Latency, Ui.Green, "speedometer", new HorizontalStackLayout { Spacing = 6, Children = { this.latency, this.jitter } })
            }
        };

        // Both buttons in one cell, one of them hidden, so starting or stopping doesn't move anything.
        var buttons = new Grid { Children = { this.startButton, this.stopButton } };
        var header = new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { Ui.Caption(this.l.SpeedTest).CenteredVertically().At(column: 0), buttons.At(column: 1) }
        };

        var body = new Grid
        {
            ColumnSpacing = 10,
            ColumnDefinitions = [new ColumnDefinition(GaugeSize), new ColumnDefinition(GridLength.Star)],
            Children = { this.gauge.At(column: 0), figures.At(column: 1) }
        };

        return new VerticalStackLayout { Spacing = 6, Children = { header, body, this.progressView, this.speedStatus, this.historyBlock } };
    }

    /// <summary>Fits the dial to <paramref name="maximum"/>: five labelled steps, and a decimal in the readout on the smallest dial.</summary>
    void FitGauge(double maximum)
    {
        this.gauge.Maximum = maximum;
        this.gauge.MajorTickInterval = maximum / 5;
        this.gauge.ReadoutDecimals = maximum <= 10 ? 1 : 0;
    }

    /// <summary>
    /// Points the needle at <paramref name="mbps"/> and lets the gauge's spring take it there. The dial only
    /// ever grows while it's on screen, when a reading comes too near its end, so the needle never jumps
    /// down the dial under a reading that's already shown.
    /// </summary>
    void Rev(double mbps, Color tint, string title)
    {
        var fitted = SpeedTestMath.GaugeMaximum(mbps);
        if (fitted > this.gauge.Maximum)
            this.FitGauge(fitted);

        this.gauge.ValueArcColor = tint;
        this.gauge.Title = title;
        this.gauge.Value = mbps;
    }

    void Subscribe(bool on)
    {
        if (on == this.subscribed || (on && this.disposed))
            return;
        this.subscribed = on;
        if (on)
        {
            this.speedTest.Changed += this.OnSpeedChanged;
            this.identity.Changed += this.OnIdentityChanged;
            // Anything that happened while it was away.
            this.OnSpeedChanged(this, EventArgs.Empty);
            this.OnIdentityChanged(this, EventArgs.Empty);
        }
        else
        {
            this.speedTest.Changed -= this.OnSpeedChanged;
            this.identity.Changed -= this.OnIdentityChanged;
        }
    }

    void OnIdentityChanged(object? sender, EventArgs e) => this.Dispatcher.Dispatch(this.ShowAddresses);

    void OnSpeedChanged(object? sender, EventArgs e) => this.Dispatcher.Dispatch(this.ShowSpeed);

    /// <summary>
    /// Swapped out of the panel: stops listening to the speed test, as the deck's grid does, rather than relying
    /// on <see cref="VisualElement.Unloaded"/> alone, which a tab never put on screen doesn't get.
    /// </summary>
    public void Dispose()
    {
        if (this.disposed)
            return;
        this.Subscribe(false);
        this.disposed = true;
    }

    /// <summary>
    /// The test under way as it goes, or the last result with how long ago it was taken. A test starting
    /// swings the needle out to the end of the dial and back, the way an engine is revved before it moves off.
    /// </summary>
    void ShowSpeed()
    {
        var running = this.speedTest.IsRunning;
        if (running && !this.wasRunning)
            this.gauge.Sweep();
        this.wasRunning = running;

        this.startButton.IsVisible = !running;
        this.stopButton.IsVisible = running;
        this.progressView.Opacity = running ? 1 : 0;

        var last = this.speedTest.Last;
        this.ShowHistory();
        if (this.speedTest.Progress is { } progress)
            this.ShowRunning(progress, last);
        else
            this.ShowLast(last);
    }

    /// <summary>
    /// A test under way: the gauge on the transfer going now, each figure measured so far in white, and the
    /// last test's figures, dimmed, for those it hasn't reached yet.
    /// </summary>
    void ShowRunning(SpeedTestProgress progress, SpeedTestResult? last)
    {
        var (live, tint, title) = progress.Phase switch
        {
            SpeedTestPhase.Latency => (0d, Ui.Green, this.l.Latency),
            SpeedTestPhase.Download => (progress.Mbps ?? 0, Ui.Blue, this.l.Download),
            _ => (progress.Mbps ?? 0, Ui.Pink, this.l.Upload)
        };
        this.Rev(live, tint, title);

        var downloadNow = progress.Phase switch
        {
            SpeedTestPhase.Download => progress.Mbps,
            SpeedTestPhase.Upload => progress.DownloadMbps,
            _ => null
        };
        var uploadNow = progress.Phase == SpeedTestPhase.Upload ? progress.Mbps : null;

        Figure(this.download, downloadNow is { } down ? SpeedTestMath.Format(down) : null, last is null ? null : SpeedTestMath.Format(last.DownloadMbps));
        Figure(this.upload, uploadNow is { } up ? SpeedTestMath.Format(up) : null, last is null ? null : SpeedTestMath.Format(last.UploadMbps));
        Figure(this.latency, progress.LatencyMs is { } ms ? this.Ms(ms) : null, last is null ? null : this.Ms(last.LatencyMs));
        this.jitter.Text = "";

        this.progress.Value = progress.Fraction;
        this.progressView.Invalidate();

        var doing = progress.Phase switch
        {
            SpeedTestPhase.Latency => this.l.MeasuringLatency,
            SpeedTestPhase.Download => this.l.TestingDownload,
            _ => this.l.TestingUpload
        };
        this.speedStatus.Text = last is null ? doing : this.l.DoingLastTestedFormat(doing, Ago(last));
    }

    /// <summary>No test running: the last result, the gauge resting on its download speed.</summary>
    void ShowLast(SpeedTestResult? last)
    {
        this.Rev(last?.DownloadMbps ?? 0, Ui.Blue, this.l.Download);

        Figure(this.download, last is null ? null : SpeedTestMath.Format(last.DownloadMbps), null);
        Figure(this.upload, last is null ? null : SpeedTestMath.Format(last.UploadMbps), null);
        Figure(this.latency, last is null ? null : this.Ms(last.LatencyMs), null);
        this.jitter.Text = last is null ? "" : this.l.JitterFormat(last.JitterMs.ToString("0.#"));

        var status = last is null ? this.l.NeverTested : this.l.TestedFormat(Ago(last));
        this.speedStatus.Text = this.speedTest.Problem is { } p ? this.l.WithProblemFormat(p, status) : status;
    }

    /// <summary>The tests kept as bars, download and upload, with the range of downloads under them; hidden until there are two.</summary>
    void ShowHistory()
    {
        var all = this.speedTest.History;
        this.historyBlock.IsVisible = all.Count >= 2;
        if (all.Count < 2)
            return;
        this.history.Results = all;
        this.historyView.Invalidate();
        this.historyCaption.Text = this.l.HistoryFormat(all.Count, SpeedTestMath.Format(all.Min(r => r.DownloadMbps)), SpeedTestMath.Format(all.Max(r => r.DownloadMbps)));
        ToolTipProperties.SetText(this.historyView, String.Join("\n", all.Reverse().Select(r =>
            this.l.HistoryLineFormat(r.When.ToLocalTime().ToString("g", System.Globalization.CultureInfo.CurrentCulture), SpeedTestMath.Format(r.DownloadMbps), SpeedTestMath.Format(r.UploadMbps)))));
    }

    /// <summary>A figure measured now, in white; else the one from before, dimmed; else a dash.</summary>
    static void Figure(Label label, string? now, string? before)
    {
        label.Text = now ?? before ?? "—";
        label.TextColor = now != null ? Ui.Text : Ui.Tertiary;
    }

    /// <summary>A latency in whole milliseconds.</summary>
    string Ms(double ms) => this.l.MillisecondsFormat(ms.ToString("0"));

    static string Ago(SpeedTestResult result) => SpeedTestMath.Ago(DateTimeOffset.UtcNow - result.When);
}

/// <summary>
/// The speed tests kept, oldest on the left: a pair of bars each, download in blue and upload in pink, on one scale so
/// the two can be compared, the newest pair brighter.
/// </summary>
sealed class SpeedHistoryDrawable : IDrawable
{
    public IReadOnlyList<SpeedTestResult> Results { get; set; } = [];

    public void Draw(ICanvas canvas, RectF rect)
    {
        var results = this.Results;
        if (results.Count == 0)
            return;
        var top = Math.Max(1, results.Max(r => Math.Max(r.DownloadMbps, r.UploadMbps)));
        var slot = rect.Width / SpeedTestLog.Keep;
        var bar = Math.Max(1.5f, slot * 0.32f);
        // Right-aligned, so the newest is always in the same place and the bars fill in from the right.
        var start = rect.Right - slot * results.Count;
        foreach (var (result, i) in results.Select((r, i) => (r, i)))
        {
            var newest = i == results.Count - 1;
            var x = start + i * slot + (slot - 2 * bar - 1) / 2;
            float Height(double mbps) => Math.Max(1.5f, (float)(mbps / top) * rect.Height);
            canvas.FillColor = Ui.Blue.WithAlpha(newest ? 1f : 0.55f);
            canvas.FillRoundedRectangle(x, rect.Bottom - Height(result.DownloadMbps), bar, Height(result.DownloadMbps), 1);
            canvas.FillColor = Ui.Pink.WithAlpha(newest ? 1f : 0.55f);
            canvas.FillRoundedRectangle(x + bar + 1, rect.Bottom - Height(result.UploadMbps), bar, Height(result.UploadMbps), 1);
        }
    }
}

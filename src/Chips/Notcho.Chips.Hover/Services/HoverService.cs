using System.Globalization;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Microsoft.Maui.Controls.Shapes;
using Shiny.Maui.Controls.Desktop.FileDrop;
using Notcho.Chips;
using Notcho.Platform;
using Notcho.Views;

namespace Notcho.Services;

/// <summary>
/// Resting the pointer over the system's own icons: over the menu bar's battery, sound, clock, Wi-Fi or Now Playing a line
/// about it, as a side's readings are; over a Dock app every window it has, the minimised ones too, a click bringing one
/// forward, and files carried there and let go on the window opened with the app. Through the head's
/// <see cref="IDesktopIcons"/> (a Mac's alone) and the side notches' window (<see cref="ISideWindows"/>), which never takes
/// the keyboard.
/// </summary>
/// <remarks>
/// The pointer is looked at on a timer only while one of the two is on: every 250 ms away from the displays' edges, every
/// 60 ms near one, and the icons are read again at most every two seconds, and only near an edge. Nothing while presentation
/// mode is on.
/// </remarks>
public sealed partial class HoverService : IChipLifecycle
{
    static readonly TimeSpan Far = TimeSpan.FromMilliseconds(250);
    static readonly TimeSpan Near = TimeSpan.FromMilliseconds(60);
    static readonly TimeSpan IconsFor = TimeSpan.FromSeconds(2);
    static readonly TimeSpan LeaveAfter = TimeSpan.FromMilliseconds(300);
    const double Width = 280;
    const double Padding = 12;
    const double RowHeight = 30;
    const double HeaderHeight = 26;
    const int MostRows = 12;

    readonly HoverSettings settings;
    readonly IDesktopIcons? icons;
    readonly ISideWindows? windows;
    readonly IBatteryReader? battery;
    readonly IAudioControl? audio;
    readonly ISoundDevices? sound;
    readonly INowPlayingService? playing;
    readonly IFileDrag? drag;
    readonly IFileDropService? fileDrop;
    readonly IPresentationMode? presentation;
    readonly IDispatcher dispatcher;
    readonly HoverServiceLocalized l;
    readonly TimeProvider time;
    IDispatcherTimer? timer;
    bool started;
    bool watchingDrags;
    DateTimeOffset iconsAt = DateTimeOffset.MinValue;
    IReadOnlyList<MenuBarIcon> menuBar = [];
    IReadOnlyList<DockIcon> dock = [];
    /// <summary>What the pointer rests on, by a key of its kind and place, and its rest.</summary>
    (string Key, SideRest Wait)? resting;
    /// <summary>What's shown: the icon's frame, the window's frame, and the Dock icon when it's an app's windows.</summary>
    (Rect Icon, Rect Frame, DockIcon? App)? shown;
    /// <summary>The folders window while it's up: the folder shown and its rows.</summary>
    (string Folder, IReadOnlyList<FolderRow> Rows)? folders;
    DateTimeOffset? leftAt;
    Window? window;
    ContentPage? page;

    public HoverService(
        HoverSettings settings,
        IEnumerable<IDesktopIcons> icons,
        IEnumerable<ISideWindows> windows,
        IEnumerable<IBatteryReader> battery,
        IEnumerable<IAudioControl> audio,
        IEnumerable<ISoundDevices> sound,
        IEnumerable<INowPlayingService> playing,
        IEnumerable<IFileDrag> drags,
        IEnumerable<IFileDropService> fileDrop,
        IEnumerable<IPresentationMode> presentation,
        IDispatcher dispatcher,
        HoverServiceLocalized l,
        TimeProvider? time = null)
    {
        this.settings = settings;
        this.icons = icons.FirstOrDefault();
        this.windows = windows.FirstOrDefault();
        this.battery = battery.FirstOrDefault();
        this.audio = audio.FirstOrDefault();
        this.sound = sound.FirstOrDefault();
        this.playing = playing.FirstOrDefault();
        this.drag = drags.FirstOrDefault();
        this.fileDrop = fileDrop.FirstOrDefault();
        this.presentation = presentation.FirstOrDefault();
        this.dispatcher = dispatcher;
        this.l = l;
        this.time = time ?? TimeProvider.System;
    }

    /// <summary>The head has the icons and a window to show beside them.</summary>
    public bool IsSupported => this.icons != null && this.windows != null;

    /// <summary>The head reads the menu bar's icons and the Dock; without them only dropping into folders is offered.</summary>
    public bool HasMenuBarAndDock => this.icons?.HasMenuBarAndDock == true;

    /// <summary>Accessibility is allowed.</summary>
    public bool IsTrusted => this.icons?.IsTrusted == true;

    public void RequestTrust() => this.icons?.RequestTrust();

    public Task StartAsync(CancellationToken ct)
    {
        if (!this.IsSupported)
            return Task.CompletedTask;
        this.started = true;
        this.settings.Changed += (_, _) => this.dispatcher.Dispatch(this.Follow);
        if (this.fileDrop != null)
            this.fileDrop.Dropped += (_, e) => this.dispatcher.Dispatch(() => this.Dropped(e));
        this.dispatcher.Dispatch(this.Follow);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        this.started = false;
        this.dispatcher.Dispatch(() =>
        {
            this.timer?.Stop();
            this.Hide();
            this.WatchDrags(false);
        });
        return Task.CompletedTask;
    }

    void Follow()
    {
        // Without the menu bar and the Dock (Windows), their switches mean nothing, whatever they say.
        var bars = this.HasMenuBarAndDock;
        var on = this.started && ((bars && (this.settings.HoverMenuBar || this.settings.HoverDock)) || this.settings.HoverFolders);
        this.WatchDrags(on && ((bars && this.settings.HoverDock) || this.settings.HoverFolders));
        if (!on)
        {
            this.timer?.Stop();
            this.Hide();
            return;
        }
        if (this.timer == null)
        {
            this.timer = this.dispatcher.CreateTimer();
            this.timer.Interval = Far;
            this.timer.Tick += (_, _) => this.Look();
        }
        if (!this.timer.IsRunning)
            this.timer.Start();
    }

    /// <summary>Notes drags (counted, as others watch them too) while the Dock's windows are on, so files carried there count.</summary>
    void WatchDrags(bool want)
    {
        if (this.drag == null || want == this.watchingDrags)
            return;
        this.watchingDrags = want;
        this.drag.Watch(want);
    }

    void Look()
    {
        if (this.windows == null || this.icons is not { IsTrusted: true } head || this.presentation?.IsOn == true)
        {
            this.Hide();
            return;
        }
        var pointer = this.windows.PointerPosition;
        var displays = this.windows.Displays().Select(d => d.Frame).ToList();
        var nowAt = this.time.GetUtcNow();
        // Files carried and held still over a folder's window, anywhere on the screen.
        if (this.settings.HoverFolders && this.LookForFolders(head, pointer, displays, nowAt))
            return;
        var near = HoverRules.NearAnEdge(displays, pointer) || this.shown != null;
        this.timer!.Interval = near ? Near : Far;
        if (!near)
        {
            this.resting = null;
            return;
        }
        var now = nowAt;
        if (now - this.iconsAt >= IconsFor)
        {
            this.iconsAt = now;
            this.menuBar = this.settings.HoverMenuBar ? head.MenuBarIcons() : [];
            this.dock = this.settings.HoverDock ? head.DockIcons() : [];
        }
        if (this.shown is { } up)
        {
            if (HoverRules.Keeps(up.Icon, up.Frame, pointer))
            {
                this.leftAt = null;
                return;
            }
            this.leftAt ??= now;
            if (now - this.leftAt.Value < LeaveAfter)
                return;
            this.Hide();
        }
        var button = this.windows.IsButtonDown;
        var carrying = button && this.watchingDrags && this.drag?.Dragged().Count > 0;
        var menuIcon = HoverRules.Over(this.menuBar, i => i.Frame, pointer);
        var dockIcon = menuIcon == null ? HoverRules.Over(this.dock, i => i.Frame, pointer) : null;
        var key = menuIcon != null ? "menu." + menuIcon.Kind : dockIcon != null ? "dock." + (dockIcon.AppPath ?? dockIcon.Title) : null;
        if (key == null)
        {
            this.resting = null;
            return;
        }
        if (this.resting?.Key != key)
            this.resting = (key, new SideRest());
        // A button held is a click or a drag of the icon itself, never a rest; files carried to an app's icon are.
        if (!this.resting.Value.Wait.Update(true, button && !(carrying && dockIcon != null), now, TimeSpan.FromMilliseconds(this.settings.HoverRest)))
            return;
        var display = HoverRules.DisplayOf(displays, menuIcon?.Frame ?? dockIcon!.Frame);
        if (menuIcon != null)
            this.ShowReading(menuIcon, display);
        else
            this.ShowWindows(head, dockIcon!, display, carrying);
    }

    void ShowReading(MenuBarIcon icon, Rect display)
    {
        var (symbol, title, lines) = this.Reading(icon.Kind);
        var height = Padding * 2 + HeaderHeight + lines.Count * 18;
        var frame = HoverRules.UnderMenuBar(icon.Frame, new Size(Width, height), display);
        var stack = new VerticalStackLayout { Spacing = 2 };
        stack.Add(Header(symbol, title));
        foreach (var line in lines)
            stack.Add(Ui.Label(line, 12, color: Ui.Secondary));
        this.Show(icon.Frame, frame, null, stack);
        Usage.Action("hover.reading", ("kind", icon.Kind.ToString()));
    }

    /// <summary>The reading over an icon: its symbol, its name and a line or two, from what the head already has.</summary>
    internal (string Symbol, string Title, IReadOnlyList<string> Lines) Reading(MenuBarIconKind kind)
    {
        switch (kind)
        {
            case MenuBarIconKind.Battery:
            {
                var reading = this.battery?.Read();
                var line = reading is not { } b
                    ? this.l.NoBattery
                    : this.l.BatteryFormat(Math.Round(b.Percent).ToString(CultureInfo.CurrentCulture), b.Charging ? this.l.Charging : b.OnPower ? this.l.OnPower : this.l.OnBattery);
                return ("battery.75percent", this.l.Battery, [line]);
            }
            case MenuBarIconKind.Sound:
            {
                var output = this.sound?.IsSupported == true ? this.sound.Devices().FirstOrDefault(d => d.IsDefault && d.Direction == AudioDirection.Output) : null;
                var level = this.audio?.IsMuted == true ? this.l.Muted
                    : this.audio?.Volume is { } volume ? this.l.VolumeFormat(Math.Round(volume * 100).ToString(CultureInfo.CurrentCulture)) : this.l.NoVolume;
                return ("speaker.wave.2.fill", this.l.Sound, output != null ? [output.Name, level] : [level]);
            }
            case MenuBarIconKind.Clock:
            {
                var now = TimeZoneInfo.ConvertTime(this.time.GetUtcNow(), this.time.LocalTimeZone);
                var week = ISOWeek.GetWeekOfYear(now.DateTime);
                var utc = this.time.GetUtcNow().ToString("t", CultureInfo.CurrentCulture);
                return ("clock", now.ToString("D", CultureInfo.CurrentCulture), [this.l.WeekFormat(week.ToString(CultureInfo.CurrentCulture), now.DayOfYear.ToString(CultureInfo.CurrentCulture)), this.l.UtcFormat(utc)]);
            }
            case MenuBarIconKind.WiFi:
                return ("wifi", this.l.Network, this.NetworkLines());
            default:
            {
                var track = this.playing?.Current;
                if (track == null)
                    return ("music.note", this.l.NowPlaying, [this.l.NothingPlaying]);
                var who = String.IsNullOrWhiteSpace(track.Artist) ? track.Player : track.Artist;
                var where = track.Duration > 0 ? this.l.PlaceFormat(HoverRules.Clock(this.playing!.Position), HoverRules.Clock(track.Duration)) : track.Player;
                return (track.IsPlaying ? "play.fill" : "pause.fill", track.Title, [who, where]);
            }
        }
    }

    /// <summary>The connection that reaches out (up, with a gateway): its name, its address and its speed.</summary>
    IReadOnlyList<string> NetworkLines()
    {
        try
        {
            var up = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .Select(n => (Interface: n, Properties: n.GetIPProperties()))
                .FirstOrDefault(n => n.Properties.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork));
            if (up.Interface == null)
                return [this.l.Offline];
            var address = up.Properties.UnicastAddresses.FirstOrDefault(a => a.Address.AddressFamily == AddressFamily.InterNetwork)?.Address.ToString();
            var speed = up.Interface.Speed > 0 ? this.l.SpeedFormat((up.Interface.Speed / 1_000_000).ToString(CultureInfo.CurrentCulture)) : null;
            return new[] { up.Interface.Name, address, speed }.OfType<string>().ToList();
        }
        catch (NetworkInformationException)
        {
            return [this.l.Offline];
        }
    }

    void ShowWindows(IDesktopIcons head, DockIcon icon, Rect display, bool carrying)
    {
        var all = head.WindowsOf(icon);
        var rows = all.Take(MostRows).ToList();
        var height = Padding * 2 + HeaderHeight + Math.Max(1, rows.Count) * RowHeight + (carrying ? 18 : 0);
        var frame = HoverRules.BesideDock(icon.Frame, new Size(Width, height), display);
        var stack = new VerticalStackLayout { Spacing = 0 };
        stack.Add(Header("macwindow", icon.Title));
        if (rows.Count == 0)
            stack.Add(Ui.Label(icon.IsRunning ? this.l.NoWindows : this.l.NotRunning, 12, color: Ui.Secondary));
        foreach (var row in rows)
            stack.Add(this.Row(head, icon, row));
        if (carrying)
            stack.Add(Ui.Label(this.l.DropToOpenFormat(icon.Title), 11, color: Ui.Tertiary));
        this.Show(icon.Frame, frame, icon, stack);
        Usage.Action("hover.dock", ("windows", rows.Count.ToString(CultureInfo.InvariantCulture)), ("from", carrying ? "drag" : "rest"));
    }

    View Row(IDesktopIcons head, DockIcon icon, DockWindow window)
    {
        var title = Ui.Label(String.IsNullOrWhiteSpace(window.Title) ? this.l.Untitled : window.Title, 12, color: window.IsMinimized ? Ui.Secondary : Ui.Text);
        title.LineBreakMode = LineBreakMode.TailTruncation;
        title.VerticalOptions = LayoutOptions.Center;
        var symbol = Ui.Symbol(window.IsMinimized ? "minus.circle" : "macwindow", 12, Ui.Tertiary);
        symbol.VerticalOptions = LayoutOptions.Center;
        var row = new Border
        {
            StrokeThickness = 0,
            BackgroundColor = Colors.Transparent,
            StrokeShape = new RoundRectangle { CornerRadius = 6 },
            HeightRequest = RowHeight,
            Padding = new Thickness(6, 0),
            Content = new Grid
            {
                ColumnSpacing = 8,
                ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
                Children = { symbol.At(column: 0), title.At(column: 1) }
            }
        }.Pressable(() =>
        {
            head.Bring(icon, window);
            Usage.Action("hover.bring", ("minimized", window.IsMinimized ? "yes" : "no"));
            this.Hide();
        });
        Breadcrumbs.Named(row, "hover.window");
        return row;
    }

    static View Header(string symbol, string title)
    {
        var image = Ui.Symbol(symbol, 13, Ui.Secondary);
        image.VerticalOptions = LayoutOptions.Center;
        var label = Ui.Label(title, 13, bold: true);
        label.LineBreakMode = LineBreakMode.TailTruncation;
        label.VerticalOptions = LayoutOptions.Center;
        return new Grid
        {
            HeightRequest = HeaderHeight,
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            Children = { image.At(column: 0), label.At(column: 1) }
        };
    }

    /// <summary>The little window, made once and given new content, placed and shown.</summary>
    void Show(Rect icon, Rect frame, DockIcon? app, View content)
    {
        if (this.windows == null)
            return;
        this.shown = (icon, frame, app);
        this.leftAt = null;
        var card = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = OperatingSystem.IsWindows() ? 8 : 12 },
            Padding = new Thickness(Padding),
            WidthRequest = frame.Width,
            HeightRequest = frame.Height,
            Content = content
        };
        Ui.Paint(card, Ui.OpenFill);
        if (this.window == null || this.page == null)
        {
            this.page = new ContentPage { BackgroundColor = Colors.Transparent, Padding = 0, SafeAreaEdges = SafeAreaEdges.None, Content = card };
            var made = new Window(this.page) { Title = "Notcho Hover", Width = frame.Width, Height = frame.Height };
            made.HandlerChanged += (_, _) =>
            {
                if (made.Handler?.PlatformView == null || made != this.window)
                    return;
                this.windows.Configure(made);
                this.Place();
            };
            this.window = made;
            Application.Current?.OpenWindow(made);
            return;
        }
        this.page.Content = card;
        ((IView)this.page).InvalidateMeasure();
        this.Place();
    }

    void Place()
    {
        if (this.window?.Handler?.PlatformView == null || this.windows == null)
            return;
        if (this.shown is not { } up)
        {
            this.windows.SetVisible(this.window, false);
            return;
        }
        this.windows.SetFrame(this.window, up.Frame);
        this.windows.SetVisible(this.window, true);
    }

    void Hide()
    {
        if (this.shown == null)
            return;
        this.shown = null;
        this.folders = null;
        this.leftAt = null;
        // The pointer has to leave the icon before it opens again.
        this.resting?.Wait.Disarm();
        this.Place();
    }

    /// <summary>Files let go on an app's windows are opened with the app, as a drop on its icon would; on the folders, put there.</summary>
    void Dropped(FileDropEventArgs e)
    {
        if (this.window == null || e.Window != this.window)
            return;
        if (this.folders != null)
        {
            this.DroppedOnFolders(e);
            return;
        }
        if (this.shown is not { App: { } app } || this.icons == null)
            return;
        var paths = e.Files.Select(f => f.FullPath).OfType<string>().ToList();
        if (paths.Count == 0)
            return;
        this.icons.OpenFiles(app, paths);
        Usage.Action("hover.drop", ("files", paths.Count.ToString(CultureInfo.InvariantCulture)));
        this.Hide();
    }
}

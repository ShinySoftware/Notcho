using Notcho.Chips.Weather; // SPIKE: host reaching into a chip
using Notcho.Chips.Timer; // SPIKE: host reaching into a chip
using Microsoft.Maui.Controls.Shapes;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>A tile the plate can show, turned on and ordered in Settings ▸ Plate.</summary>
/// <remarks>The first ones share their names with <see cref="PeekItem"/>: the plate's list starts from the notch's.</remarks>
public enum PlateItem
{
    Music,
    Weather,
    Sports,
    Cpu,
    Gpu,
    Memory,
    NetworkIn,
    NetworkOut,
    DiskRead,
    DiskWrite,
    VoiceRecording,
    ScreenRecording,
    Teleprompter,
    Builds,
    Inbox,
    Tasks,
    Tray,
    Stock,
    Mute,
    Battery,
    Share,
    KeepAwake,
    Timer,
    Clock,
    Launchers
}

/// <summary>A plate tile as Settings and the plate show it.</summary>
/// <param name="Tab">The tab a click on the tile opens; null for a tile that acts instead (Mute, Keep Awake) or opens several (the shortcuts).</param>
public sealed record PlateItemInfo(PlateItem Item, string Name, string Symbol, Color Color, NotchTab? Tab)
{
    static readonly PlateViewLocalized L = new(Strings.For<PlateView>());

    /// <summary>The notch item of the same name, for the tiles the notch has too.</summary>
    public PeekItem? Peek => Enum.TryParse<PeekItem>(this.Item.ToString(), out var item) ? item : null;

    /// <summary>A system reading, sampled every second.</summary>
    public bool IsReading => this.Item is PlateItem.Cpu or PlateItem.Gpu or PlateItem.Memory or PlateItem.NetworkIn or PlateItem.NetworkOut or PlateItem.DiskRead or PlateItem.DiskWrite;

    /// <summary>Every tile, in Settings' order: the notch's items (named as the notch names them), then the plate's own.</summary>
    public static readonly IReadOnlyList<PlateItemInfo> All = PeekItemInfo.All
        .Select(p => new PlateItemInfo(Enum.Parse<PlateItem>(p.Item.ToString()), p.Name, p.Symbol, p.Color, TabFor(p.Item)))
        .Concat(
        [
            new(PlateItem.KeepAwake, L.ItemKeepAwake, "cup.and.saucer.fill", Ui.Yellow, null),
            new(PlateItem.Timer, L.ItemTimer, "timer", Ui.Orange, NotchTab.Timer),
            new(PlateItem.Clock, L.ItemClock, "clock.fill", Ui.Teal, NotchTab.Calendar),
            new(PlateItem.Launchers, L.ItemLaunchers, "square.grid.2x2.fill", Ui.Blue, null)
        ])
        .ToList();

    static NotchTab? TabFor(PeekItem item) => item switch
    {
        PeekItem.Music => NotchTab.Media,
        PeekItem.Weather => NotchTab.Weather,
        PeekItem.Sports => NotchTab.Sports,
        PeekItem.Cpu or PeekItem.Gpu or PeekItem.Memory or PeekItem.NetworkIn or PeekItem.NetworkOut or PeekItem.DiskRead or PeekItem.DiskWrite or PeekItem.Battery => NotchTab.Stats,
        PeekItem.VoiceRecording => NotchTab.Notes,
        PeekItem.ScreenRecording => NotchTab.Capture,
        PeekItem.Teleprompter => NotchTab.Prompter,
        PeekItem.Builds or PeekItem.Inbox => NotchTab.Code,
        PeekItem.Tasks => NotchTab.Tasks,
        PeekItem.Tray => NotchTab.Tray,
        PeekItem.Stock => NotchTab.Stocks,
        PeekItem.Share => NotchTab.Share,
        _ => null
    };

    public static PlateItemInfo For(PlateItem item) => All.First(i => i.Item == item);

    /// <summary>
    /// The plate's list before it's set: the notch's items in Settings' order, then Keep Awake, the timer or
    /// meeting, and the clock.
    /// </summary>
    public static IReadOnlyList<string> Defaults(IEnumerable<string> peekItems)
    {
        var peek = peekItems.ToHashSet();
        return PeekItemInfo.All.Select(p => p.Item.ToString()).Where(peek.Contains)
            .Concat([nameof(PlateItem.KeepAwake), nameof(PlateItem.Timer), nameof(PlateItem.Clock)])
            .ToList();
    }

    /// <summary>The tiles turned on, in their order, from the names Settings keeps. A name no longer known is skipped.</summary>
    public static IReadOnlyList<PlateItem> Shown(IEnumerable<string> names)
        => names.Select(n => Enum.TryParse<PlateItem>(n, out var item) ? item : (PlateItem?)null).OfType<PlateItem>().Distinct().ToList();
}

/// <summary>The sizes a plate's parts are drawn at, for each <see cref="PlateSize"/>.</summary>
sealed record PlateMetrics(double Height, double Tile, double Art, double Title, double Sub, double Symbol, double Spacing, double Radius, double Corner, double Spark)
{
    public static PlateMetrics For(PlateSize size) => size switch
    {
        PlateSize.Small => new(PlateLayout.Height(size), 36, 26, 12, 10, 14, 6, 9, 14, 34),
        PlateSize.Large => new(PlateLayout.Height(size), 62, 48, 15, 12, 22, 10, 14, 22, 64),
        _ => new(PlateLayout.Height(size), 48, 36, 13, 11, 18, 8, 12, 18, 48)
    };

    /// <summary>A second line under a tile's main text (an artist, a high and low): room for it from Medium up.</summary>
    public bool TwoLines => this.Tile >= 44;

    /// <summary>The padding round the tiles, inside the plate.</summary>
    public double Inset => (this.Height - this.Tile) / 2;
}

/// <summary>What the plate is built from: the services it reads, what it does when clicked, and how it looks.</summary>
public sealed record PlateContext(
    PlateSize Size,
    bool Floating,
    NotchFill Fill,
    bool TileBackgrounds,
    IReadOnlyList<PlateItem> Items,
    PeekStatus Status,
    IReadOnlyList<NotchTabInfo> Launchers,
    INowPlayingService Media,
    WeatherService Weather,
    SportsService Sports,
    CountdownService Countdown,
    CalendarService Calendar,
    KeepAwakeService Awake,
    SystemStatsService Stats,
    PlateHistory History,
    SystemControlsService Controls,
    VoiceNotesService Notes,
    CaptureService Capture,
    TeleprompterService Prompter,
    TasksService Tasks,
    TimeProvider Time,
    Action<NotchTab, View> OpenTab,
    Action OpenSettings);

/// <summary>
/// The readings' last minute, for the plate's sparklines: kept while the plate shows, a sample a second, apart
/// from the Stats tab's own CPU history.
/// </summary>
public sealed class PlateHistory
{
    const int Keep = 60;
    readonly Dictionary<PlateItem, Queue<double>> values = new();

    public IReadOnlyList<double> Of(PlateItem item) => this.values.TryGetValue(item, out var queue) ? queue.ToList() : [];

    public void Add(SystemStats stats)
    {
        var readings = PlateItemInfo.All
            .Where(i => i.IsReading)
            .Select(i => (i.Item, Value: Read(i.Item, stats)))
            .Where(r => r.Value != null)
            .Select(r => (r.Item, Value: r.Value!.Value));
        foreach (var (item, value) in readings)
        {
            if (!this.values.TryGetValue(item, out var queue))
                this.values[item] = queue = new Queue<double>();
            queue.Enqueue(value);
            while (queue.Count > Keep)
                queue.Dequeue();
        }
    }

    public void Clear() => this.values.Clear();

    public static double? Read(PlateItem item, SystemStats s) => item switch
    {
        PlateItem.Cpu => s.CpuPercent,
        PlateItem.Gpu => s.GpuPercent,
        PlateItem.Memory => s.MemoryPercent,
        PlateItem.NetworkIn => s.NetInPerSec,
        PlateItem.NetworkOut => s.NetOutPerSec,
        PlateItem.DiskRead => s.DiskReadPerSec,
        PlateItem.DiskWrite => s.DiskWritePerSec,
        _ => null
    };
}

/// <summary>
/// The Notcho Plate: a rounded bar of tiles, each a closed-notch item with room to say more, in the order set in
/// Settings ▸ Plate, then the badges the notch shows whatever's turned on, then a gear. Built whole when what it
/// shows changes shape (see <see cref="Key"/>), and ticked in place every second otherwise.
/// </summary>
sealed class PlateView : ContentView, ILiveView
{
    static readonly PlateViewLocalized L = new(Strings.For<PlateView>());

    readonly PlateContext c;
    readonly PlateMetrics m;
    readonly List<Action> ticks = [];
    readonly HorizontalStackLayout row;

    PlateView(PlateContext context)
    {
        this.c = context;
        this.m = PlateMetrics.For(context.Size);
        this.row = new HorizontalStackLayout
        {
            Spacing = this.m.Spacing,
            VerticalOptions = LayoutOptions.Center,
            HorizontalOptions = LayoutOptions.Center
        };

        this.Build();

        this.Plate = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = this.m.Corner },
            HeightRequest = this.m.Height,
            Padding = new Thickness(this.m.Inset, 0),
            Content = this.row
        };
        Ui.Paint(this.Plate, context.Fill);
        this.Content = this.Plate;
    }

    /// <summary>The plate's surface.</summary>
    public Border Plate { get; }

    /// <summary>What a floating plate is dragged by: a grip at its left end. Null when it isn't floating.</summary>
    public View? Grip { get; private set; }

    /// <summary>The row of tiles, measured for the plate's width.</summary>
    public View Tiles => this.row;

    /// <summary>The width the tiles want, padding included.</summary>
    /// <remarks>
    /// With room for the native labels' own padding, which the measure leaves out (AppKit's line fragment padding): a few
    /// points a tile, which over a row of them cut off the gear at the end.
    /// </remarks>
    public double WantedWidth => Math.Ceiling(this.row.Measure(double.PositiveInfinity, this.m.Height).Width + 2 * this.m.Inset + LabelSlack * this.row.Children.Count);

    /// <summary>Room a tile's labels need past their measure (see <see cref="WantedWidth"/>).</summary>
    const double LabelSlack = 6;

    public static PlateView Create(PlateContext context) => new(context);

    /// <summary>Everything a rebuild depends on. What ticks in place (a length, a reading, the clock) isn't in it.</summary>
    public static string Key(PlateContext c)
    {
        var media = c.Media.Current;
        var weather = c.Weather.Selected;
        var meeting = c.Calendar.StartingWithin(TimeSpan.FromMinutes(60));
        var next = c.Tasks.Tasks.FirstOrDefault(t => !t.IsDone);
        return String.Join('|',
            c.Size, c.Floating, c.Fill.Serialize(), c.TileBackgrounds, String.Join(',', c.Items), String.Join(',', c.Launchers.Select(l => l.Tab)),
            media?.TrackKey, media?.IsPlaying, c.Media.Artwork?.Length,
            weather?.Temperature.ToString("0"), weather?.Code, weather?.High.ToString("0"), weather?.Low.ToString("0"), weather?.Hours.FirstOrDefault()?.Time.Hour,
            c.Sports.PinnedGame?.Signature,
            c.Countdown.IsActive, c.Countdown.IsPaused, meeting?.Title, meeting?.Start,
            c.Awake.IsActive, c.Awake.IsIndefinite,
            c.Controls.IsMuted, next?.Text,
            c.Status.Key);
    }

    public void Tick()
    {
        foreach (var tick in this.ticks)
            tick();
    }

    void Build()
    {
        if (this.c.Floating)
        {
            var grip = Ui.Symbol("line.3.horizontal", this.m.Symbol * 0.7, Ui.Tertiary);
            this.Grip = new Grid { BackgroundColor = Colors.Transparent, WidthRequest = this.m.Symbol, HeightRequest = this.m.Tile, VerticalOptions = LayoutOptions.Center, Children = { grip } };
            ToolTipProperties.SetText(this.Grip, L.Drag);
            this.row.Children.Add(this.Grip);
        }

        var tiles = this.c.Items.Select(this.Tile).OfType<View>().ToList();
        foreach (var tile in tiles)
            this.row.Children.Add(tile);
        var shown = tiles.Count;

        foreach (var badge in this.Badges())
            this.row.Children.Add(badge);

        if (shown == 0)
        {
            var empty = Ui.Label(L.Empty, this.m.Sub + 1, color: Ui.Secondary);
            empty.VerticalOptions = LayoutOptions.Center;
            empty.Margin = new Thickness(8, 0);
            this.row.Children.Add(empty);
        }

        var gear = Ui.SymbolButton("gearshape.fill", this.c.OpenSettings, this.m.Symbol * 0.7, Ui.Tertiary, L.Settings, padding: new Thickness(6));
        ToolTipProperties.SetText(gear, L.Settings);
        this.row.Children.Add(gear);
    }

    // ---------------------------------------------------------------------------------------------
    // Tiles
    // ---------------------------------------------------------------------------------------------

    View? Tile(PlateItem item)
    {
        var info = PlateItemInfo.For(item);
        if (info.IsReading)
            return this.Reading(info);
        var s = this.c.Status;
        return item switch
        {
            PlateItem.Music => this.Music(info),
            PlateItem.Weather => this.Weather(info),
            PlateItem.Sports => this.Sports(info),
            PlateItem.VoiceRecording when s.Recording is { } elapsed => this.Recording(info, () => VoiceNotesService.Format(elapsed()), L.VoiceRecording, () => _ = this.c.Notes.ToggleRecordingAsync()),
            PlateItem.ScreenRecording when s.ScreenRecording is { } text => this.Recording(info, text, L.ScreenRecording, () => _ = this.c.Capture.StopAsync()),
            PlateItem.Teleprompter when s.Prompting => this.Teleprompter(info),
            PlateItem.Builds when s.Build is { } build => this.Builds(info, build, s.BuildsGoing),
            PlateItem.Inbox when s.Unread > 0 => this.Count(info, s.Unread, L.Unread, null),
            PlateItem.Tasks when s.Tasks > 0 => this.Count(info, s.Tasks, L.TasksLeft, this.c.Tasks.Tasks.FirstOrDefault(t => !t.IsDone)?.Text),
            PlateItem.Tray when s.TrayFiles > 0 => this.Count(info, s.TrayFiles, L.Files, null),
            PlateItem.Stock when s.Stock is { } quote => this.Stock(info, quote),
            PlateItem.Mute => this.Mute(info),
            PlateItem.Battery when s.Battery is { } battery => this.Battery(info, battery),
            PlateItem.Share when s.Share is { } share && share() is { } glance => this.Share(info, share, glance),
            PlateItem.KeepAwake => this.KeepAwake(info),
            PlateItem.Timer => this.Timer(info),
            PlateItem.Clock => this.Clock(info),
            PlateItem.Launchers when this.c.Launchers.Count > 0 => this.Launchers(),
            _ => null
        };
    }

    /// <summary>
    /// A tile: a rounded card (or bare, with tile backgrounds off) holding the part that's clicked and, after it,
    /// any buttons of its own, which are clicked apart from the tile.
    /// </summary>
    Border Tile(PlateItemInfo info, View body, Action? tap = null, params View[] buttons)
    {
        var face = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = this.m.Radius - 2 },
            BackgroundColor = Colors.Transparent,
            Padding = new Thickness(4, 0),
            VerticalOptions = LayoutOptions.Fill,
            Content = body
        };
        var opens = tap ?? (info.Tab is { } tab ? () => this.c.OpenTab(tab, face) : null);
        if (opens != null)
            face.Pressable(opens);

        View content = face;
        if (buttons.Length > 0)
        {
            var stack = new HorizontalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center, Children = { face } };
            foreach (var button in buttons)
                stack.Children.Add(button);
            content = stack;
        }

        var tile = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = this.m.Radius },
            BackgroundColor = this.c.TileBackgrounds ? Colors.White.WithAlpha(0.08f) : Colors.Transparent,
            HeightRequest = this.m.Tile,
            Padding = new Thickness(this.c.TileBackgrounds ? 6 : 2, 0),
            VerticalOptions = LayoutOptions.Center,
            Content = content
        };
        ToolTipProperties.SetText(tile, info.Name);
        SemanticProperties.SetDescription(tile, info.Name);
        tile.AutomationId = $"Plate-{info.Item}";
        return tile;
    }

    /// <summary>A main text with a smaller one under it (from Medium up), stacked and centred.</summary>
    View Lines(Label main, Label? sub)
    {
        var stack = new VerticalStackLayout { Spacing = 0, VerticalOptions = LayoutOptions.Center, Children = { main } };
        if (sub != null && this.m.TwoLines)
            stack.Children.Add(sub);
        return stack;
    }

    Label Main(string text, Color? color = null, double width = -1)
    {
        var label = Ui.Label(text, this.m.Title, bold: true, color: color ?? Ui.Text, width: width);
        label.LineBreakMode = LineBreakMode.TailTruncation;
        label.MaxLines = 1;
        return label;
    }

    Label Sub(string text, Color? color = null, double width = -1)
    {
        var label = Ui.Label(text, this.m.Sub, color: color ?? Ui.Secondary, width: width);
        label.LineBreakMode = LineBreakMode.TailTruncation;
        label.MaxLines = 1;
        return label;
    }

    /// <summary>A symbol, then text: the shape most tiles take.</summary>
    View Row(View lead, View text) => new HorizontalStackLayout { Spacing = this.m.Spacing, VerticalOptions = LayoutOptions.Center, Children = { lead, text } };

    Image Symbol(string symbol, Color color, bool multicolor = false) => Ui.Symbol(symbol, this.m.Symbol, color, multicolor);

    /// <summary>The widest a text that ticks in place can grow to, so the tile never outgrows the room it was given.</summary>
    double Widest(string sample, double size, bool bold = true)
    {
        var widest = new string(sample.Select(ch => char.IsAsciiDigit(ch) ? '8' : ch).ToArray());
        return Math.Ceiling(Ui.Platform.TextWidth(widest, size, bold)) + 4;
    }

    static View Centre(View view)
    {
        view.HorizontalOptions = LayoutOptions.Center;
        return view;
    }

    double TitleWidth => this.m.Tile >= 60 ? 200 : this.m.TwoLines ? 160 : 120;

    View? Music(PlateItemInfo info)
    {
        if (this.c.Media.Current is not { } now)
            return null;
        var art = Ui.Artwork(this.c.Media.Artwork, this.m.Art, 6);
        var title = this.Main(now.Title, width: -1);
        title.MaximumWidthRequest = this.TitleWidth;
        var artist = this.Sub(now.Artist);
        artist.MaximumWidthRequest = this.TitleWidth;
        var body = this.Row(art, this.Lines(title, artist));

        var size = this.m.Symbol * 0.7;
        var play = Ui.SymbolButton(now.IsPlaying ? "pause.fill" : "play.fill", this.c.Media.PlayPause, size, Ui.Text, L.PlayPause);
        var buttons = this.m.TwoLines
            ? new View[] { Ui.SymbolButton("backward.fill", this.c.Media.Previous, size, Ui.Text, L.Previous), play, Ui.SymbolButton("forward.fill", this.c.Media.Next, size, Ui.Text, L.Next) }
            : [play];
        return this.Tile(info, body, null, buttons);
    }

    View? Weather(PlateItemInfo info)
    {
        if (this.c.Weather.Selected is not { } report)
            return null;
        var now = this.Symbol(WeatherService.Symbol(report.Code, report.IsDay), Ui.Text, multicolor: true);
        var temperature = this.Main(WeatherService.Degrees(report.Temperature));
        var range = this.Sub(L.HighLowFormat(WeatherService.Degrees(report.High), WeatherService.Degrees(report.Low)));
        var body = new HorizontalStackLayout { Spacing = this.m.Spacing, VerticalOptions = LayoutOptions.Center, Children = { now, this.Lines(temperature, range) } };

        // The next few hours, from Medium up: the hour, its symbol and temperature, each a small column.
        if (this.m.TwoLines)
        {
            var hours = report.Hours.Where(h => h.Time > this.c.Time.GetLocalNow().DateTime).Take(this.m.Tile >= 60 ? 5 : 4);
            foreach (var hour in hours)
            {
                var column = new VerticalStackLayout
                {
                    Spacing = 0,
                    VerticalOptions = LayoutOptions.Center,
                    Children =
                    {
                        this.Sub(hour.Time.ToString("%H")).Centered(),
                        Centre(Ui.Symbol(WeatherService.Symbol(hour.Code, hour.IsDay), this.m.Sub + 1, multicolor: true)),
                        Ui.Label(WeatherService.Degrees(hour.Temperature), this.m.Sub, bold: true).Centered()
                    }
                };
                body.Children.Add(column);
            }
        }
        return this.Tile(info, body);
    }

    View? Sports(PlateItemInfo info)
    {
        if (this.c.Sports.PinnedGame is not { } game)
            return null;
        var logo = this.m.Art * 0.7;
        var score = this.Main($"{game.Away.Score ?? "0"} – {game.Home.Score ?? "0"}");
        var status = this.Sub(game.Status);
        var body = new HorizontalStackLayout
        {
            Spacing = this.m.Spacing,
            VerticalOptions = LayoutOptions.Center,
            Children = { SportsLogo.Create(this.c.Sports, game.Away.Team.Logo, logo), this.Lines(score.Centered(), status.Centered()), SportsLogo.Create(this.c.Sports, game.Home.Team.Logo, logo) }
        };
        return this.Tile(info, body);
    }

    View Reading(PlateItemInfo info)
    {
        var percent = info.Item is PlateItem.Cpu or PlateItem.Gpu or PlateItem.Memory;
        string Text() => this.c.Stats.Current is { } s && PlateHistory.Read(info.Item, s) is { } v
            ? percent ? $"{Math.Clamp(v, 0, 100):0}%" : SystemStatsService.Compact(v)
            : "—";

        var tag = info.Peek is { } peek ? PeekItemInfo.All.First(p => p.Item == peek).Tag : null;
        View lead = tag != null
            ? Ui.Label(tag, this.m.Sub, bold: true, color: info.Color)
            : Ui.Symbol(info.Symbol, this.m.Symbol * 0.75, info.Color);
        lead.VerticalOptions = LayoutOptions.Center;
        var value = this.Main(Text(), width: this.Widest(percent ? "888%" : SystemStatsService.CompactWidest, this.m.Title));

        var spark = new SparklineDrawable { Line = info.Color, Ceiling = percent ? 100 : null, Values = this.c.History.Of(info.Item) };
        var graph = Drawing.View(spark, this.m.Spark, this.m.Tile * 0.5);
        this.ticks.Add(() =>
        {
            value.Text = Text();
            spark.Values = this.c.History.Of(info.Item);
            graph.Invalidate();
        });
        var body = new HorizontalStackLayout { Spacing = this.m.Spacing * 0.75, VerticalOptions = LayoutOptions.Center, Children = { lead, value, graph } };
        return this.Tile(info, body);
    }

    View Recording(PlateItemInfo info, Func<string> text, string what, Action stop)
    {
        var length = this.Main(text(), Ui.Red, this.Widest("88:88", this.m.Title));
        this.ticks.Add(() => length.Text = text());
        var body = this.Row(this.Symbol(info.Symbol, Ui.Red), this.Lines(length, this.Sub(what)));
        var button = Ui.SymbolButton("stop.fill", stop, this.m.Symbol * 0.7, Ui.Red, L.Stop);
        return this.Tile(info, body, null, button);
    }

    View Teleprompter(PlateItemInfo info)
    {
        var running = this.c.Prompter.IsRunning;
        var body = this.Row(this.Symbol(info.Symbol, info.Color), this.Lines(this.Main(info.Name), this.Sub(running ? L.Rolling : L.Listening)));
        var button = Ui.SymbolButton(running ? "pause.fill" : "play.fill", this.c.Prompter.Toggle, this.m.Symbol * 0.7, Ui.Text, L.PlayPause);
        return this.Tile(info, body, null, button);
    }

    View Builds(PlateItemInfo info, BuildState build, int going)
    {
        var (symbol, color, text) = build switch
        {
            BuildState.Running or BuildState.Queued => ("arrow.triangle.2.circlepath", Ui.Yellow, going > 1 ? L.RunningFormat(going) : L.Running),
            BuildState.Failed => ("xmark.circle.fill", Ui.Red, L.Failed),
            BuildState.Succeeded => ("checkmark.circle.fill", Ui.Green, L.Passed),
            _ => ("minus.circle", Ui.Secondary, L.NoRuns)
        };
        return this.Tile(info, this.Row(this.Symbol(symbol, color), this.Lines(this.Main(text), this.Sub(info.Name))));
    }

    View Count(PlateItemInfo info, int count, string what, string? detail)
    {
        var main = this.Main(count > 99 ? "99+" : count.ToString());
        var sub = this.Sub(detail ?? what);
        sub.MaximumWidthRequest = this.TitleWidth;
        var text = this.m.TwoLines ? this.Lines(main, sub) : this.Row(main, this.Sub(what));
        return this.Tile(info, this.Row(this.Symbol(info.Symbol, info.Color), text));
    }

    View Stock(PlateItemInfo info, StockQuote quote)
    {
        var up = quote.Change >= 0;
        var ink = up ? Ui.Green : Ui.Red;
        var name = this.Main(quote.Symbol.TrimStart('^'));
        var change = this.Sub($"{quote.Price:#,0.##}  {(up ? "+" : "")}{quote.ChangePercent:0.0}%", ink);
        var spark = new SparklineDrawable { Line = ink, Values = quote.Points };
        var body = new HorizontalStackLayout { Spacing = this.m.Spacing, VerticalOptions = LayoutOptions.Center, Children = { this.Lines(name, change), Drawing.View(spark, this.m.Spark, this.m.Tile * 0.5) } };
        if (!this.m.TwoLines)
            body.Children.Insert(1, this.Sub($"{(up ? "+" : "")}{quote.ChangePercent:0.0}%", ink));
        return this.Tile(info, body);
    }

    View Mute(PlateItemInfo info)
    {
        var muted = this.c.Controls.IsMuted;
        var volume = this.c.Controls.Volume;
        string Level() => this.c.Controls.Volume is { } v ? $"{Math.Round(v * 100):0}%" : "—";
        var symbol = muted ? "speaker.slash.fill" : volume is < 0.34f ? "speaker.wave.1.fill" : volume is < 0.67f ? "speaker.wave.2.fill" : "speaker.wave.3.fill";
        var level = this.Main(muted ? L.Muted : Level(), muted ? Ui.Red : Ui.Text, this.Widest(L.Muted.Length > 4 ? L.Muted : "888%", this.m.Title));
        if (!muted)
            this.ticks.Add(() => level.Text = Level());
        var body = this.Row(this.Symbol(symbol, muted ? Ui.Red : Ui.Text), this.Lines(level, this.Sub(L.Volume)));
        return this.Tile(info, body, this.c.Controls.ToggleMute);
    }

    View Battery(PlateItemInfo info, BatteryReading battery)
    {
        var low = battery.Percent <= 20 && !battery.OnPower;
        var ink = battery.Charging ? Ui.Green : low ? Ui.Red : Ui.Text;
        var symbol = battery switch
        {
            { Charging: true } => "battery.100percent.bolt",
            { Percent: >= 88 } => "battery.100percent",
            { Percent: >= 63 } => "battery.75percent",
            { Percent: >= 38 } => "battery.50percent",
            { Percent: >= 13 } => "battery.25percent",
            _ => "battery.0percent"
        };
        var state = battery.Charging ? L.Charging : battery.OnPower ? L.OnPower : L.OnBattery;
        return this.Tile(info, this.Row(this.Symbol(symbol, ink), this.Lines(this.Main($"{Math.Clamp(battery.Percent, 0, 100):0}%", low ? Ui.Red : Ui.Text), this.Sub(state))));
    }

    View Share(PlateItemInfo info, Func<Share.Server.ShareGlance?> share, Share.Server.ShareGlance glance)
    {
        var (symbol, tint) = PeekView.ShareLook(glance);
        string People(Share.Server.ShareGlance g) => L.PeopleFormat(g.People);
        string Speed(Share.Server.ShareGlance g) => g.IsMoving ? $"{SystemStatsService.Compact(g.BytesPerSecond)}/s" : info.Name;
        var main = this.Main(People(glance), width: this.Widest(L.PeopleFormat(88), this.m.Title));
        var sub = this.Sub(Speed(glance), width: this.Widest("888.8M/s", this.m.Sub, bold: false));
        this.ticks.Add(() =>
        {
            if (share() is not { } now)
                return;
            main.Text = People(now);
            sub.Text = Speed(now);
        });
        return this.Tile(info, this.Row(this.Symbol(symbol, tint), this.Lines(main, sub)));
    }

    View KeepAwake(PlateItemInfo info)
    {
        var awake = this.c.Awake;
        string State() => !awake.IsActive ? L.Off : awake.IsIndefinite ? L.On : CountdownService.Format(awake.Remaining);
        var state = this.Main(State(), awake.IsActive ? Ui.Text : Ui.Secondary, this.Widest("8:88:88", this.m.Title));
        if (awake.IsActive && !awake.IsIndefinite)
            this.ticks.Add(() => state.Text = State());
        var body = this.Row(this.Symbol(info.Symbol, awake.IsActive ? Ui.Yellow : Ui.Tertiary), this.Lines(state, this.Sub(info.Name)));
        return this.Tile(info, body, awake.Toggle);
    }

    View? Timer(PlateItemInfo info)
    {
        var countdown = this.c.Countdown;
        if (countdown.IsActive)
        {
            var remaining = this.Main(CountdownService.Format(countdown.Remaining), countdown.IsPaused ? Ui.Secondary : Ui.Orange, this.Widest("8:88:88", this.m.Title));
            this.ticks.Add(() => remaining.Text = CountdownService.Format(countdown.Remaining));
            var body = this.Row(this.Symbol(countdown.IsPaused ? "pause.fill" : "timer", countdown.IsPaused ? Ui.Secondary : Ui.Orange), this.Lines(remaining, this.Sub(L.Timer)));
            var button = Ui.SymbolButton(countdown.IsPaused ? "play.fill" : "pause.fill", countdown.TogglePause, this.m.Symbol * 0.7, Ui.Text, L.PlayPause);
            return this.Tile(info, body, null, button);
        }

        // A meeting in the next hour: its title, and when.
        if (this.c.Calendar.StartingWithin(TimeSpan.FromMinutes(60)) is { } meeting)
        {
            string When() => Math.Ceiling((meeting.Start - this.c.Time.GetLocalNow().DateTime).TotalMinutes) is var minutes && minutes > 0 ? L.InMinutesFormat((int)minutes) : L.Now;
            var title = this.Main(meeting.Title);
            title.MaximumWidthRequest = this.TitleWidth;
            var when = this.Sub(When(), meeting.Color);
            this.ticks.Add(() => when.Text = When());
            return this.Tile(info with { Tab = NotchTab.Calendar }, this.Row(this.Symbol("calendar", meeting.Color), this.Lines(title, when)));
        }
        return null;
    }

    View Clock(PlateItemInfo info)
    {
        var now = this.c.Time.GetLocalNow();
        var time = this.Main(now.ToString("t"), width: this.Widest(now.ToString("t"), this.m.Title) + 8);
        var date = this.Sub(now.ToString("ddd d MMM"));
        this.ticks.Add(() =>
        {
            var at = this.c.Time.GetLocalNow();
            time.Text = at.ToString("t");
            date.Text = at.ToString("ddd d MMM");
        });
        return this.Tile(info, this.Lines(time.Centered(), date.Centered()));
    }

    View Launchers()
    {
        var info = PlateItemInfo.For(PlateItem.Launchers);
        var icons = new HorizontalStackLayout { Spacing = 0, VerticalOptions = LayoutOptions.Center };
        foreach (var tab in this.c.Launchers)
        {
            Border? button = null;
            button = Ui.SymbolButton(tab.Symbol, () => this.c.OpenTab(tab.Tab, button!), this.m.Symbol * 0.85, Ui.Text, tab.Name, padding: new Thickness(this.m.Spacing * 0.6));
            ToolTipProperties.SetText(button, tab.Name);
            icons.Children.Add(button);
        }
        return this.Tile(info, icons, () => { });
    }

    /// <summary>Dictation listening (its length and a level meter), working, done, or what went wrong.</summary>
    View Dictation(VoiceTypingService dictation)
    {
        var info = new PlateItemInfo(PlateItem.Launchers, L.Dictation, "mic.fill", Ui.Red, null);
        switch (dictation.State)
        {
            case VoiceTypingState.Listening:
            {
                string Length() => VoiceNotesService.Format(dictation.Elapsed);
                var length = this.Main(Length(), Ui.Red, this.Widest("88:88", this.m.Title));
                this.ticks.Add(() => length.Text = Length());
                var meter = new CapsuleDrawable { Fill = Ui.Red, Track = Ui.Raised };
                var graph = Drawing.View(meter, this.m.Spark * 0.6, 6);
                EventHandler moved = (_, _) =>
                {
                    meter.Value = dictation.Level;
                    graph.Invalidate();
                };
                graph.Loaded += (_, _) => dictation.LevelChanged += moved;
                graph.Unloaded += (_, _) => dictation.LevelChanged -= moved;
                var lines = new VerticalStackLayout { Spacing = 3, VerticalOptions = LayoutOptions.Center, Children = { length, graph } };
                return this.Tile(info, this.Row(this.Symbol(dictation.IsHandsFree ? "mic.circle.fill" : "mic.fill", Ui.Red), lines), dictation.Cancel);
            }
            case VoiceTypingState.Working:
                return this.Tile(info, this.Row(this.Symbol("waveform", Ui.Teal), this.Lines(this.Main(L.Working), this.Sub(L.Dictation))), () => { });
            case VoiceTypingState.Done:
                return this.Tile(info, this.Row(this.Symbol("checkmark.circle.fill", Ui.Green), this.Lines(this.Main(L.Typed), this.Sub(L.Dictation))), () => { });
            default:
            {
                var message = this.Sub(dictation.Message ?? "", Ui.Orange);
                message.MaximumWidthRequest = this.TitleWidth;
                return this.Tile(info, this.Row(this.Symbol("exclamationmark.triangle.fill", Ui.Orange), this.Lines(this.Main(L.Dictation), message)), () => { });
            }
        }
    }

    /// <summary>What the notch shows whatever's turned on, as the notch does: the Deck's Remote, a model downloading, AirPlay.</summary>
    IEnumerable<View> Badges()
    {
        var s = this.c.Status;
        if (s.Dictation is { } dictation)
            yield return this.Dictation(dictation);
        if (s.DeckRemote is { } phones)
        {
            var info = new PlateItemInfo(PlateItem.Launchers, L.Remote, "dot.radiowaves.up.forward", Ui.Green, NotchTab.Deck);
            yield return this.Tile(info, this.Row(this.Symbol(info.Symbol, phones > 0 ? Ui.Green : Ui.Secondary), this.Lines(this.Main(phones.ToString()), this.Sub(L.Remote))));
        }
        if (s.ModelDownload is { } download && download() is { } coming)
        {
            var (symbol, tint) = PeekView.DownloadLook(coming.State);
            string Text() => download() is { } d ? $"{d.Fraction * 100:0}%" : "";
            var percent = this.Main(Text(), width: this.Widest("888%", this.m.Title));
            this.ticks.Add(() => percent.Text = Text());
            var info = new PlateItemInfo(PlateItem.Launchers, L.Whisper, symbol, tint, null);
            yield return this.Tile(info, this.Row(this.Symbol(symbol, tint), this.Lines(percent, this.Sub(L.Whisper))), () => s.OpenModelDownload?.Invoke());
        }
        if (s.AirPlay is { } receiver)
        {
            var asking = s.AirPlayShape == "code";
            var text = this.Main(receiver(), asking ? Ui.Text : Ui.Red);
            text.MaximumWidthRequest = this.TitleWidth;
            this.ticks.Add(() => text.Text = receiver());
            var info = new PlateItemInfo(PlateItem.Launchers, "AirPlay", asking ? "lock.fill" : "record.circle.fill", asking ? Ui.Blue : Ui.Red, NotchTab.AirPlay);
            yield return this.Tile(info, this.Row(this.Symbol(info.Symbol, info.Color), this.Lines(text, this.Sub("AirPlay"))));
        }
    }
}

using Microsoft.Maui.Controls.Shapes;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>Something the closed notch can show, turned on or off in Settings.</summary>
public enum PeekItem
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
    Share
}

/// <summary>A music control on the closed notch, turned on or off in Settings (click to open only).</summary>
public enum PeekMusicButton
{
    Previous,
    PlayPause,
    Next
}

/// <summary>A closed-notch music button as Settings and the notch show it.</summary>
public sealed record PeekMusicButtonInfo(PeekMusicButton Button, string Name, string Symbol)
{
    /// <summary>The names, in the language Notcho shows: a static list (see <see cref="Strings"/>). Kept with the peek's strings.</summary>
    static readonly PeekViewLocalized L = new(Strings.For<PeekView>());

    /// <summary>Every button, in Settings' order and the notch's.</summary>
    public static readonly IReadOnlyList<PeekMusicButtonInfo> All =
    [
        new(PeekMusicButton.Previous, L.Previous, "backward.fill"),
        new(PeekMusicButton.PlayPause, L.PlayPause, "playpause.fill"),
        new(PeekMusicButton.Next, L.Next, "forward.fill")
    ];

    /// <summary>The buttons turned on, from the names Settings keeps. A name no longer known is skipped.</summary>
    public static IReadOnlySet<PeekMusicButton> Shown(IEnumerable<string> names)
        => names.Select(n => Enum.TryParse<PeekMusicButton>(n, out var button) ? button : (PeekMusicButton?)null).OfType<PeekMusicButton>().ToHashSet();
}

/// <summary>A closed-notch item as Settings and the notch show it.</summary>
/// <param name="Tag">
/// The short name a percentage goes by in the notch ("CPU 23%"). Null for a rate, which goes by its symbol.
/// </param>
public sealed record PeekItemInfo(PeekItem Item, string Name, string Symbol, Color Color, string? Tag = null)
{
    /// <summary>The names, in the language Notcho shows: a static list (see <see cref="Strings"/>). Kept with the peek's strings.</summary>
    static readonly PeekViewLocalized L = new(Strings.For<PeekView>());

    /// <summary>A system reading, sampled every second while it shows.</summary>
    public bool IsReading => this.Item is PeekItem.Cpu or PeekItem.Gpu or PeekItem.Memory or PeekItem.NetworkIn or PeekItem.NetworkOut or PeekItem.DiskRead or PeekItem.DiskWrite;

    /// <summary>Every item, in Settings' order - and, for the readings, the notch's.</summary>
    public static readonly IReadOnlyList<PeekItemInfo> All =
    [
        new(PeekItem.Music, L.ItemMusic, "music.note", Ui.Red),
        new(PeekItem.Weather, L.ItemWeather, "cloud.sun.fill", Ui.Blue),
        new(PeekItem.Sports, L.ItemSports, "sportscourt.fill", Ui.Green),
        new(PeekItem.Cpu, L.ItemCpu, "cpu", Ui.Teal, "CPU"),
        new(PeekItem.Gpu, L.ItemGpu, "cpu", Ui.Purple, "GPU"),
        new(PeekItem.Memory, L.ItemMemory, "memorychip", Ui.Green, "MEM"),
        new(PeekItem.NetworkIn, L.ItemNetworkIn, "arrow.down.circle.fill", Ui.Blue),
        new(PeekItem.NetworkOut, L.ItemNetworkOut, "arrow.up.circle.fill", Ui.Pink),
        new(PeekItem.DiskRead, L.ItemDiskRead, "arrow.down.doc.fill", Ui.Orange),
        new(PeekItem.DiskWrite, L.ItemDiskWrite, "arrow.up.doc.fill", Ui.Yellow),
        new(PeekItem.VoiceRecording, L.ItemVoiceRecording, "mic.fill", Ui.Red),
        new(PeekItem.ScreenRecording, L.ItemScreenRecording, "record.circle.fill", Ui.Red),
        new(PeekItem.Teleprompter, L.ItemTeleprompter, "text.alignleft", Ui.Orange),
        new(PeekItem.Builds, L.ItemBuilds, "checkmark.circle.fill", Ui.Green),
        new(PeekItem.Inbox, L.ItemInbox, "bell.fill", Ui.Blue),
        new(PeekItem.Tasks, L.ItemTasks, "checklist", Ui.Orange),
        new(PeekItem.Tray, L.ItemTray, "tray.and.arrow.down.fill", Ui.Teal),
        new(PeekItem.Stock, L.ItemStock, "chart.line.uptrend.xyaxis", Ui.Green),
        new(PeekItem.Mute, L.ItemMute, "speaker.slash.fill", Ui.Red),
        new(PeekItem.Battery, L.ItemBattery, "battery.75percent", Ui.Green),
        new(PeekItem.Share, L.ItemShare, "folder.badge.person.crop", Ui.Blue)
    ];

    /// <summary>The items turned on, from the names Settings keeps. A name no longer known is skipped.</summary>
    public static IReadOnlySet<PeekItem> Shown(IEnumerable<string> names)
        => names.Select(n => Enum.TryParse<PeekItem>(n, out var item) ? item : (PeekItem?)null).OfType<PeekItem>().ToHashSet();
}

/// <summary>
/// The rest of what the closed notch can show, as the notch's controller reads it from the services: each
/// only where its item is turned on in Settings, and otherwise empty (null, false or 0).
/// </summary>
/// <param name="Recording">A voice note is being recorded: its length so far, read again every second.</param>
/// <param name="ScreenRecording">A screen capture is counting down, recording or finishing: what to say (the seconds left, the length so far), read again every second.</param>
/// <param name="Build">The latest CI runs across the Code tab's accounts: running, else how the newest finished.</param>
/// <param name="BuildsGoing">How many runs are queued or running.</param>
/// <param name="Stock">The Stocks tab's first symbol.</param>
/// <param name="Share">Someone's on the shared folder: read again every second for the speed.</param>
/// <param name="ShareShape">What the share's badge looks like (people, and which way files are moving), which rebuilds it when it changes.</param>
/// <param name="ModelDownload">A Whisper model is downloading (shown whatever's turned on, like a Live Activity): read again every second for its progress.</param>
/// <param name="ModelDownloadState">Where that download is, which picks the badge's symbol and so rebuilds it when it changes.</param>
/// <param name="OpenModelDownload">Clicking the download's badge: Settings, at Speech to Text.</param>
public sealed record PeekStatus(
    Func<TimeSpan>? Recording = null,
    Func<string>? ScreenRecording = null,
    bool Prompting = false,
    BuildState? Build = null,
    int BuildsGoing = 0,
    int Unread = 0,
    int Tasks = 0,
    int TrayFiles = 0,
    StockQuote? Stock = null,
    bool Muted = false,
    BatteryReading? Battery = null,
    int? DeckRemote = null,
    Func<Share.Server.ShareGlance?>? Share = null,
    string? ShareShape = null,
    Func<ModelDownload?>? ModelDownload = null,
    ModelDownloadState? ModelDownloadState = null,
    Action? OpenModelDownload = null,
    Func<string>? AirPlay = null,
    string? AirPlayShape = null,
    VoiceTypingService? Dictation = null,
    string? DictationShape = null
)
{
    public static readonly PeekStatus None = new();

    /// <summary>What a rebuild of the closed notch depends on: not the recording's length, which ticks in place.</summary>
    public string Key => String.Join('|',
        this.Recording != null, this.ScreenRecording != null, this.Prompting, this.Build, this.BuildsGoing, this.Unread, this.Tasks, this.TrayFiles,
        this.Stock?.Symbol, this.Stock?.Price.ToString("0.00"), this.Stock?.ChangePercent.ToString("0.0"),
        this.Muted, this.Battery?.Percent.ToString("0"), this.Battery?.Charging, this.Battery?.OnPower, this.DeckRemote, this.ShareShape, this.ModelDownloadState, this.AirPlayShape, this.DictationShape);
}

/// <summary>
/// Where a winged view (<see cref="PeekView.Lay"/>) draws its black: how far in from each side of the window
/// it starts, and the window's whole width.
/// </summary>
public readonly record struct Wings(double LeftInset, double RightInset, double Width);

/// <summary>Content laid out as wings either side of the camera, black over only the width each wants.</summary>
interface IWinged
{
    Wings Wings { get; }
}

/// <summary>
/// The collapsed notch: a "wing" either side of the camera, at the camera's height. In order from the left
/// edge round to the right: what's playing (the artwork and its bars, in the artwork's colour), any music
/// buttons asked for, any system readings turned on in Settings, a cup while keeping awake, and last the
/// countdown, a meeting that's about to start, or the weather. They're split across the camera so the two wings come out as even as
/// they can (see <see cref="Balance"/>).
/// </summary>
/// <remarks>
/// Each wing is the width asked for in Settings or what its content needs, whichever is more - so a wing
/// asked for at 0 with nothing in it is just the camera. With the widths locked, both wings take the
/// wider of the two, keeping the camera centred.
/// <para>
/// The notch window is always centred on the camera, so uneven wings can't come from the window's width.
/// Instead the window is as wide as the wider wing on both sides, the notch's own surface is clear (see
/// <c>ConfigurePeek</c>), and the black is drawn here, over just the wings asked for.
/// </para>
/// </remarks>
sealed class PeekView : Grid, ILiveView, IWinged
{
    /// <summary>Its strings: made by its own static Create, so looked up here (see <see cref="Strings"/>).</summary>
    static readonly PeekViewLocalized L = new(Strings.For<PeekView>());

    readonly CountdownService countdown;
    readonly Border black;
    readonly CalendarService calendar;
    readonly WeatherService weather;
    readonly TimeProvider time;
    readonly SystemStatsService stats;
    readonly bool showWeather;
    readonly Label? right;
    readonly IReadOnlyList<(PeekItem Item, Label Value)> readings;
    /// <summary>Texts read again every second: a recording's length, the share's speed.</summary>
    readonly IReadOnlyList<(Label Label, Func<string> Text)> live;

    const double ArtworkSize = 22;
    const double BarsWidth = 16;
    const double WingSpacing = 8;
    const double RightSpacing = 4;
    const double RightTextSize = 12;
    const double ReadingTagSize = 9;
    const double ReadingSymbolSize = 10;
    const double ReadingSpacing = 3;
    const double MusicButtonSize = 11;
    const double AwakeSymbolSize = 12;
    const double ScoreLogoSize = 16;
    const double BadgeSymbolSize = 11;
    /// <summary>
    /// Room past a text's measured width: a native label pads its text a little (AppKit's line fragment
    /// padding), so one sized to the bare measure cuts off its last letter.
    /// </summary>
    const double TextSlack = 4;
    static readonly Thickness MusicButtonPadding = new(5, 4);
    /// <summary>Kept clear between a wing's content and the camera.</summary>
    const double CameraGap = 6;
    /// <summary>
    /// Kept clear between a wing's content and the middle with no camera there, so the two wings read as one
    /// row, spaced like the parts within a wing.
    /// </summary>
    const double MiddleGap = WingSpacing / 2;
    /// <summary>Between a wing's content and the notch's outer edge (the notch itself has no padding).</summary>
    public const double EdgeGap = 12;
    /// <summary>The black's bottom corners.</summary>
    public const double CornerRadius = 12;

    PeekView(double cutoutWidth, double leftWidth, double rightWidth, double minWidth, double height, View? left, View? right, Label? rightText, IReadOnlyList<(PeekItem, Label)> readings, IReadOnlyList<(Label, Func<string>)> live, bool showWeather, CountdownService countdown, CalendarService calendar, WeatherService weather, SystemStatsService stats, TimeProvider time)
    {
        this.live = live;
        this.countdown = countdown;
        this.calendar = calendar;
        this.weather = weather;
        this.stats = stats;
        this.time = time;
        this.showWeather = showWeather;
        this.right = rightText;
        this.readings = readings;

        this.HeightRequest = height;
        this.Wings = Lay(this, cutoutWidth, leftWidth, rightWidth, minWidth, out this.black);
        var (leftInset, rightInset, _) = this.Wings;

        if (left != null)
        {
            left.Margin = new Thickness(leftInset + EdgeGap, 0, 0, 0);
            this.Children.Add(left.At(column: 0));
        }
        if (right != null)
        {
            right.Margin = new Thickness(0, 0, rightInset + EdgeGap, 0);
            this.Children.Add(right.At(column: 2));
        }
    }

    public Wings Wings { get; }

    /// <summary>Hung above the open panel (see <see cref="PanelView"/>): the black runs on into it, so it has no bottom corners.</summary>
    public void JoinPanel()
    {
        this.black.StrokeShape = new RoundRectangle { CornerRadius = 0 };
        Ui.Paint(this.black, Ui.OpenFill.TopOnly());
    }

    /// <summary>
    /// Lays out a grid of wings either side of the camera: both columns as wide as the wider wing, so the
    /// window stays centred on the camera, and the notch's black drawn over only the width each wing wants.
    /// Returns where the black is: how far in from each column's outer edge its wing's black starts (where
    /// content should begin), and the whole width.
    /// </summary>
    /// <param name="cutoutWidth">The camera's width; 0 on a display without one, where the wings meet.</param>
    /// <param name="minWidth">
    /// The narrowest the black may be. Any shortfall widens the middle, where the camera is (or would be),
    /// so the wings' content stays at the outer edges.
    /// </param>
    /// <param name="black">The black, for a caller that reshapes it later.</param>
    public static Wings Lay(Grid grid, double cutoutWidth, double leftWidth, double rightWidth, double minWidth, out Border black)
    {
        var wing = Math.Max(leftWidth, rightWidth);
        var middle = Math.Max(Math.Max(cutoutWidth, 0), minWidth - leftWidth - rightWidth);
        grid.ColumnDefinitions =
        [
            new ColumnDefinition(wing),
            new ColumnDefinition(middle),
            new ColumnDefinition(wing)
        ];

        var leftInset = wing - leftWidth;
        var rightInset = wing - rightWidth;
        black = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(0, 0, CornerRadius, CornerRadius) },
            Margin = new Thickness(leftInset, 0, rightInset, 0),
            InputTransparent = true
        };
        Ui.Paint(black, Ui.ClosedFill);
        grid.Children.Add(black.At(columnSpan: 3));
        return new Wings(leftInset, rightInset, wing + middle + wing);
    }

    /// <summary>Shows system readings or a recording's length, so it wants ticking every second.</summary>
    public bool TicksEverySecond => this.readings.Count > 0 || this.live.Count > 0;

    /// <summary>
    /// Null when there is nothing worth peeking at, so the notch can disappear into the camera - unless
    /// <paramref name="preview"/>, when an empty one is shown: so a size being changed in Settings can be seen,
    /// or on a display without a camera notch, where the black stand-in is all there is to hover.
    /// </summary>
    /// <param name="minWidth">The narrowest the notch may be (see <see cref="Lay"/>); 0 around a real camera.</param>
    /// <param name="buttons">The music buttons to show while there's a track; empty unless the notch opens on a click.</param>
    /// <param name="pressed">A music button was clicked, before it acts - so the notch can tell it from a click on itself.</param>
    /// <param name="partPressed">A part with a tab of its own was clicked (the share's badge opens Share).</param>
    /// <param name="awake">Keeping awake, and Settings wants the cup that says so.</param>
    /// <param name="status">The rest of what's turned on in Settings, as it is now.</param>
    public static PeekView? Create(double cutoutWidth, double leftWish, double rightWish, bool locked, double minWidth, double height, bool preview, IReadOnlySet<PeekItem> items, IReadOnlySet<PeekMusicButton> buttons, Action pressed, Action<NotchTab> partPressed, bool awake, PeekStatus status, INowPlayingService media, CountdownService countdown, CalendarService calendar, WeatherService weather, SportsService sports, SystemStatsService stats, TimeProvider time)
    {
        // Every part with its width, in order from the left wing's outer edge round to the right wing's.
        var parts = new List<(View View, double Width)>();
        void Add(View part, double width, NotchTab? tab = null) => parts.Add((tab is { } t ? Opens(part, t, partPressed) : part, width));

        if (items.Contains(PeekItem.Music) && media.Current is { } now)
        {
            // The artwork and its bars are one part: they shouldn't be split across the camera.
            var music = new HorizontalStackLayout
            {
                Spacing = WingSpacing,
                VerticalOptions = LayoutOptions.Center,
                Children =
                {
                    Ui.Artwork(media.Artwork, ArtworkSize, 6),
                    MusicBars.Create(now.TrackKey, now.IsPlaying, media.ArtworkColor ?? Ui.Text, BarsWidth, 14)
                }
            };
            Add(music, ArtworkSize + WingSpacing + BarsWidth, NotchTab.Media);
        }

        if (buttons.Count > 0 && media.Current is { } track)
        {
            var row = new HorizontalStackLayout { VerticalOptions = LayoutOptions.Center };
            foreach (var info in PeekMusicButtonInfo.All.Where(b => buttons.Contains(b.Button)))
                row.Add(MusicButton(info.Button, track.IsPlaying, media, pressed));
            Add(row, row.Count * (Ui.SymbolBox(MusicButtonSize) + MusicButtonPadding.HorizontalThickness));
        }

        // Something under way, like a Live Activity: recording a voice note or the screen, the teleprompter.
        var ticking = new List<(Label, Func<string>)>();
        if (status.Recording is { } elapsed)
        {
            var part = Badge("mic.fill", Ui.Red, VoiceNotesService.Format(elapsed()), Ui.Red, out var width, out var label, widest: "88:88");
            Add(part, width, NotchTab.Notes);
            ticking.Add((label, () => VoiceNotesService.Format(elapsed())));
        }
        if (status.ScreenRecording is { } screen)
        {
            // Clicking it stops the recording (see NotchController.OnPartPressed).
            var part = Badge("record.circle.fill", Ui.Red, screen(), Ui.Red, out var width, out var label, widest: "88:88");
            Add(part, width, NotchTab.Capture);
            ticking.Add((label, screen));
        }
        // The receiver: the code a device is asking for, or a mirrored device recording.
        if (status.AirPlay is { } receiver)
        {
            var asking = status.AirPlayShape == "code";
            var part = Badge(asking ? "lock.fill" : "record.circle.fill", asking ? Ui.Blue : Ui.Red, receiver(), asking ? Ui.Text : Ui.Red, out var width, out var label, widest: asking ? "8888" : null);
            Add(part, width, NotchTab.AirPlay);
            ticking.Add((label, receiver));
        }
        // Dictation, whatever's turned on: listening (the length, and a meter that moves with your voice), working
        // the words out, then a tick or what went wrong.
        if (status.Dictation is { } dictation)
        {
            var part = DictationBadge(dictation, out var width, ticking);
            Add(part, width);
        }
        if (status.Prompting)
            Add(Glyph("text.alignleft", Ui.Orange), Ui.SymbolBox(BadgeSymbolSize), NotchTab.Prompter);
        // A Whisper model coming down: how far, ticking each second; clicking it goes to its row in Settings.
        if (status.ModelDownload is { } download && download() is { } coming)
        {
            var (symbol, tint) = DownloadLook(coming.State);
            var part = Badge(symbol, tint, DownloadText(coming), Ui.Text, out var width, out var label, widest: L.Verifying);
            ToolTipProperties.SetText(part, SpeechModelText.Glance(coming));
            var badge = new Border { StrokeThickness = 0, BackgroundColor = Colors.Transparent, Padding = 0, VerticalOptions = LayoutOptions.Center, Content = part };
            badge.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(() => status.OpenModelDownload?.Invoke()) });
            Add(badge, width);
            ticking.Add((label, () => download() is { } d ? DownloadText(d) : ""));
        }

        var readings = new List<(PeekItem, Label)>();
        var shownReadings = PeekItemInfo.All.Where(i => i.IsReading && items.Contains(i.Item)).ToList();
        if (shownReadings.Count > 0)
        {
            // Carries on from the Stats tab or the last peek when that was a moment ago; else "—" for a second.
            stats.Begin();
            foreach (var info in shownReadings)
            {
                Add(Reading(info, stats.Current, out var value, out var width), width, NotchTab.Stats);
                readings.Add((info.Item, value));
            }
        }

        if (status.Battery is { } battery)
        {
            var low = battery.Percent <= 20 && !battery.OnPower;
            var ink = battery.Charging ? Ui.Green : low ? Ui.Red : Ui.Text;
            Add(Badge(BatterySymbol(battery), ink, $"{Math.Clamp(battery.Percent, 0, 100):0}%", low ? Ui.Red : Ui.Text, out var width, widest: "888%"), width);
        }
        if (status.Muted)
            Add(Glyph("speaker.slash.fill", Ui.Secondary), Ui.SymbolBox(BadgeSymbolSize));
        // Someone's on the shared folder: how many, and while files move, how fast and which way.
        if (status.Share is { } share && share() is { } glance)
        {
            var (symbol, tint) = ShareLook(glance);
            Add(Badge(symbol, tint, ShareText(glance), Ui.Text, out var width, out var label, widest: "888.8 MB/s · 88"), width, NotchTab.Share);
            ticking.Add((label, () => share() is { } now ? ShareText(now) : ""));
        }
        // The deck is listening for phones: always shown while it is, green once one is connected.
        if (status.DeckRemote is { } phones)
            Add(Glyph("dot.radiowaves.up.forward", phones > 0 ? Ui.Green : Ui.Secondary), Ui.SymbolBox(BadgeSymbolSize), NotchTab.Deck);
        if (status.Stock is { } quote)
        {
            var up = quote.Change >= 0;
            var text = $"{quote.Symbol.TrimStart('^')} {(up ? "+" : "")}{quote.ChangePercent:0.0}%";
            Add(Badge(up ? "arrowtriangle.up.fill" : "arrowtriangle.down.fill", up ? Ui.Green : Ui.Red, text, up ? Ui.Green : Ui.Red, out var width), width, NotchTab.Stocks);
        }

        // The game picked on the Sports tab, while it's on: the logos either side of the score, like a Live Activity.
        if (items.Contains(PeekItem.Sports) && sports.PinnedGame is { } game)
        {
            var text = $"{game.Away.Score ?? "0"}-{game.Home.Score ?? "0"}";
            var score = Text(text, RightTextSize, Ui.Text, TextWidth(text));
            score.VerticalOptions = LayoutOptions.Center;
            var live = new HorizontalStackLayout
            {
                Spacing = RightSpacing,
                VerticalOptions = LayoutOptions.Center,
                Children = { SportsLogo.Create(sports, game.Away.Team.Logo, ScoreLogoSize), score, SportsLogo.Create(sports, game.Home.Team.Logo, ScoreLogoSize) }
            };
            Add(live, 2 * ScoreLogoSize + 2 * RightSpacing + score.WidthRequest, NotchTab.Sports);
        }

        if (status.Build is { } build)
        {
            var (symbol, color) = build switch
            {
                BuildState.Running or BuildState.Queued => ("arrow.triangle.2.circlepath", Ui.Yellow),
                BuildState.Failed => ("xmark.circle.fill", Ui.Red),
                BuildState.Succeeded => ("checkmark.circle.fill", Ui.Green),
                _ => ("minus.circle", Ui.Secondary)
            };
            if (status.BuildsGoing > 1)
                Add(Badge(symbol, color, status.BuildsGoing.ToString(), Ui.Text, out var width), width, NotchTab.Code);
            else
                Add(Glyph(symbol, color), Ui.SymbolBox(BadgeSymbolSize), NotchTab.Code);
        }
        if (status.Unread > 0)
            Add(Badge("bell.fill", Ui.Blue, Badged(status.Unread), Ui.Text, out var width), width, NotchTab.Code);
        if (status.Tasks > 0)
            Add(Badge("checklist", Ui.Orange, Badged(status.Tasks), Ui.Text, out var width), width, NotchTab.Tasks);
        if (status.TrayFiles > 0)
            Add(Badge("tray.and.arrow.down.fill", Ui.Teal, Badged(status.TrayFiles), Ui.Text, out var width), width, NotchTab.Tray);

        if (awake)
        {
            var cup = Ui.Symbol("cup.and.saucer.fill", AwakeSymbolSize, Ui.Yellow);
            cup.VerticalOptions = LayoutOptions.Center;
            Add(cup, Ui.SymbolBox(AwakeSymbolSize), NotchTab.Awake);
        }

        // The countdown, a meeting or the weather always ends the right wing, at its outer edge.
        var showWeather = items.Contains(PeekItem.Weather);
        Label? rightText = null;
        if (Right(countdown, calendar, weather, showWeather, time) is { } r)
        {
            var rightTab = countdown.IsActive ? NotchTab.Timer : r.Symbol == "calendar" ? NotchTab.Calendar : NotchTab.Weather;
            rightText = Text(r.Text, RightTextSize, r.Color, TextWidth(r.Text));
            var rightPart = new HorizontalStackLayout
            {
                Spacing = RightSpacing,
                VerticalOptions = LayoutOptions.Center,
                Children = { r.Multicolor ? Ui.Symbol(r.Symbol, 12, multicolor: true) : Ui.Symbol(r.Symbol, 11, r.Color), rightText }
            };
            Add(rightPart, RightTextSize + RightSpacing + rightText.WidthRequest, rightTab);
        }

        if (parts.Count == 0 && !preview)
            return null;

        var split = Balance(parts.Select(p => p.Width).ToList(), rightText != null);
        var left = Wing(parts.Take(split).ToList(), LayoutOptions.Start, out var leftContent);
        var right = Wing(parts.Skip(split).ToList(), LayoutOptions.End, out var rightContent);
        var innerGap = cutoutWidth > 0 ? CameraGap : MiddleGap;
        var leftNeeds = left != null ? Math.Ceiling(EdgeGap + leftContent + innerGap) : 0;
        var rightNeeds = right != null ? Math.Ceiling(innerGap + rightContent + EdgeGap) : 0;

        var (leftWidth, rightWidth) = Widths(leftWish, rightWish, locked, leftNeeds, rightNeeds);
        return new PeekView(cutoutWidth, leftWidth, rightWidth, minWidth, height, left, right, rightText, readings, ticking, showWeather, countdown, calendar, weather, stats, time);
    }

    /// <summary>
    /// A part that opens its own tab when clicked. It sits on the notch, whose click opens the last tab;
    /// the controller decides which click wins, and only acts on it when the notch opens on a click.
    /// </summary>
    static Border Opens(View part, NotchTab tab, Action<NotchTab> pressed)
    {
        var border = new Border
        {
            StrokeThickness = 0,
            BackgroundColor = Colors.Transparent,
            Padding = 0,
            VerticalOptions = LayoutOptions.Center,
            Content = part
        };
        border.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(() => pressed(tab)) });
        return border;
    }

    /// <summary>A symbol alone, as a part.</summary>
    static Image Glyph(string symbol, Color color)
    {
        var image = Ui.Symbol(symbol, BadgeSymbolSize, color);
        image.VerticalOptions = LayoutOptions.Center;
        return image;
    }

    static View Badge(string symbol, Color color, string text, Color ink, out double width, string? widest = null)
        => Badge(symbol, color, text, ink, out width, out _, widest);

    /// <summary>
    /// A symbol and a short text after it ("3", "85%"). <paramref name="widest"/> is the widest the text can
    /// grow to while ticking in place, which doesn't rebuild the wing.
    /// </summary>
    static View Badge(string symbol, Color color, string text, Color ink, out double width, out Label label, string? widest = null)
    {
        var textWidth = TextWidth(widest ?? text);
        label = Text(text, RightTextSize, ink, textWidth);
        label.VerticalOptions = LayoutOptions.Center;
        width = Ui.SymbolBox(BadgeSymbolSize) + RightSpacing + textWidth;
        return new HorizontalStackLayout { Spacing = RightSpacing, VerticalOptions = LayoutOptions.Center, Children = { Glyph(symbol, color), label } };
    }

    /// <summary>Dictation's badge for where it is: the mic, its length and level while listening, then a spinner, a tick or a problem.</summary>
    static View DictationBadge(VoiceTypingService dictation, out double width, List<(Label, Func<string>)> ticking)
    {
        switch (dictation.State)
        {
            case VoiceTypingState.Listening:
            {
                var meter = new CapsuleDrawable { Fill = Ui.Red, Track = Ui.Raised };
                var graph = Drawing.View(meter, LevelWidth, 5);
                EventHandler moved = (_, _) =>
                {
                    meter.Value = dictation.Level;
                    graph.Invalidate();
                };
                graph.Loaded += (_, _) => dictation.LevelChanged += moved;
                graph.Unloaded += (_, _) => dictation.LevelChanged -= moved;
                string Length() => VoiceNotesService.Format(dictation.Elapsed);
                var textWidth = TextWidth("88:88");
                var label = Text(Length(), RightTextSize, Ui.Red, textWidth);
                label.VerticalOptions = LayoutOptions.Center;
                ticking.Add((label, Length));
                width = Ui.SymbolBox(BadgeSymbolSize) + RightSpacing + LevelWidth + RightSpacing + textWidth;
                return new HorizontalStackLayout { Spacing = RightSpacing, VerticalOptions = LayoutOptions.Center, Children = { Glyph(dictation.IsHandsFree ? "mic.circle.fill" : "mic.fill", Ui.Red), graph, label } };
            }
            case VoiceTypingState.Working:
                width = Ui.SymbolBox(BadgeSymbolSize);
                return Glyph("waveform", Ui.Teal);
            case VoiceTypingState.Done:
                width = Ui.SymbolBox(BadgeSymbolSize);
                return Glyph("checkmark.circle.fill", Ui.Green);
            default:
            {
                var message = dictation.Message ?? "";
                var part = Badge("exclamationmark.triangle.fill", Ui.Orange, message, Ui.Orange, out width);
                ToolTipProperties.SetText(part, message);
                return part;
            }
        }
    }

    /// <summary>How wide the dictation badge's level meter is.</summary>
    const double LevelWidth = 18;

    /// <summary>The download badge's symbol: coming down, waiting (paused, or for a connection), or being checked.</summary>
    public static (string Symbol, Color Tint) DownloadLook(ModelDownloadState state) => state switch
    {
        ModelDownloadState.Downloading or ModelDownloadState.Queued => ("arrow.down.circle.fill", Ui.Purple),
        ModelDownloadState.Verifying => ("checkmark.shield.fill", Ui.Teal),
        _ => ("pause.circle.fill", Ui.Secondary)
    };

    /// <summary>"42%", "Verifying" or "Paused": what fits beside the badge's symbol.</summary>
    static string DownloadText(ModelDownload download) => download.State switch
    {
        ModelDownloadState.Verifying => L.Verifying,
        ModelDownloadState.Paused => L.Paused,
        _ => $"{download.Fraction * 100:0}%"
    };

    /// <summary>The share's badge symbol: which way files are moving, or the share itself while nothing is.</summary>
    public static (string Symbol, Color Tint) ShareLook(Share.Server.ShareGlance glance)
        => (glance.DownloadBytesPerSecond > 0, glance.UploadBytesPerSecond > 0) switch
        {
            (true, false) => ("arrow.down.circle.fill", Ui.Teal),
            (false, true) => ("arrow.up.circle.fill", Ui.Orange),
            (true, true) => ("folder.badge.person.crop", Ui.Green),
            _ => ("folder.badge.person.crop", Ui.Blue)
        };

    /// <summary>"4.1 MB/s · 2" while files move (the count only when it's more than one), else just how many are on.</summary>
    static string ShareText(Share.Server.ShareGlance glance)
    {
        if (!glance.IsMoving)
            return glance.People.ToString();
        var speed = Speed(glance.BytesPerSecond);
        return glance.People > 1 ? $"{speed} · {glance.People}" : speed;
    }

    static string Speed(double bytesPerSecond)
    {
        string[] units = ["B/s", "KB/s", "MB/s", "GB/s"];
        var value = bytesPerSecond;
        var unit = 0;
        while (value >= 1000 && unit < units.Length - 1)
        {
            value /= 1000;
            unit++;
        }
        return unit == 0 ? $"{value:0} {units[0]}" : value >= 100 ? $"{value:0} {units[unit]}" : $"{value:0.#} {units[unit]}";
    }

    /// <summary>A count for a badge: 99+ past 99, so it stays small.</summary>
    static string Badged(int n) => n > 99 ? "99+" : n.ToString();

    static string BatterySymbol(BatteryReading b) => b switch
    {
        { Charging: true } => "battery.100percent.bolt",
        { Percent: >= 88 } => "battery.100percent",
        { Percent: >= 63 } => "battery.75percent",
        { Percent: >= 38 } => "battery.50percent",
        { Percent: >= 13 } => "battery.25percent",
        _ => "battery.0percent"
    };

    /// <summary>
    /// How many of the parts go in the left wing, the rest going right: whichever split leaves the wider wing
    /// narrowest, so neither side is crowded while the other sits empty. A tie keeps more on the left, where
    /// the parts start.
    /// </summary>
    /// <param name="keepLast">The last part (the countdown, a meeting or the weather) stays on the right.</param>
    public static int Balance(IReadOnlyList<double> widths, bool keepLast)
    {
        double Side(int from, int to) => to <= from ? 0 : widths.Skip(from).Take(to - from).Sum() + WingSpacing * (to - from - 1);

        var most = keepLast ? widths.Count - 1 : widths.Count;
        var best = most;
        var bestWidest = double.MaxValue;
        for (var split = most; split >= 0; split--)
        {
            var widest = Math.Max(Side(0, split), Side(split, widths.Count));
            if (widest < bestWidest)
            {
                best = split;
                bestWidest = widest;
            }
        }
        return best;
    }

    /// <summary>A wing's parts in a row, or null with none; <paramref name="width"/> is what they take up.</summary>
    static HorizontalStackLayout? Wing(IReadOnlyList<(View View, double Width)> parts, LayoutOptions align, out double width)
    {
        width = parts.Sum(p => p.Width) + WingSpacing * Math.Max(0, parts.Count - 1);
        if (parts.Count == 0)
            return null;

        var row = new HorizontalStackLayout { Spacing = WingSpacing, VerticalOptions = LayoutOptions.Center, HorizontalOptions = align };
        foreach (var part in parts)
            row.Add(part.View);
        return row;
    }

    /// <summary>One music button. Play/pause shows what a click would do; the peek is rebuilt when that changes.</summary>
    static Border MusicButton(PeekMusicButton button, bool playing, INowPlayingService media, Action pressed)
    {
        var (symbol, hint, act) = button switch
        {
            PeekMusicButton.Previous => ("backward.fill", L.Previous, (Action)media.Previous),
            PeekMusicButton.Next => ("forward.fill", L.Next, media.Next),
            _ => (playing ? "pause.fill" : "play.fill", L.PlayOrPause, media.PlayPause)
        };
        return Ui.SymbolButton(symbol, () =>
        {
            pressed();
            act();
        }, MusicButtonSize, Ui.Text, hint, padding: MusicButtonPadding);
    }

    /// <summary>
    /// A reading: its tag ("CPU") or symbol, then the value. The value is as wide as the widest it can be,
    /// so ticking in place (which doesn't rebuild the wing) never outgrows the room it was given.
    /// </summary>
    static View Reading(PeekItemInfo info, SystemStats? current, out Label value, out double width)
    {
        View label;
        double labelWidth;
        if (info.Tag is { } tag)
        {
            labelWidth = TextWidth(tag, ReadingTagSize);
            label = Text(tag, ReadingTagSize, info.Color, labelWidth);
        }
        else
        {
            labelWidth = Ui.SymbolBox(ReadingSymbolSize);
            label = Ui.Symbol(info.Symbol, ReadingSymbolSize, info.Color);
        }

        var widest = info.Tag != null ? "888%" : SystemStatsService.CompactWidest;
        var valueWidth = TextWidth(widest);
        // Hard by its tag or symbol: the room for a wider value trails after it, not between them.
        value = Text(Value(info.Item, current), RightTextSize, Ui.Text, valueWidth);

        width = labelWidth + ReadingSpacing + valueWidth;
        return new HorizontalStackLayout { Spacing = ReadingSpacing, VerticalOptions = LayoutOptions.Center, Children = { label, value } };
    }

    static string Value(PeekItem item, SystemStats? s)
    {
        static string Percent(double? percent) => percent is { } p ? $"{Math.Clamp(p, 0, 100):0}%" : "—";

        if (s == null)
            return "—";

        return item switch
        {
            PeekItem.Cpu => Percent(s.CpuPercent),
            PeekItem.Gpu => Percent(s.GpuPercent),
            PeekItem.Memory => Percent(s.MemoryPercent),
            PeekItem.NetworkIn => SystemStatsService.Compact(s.NetInPerSec),
            PeekItem.NetworkOut => SystemStatsService.Compact(s.NetOutPerSec),
            PeekItem.DiskRead => SystemStatsService.Compact(s.DiskReadPerSec),
            PeekItem.DiskWrite => SystemStatsService.Compact(s.DiskWritePerSec),
            _ => ""
        };
    }

    /// <summary>The wings' widths: each the wish or its content's need, whichever is more; locked, the wider for both.</summary>
    public static (double Left, double Right) Widths(double leftWish, double rightWish, bool locked, double leftNeeds, double rightNeeds)
    {
        var left = Math.Max(leftWish, leftNeeds);
        var right = Math.Max(rightWish, rightNeeds);
        return locked ? (Math.Max(left, right), Math.Max(left, right)) : (left, right);
    }

    /// <summary>
    /// The room a wing's bold text needs as the platform will draw it, with <see cref="TextSlack"/>. Every
    /// digit is measured as an 8, the widest, so a text ticking in place (which doesn't rebuild the wing)
    /// never outgrows the width it was given.
    /// </summary>
    static double TextWidth(string text, double size = RightTextSize)
    {
        var widest = new string(text.Select(c => char.IsAsciiDigit(c) ? '8' : c).ToArray());
        return Math.Ceiling(Ui.Platform.TextWidth(widest, size, bold: true)) + TextSlack;
    }

    /// <summary>A wing's bold text at the width it was measured to. Never cut short with an ellipsis.</summary>
    static Label Text(string text, double size, Color color, double width)
    {
        var label = Ui.Label(text, size, bold: true, color: color, width: width);
        label.LineBreakMode = LineBreakMode.NoWrap;
        return label;
    }

    static (string Symbol, bool Multicolor, string Text, Color Color)? Right(CountdownService countdown, CalendarService calendar, WeatherService weather, bool showWeather, TimeProvider time)
    {
        if (countdown.IsActive)
            return (countdown.IsPaused ? "pause.fill" : "timer", false, CountdownService.Format(countdown.Remaining), countdown.IsPaused ? Ui.Secondary : Ui.Orange);

        if (calendar.StartingWithin(TimeSpan.FromMinutes(15)) is { } next)
            return ("calendar", false, L.InMinutesFormat(Math.Max(1, (int)Math.Ceiling((next.Start - time.GetLocalNow().DateTime).TotalMinutes))), next.Color);

        // Nothing more urgent: the weather where you are, the way the iPhone's island idles.
        if (showWeather && weather.Selected is { } report)
            return (WeatherService.Symbol(report.Code, report.IsDay), true, WeatherService.Degrees(report.Temperature), Ui.Text);

        return null;
    }

    public void Tick()
    {
        foreach (var (label, text) in this.live)
            label.Text = text();

        if (this.right != null && Right(this.countdown, this.calendar, this.weather, this.showWeather, this.time) is { } r)
            this.right.Text = r.Text;

        if (this.readings.Count > 0)
        {
            var s = this.stats.Sample();
            foreach (var (item, value) in this.readings)
                value.Text = Value(item, s);
        }
    }
}

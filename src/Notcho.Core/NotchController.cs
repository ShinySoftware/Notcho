using Shiny;
using Shiny.Maui.Controls;
using Shiny.Maui.Controls.Desktop.FileDrop;
using Shiny.Maui.Controls.Desktop.Notch;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Services.Deck;
using Notcho.Views;

namespace Notcho;

/// <summary>
/// Decides what one display's notch shows, and when. <see cref="Notches"/> makes one per display the notch
/// is on, and each opens and closes on its own; what happens everywhere (a new song, a finished countdown,
/// the volume keys) shows on each.
/// </summary>
/// <remarks>
/// <para>
/// Three modes. <b>Peek</b> is the resting state: a wing either side of the camera with what's playing and
/// the countdown — or nothing, in which case the notch vanishes into the camera housing. <b>Panel</b> is
/// the expanded notch with tabs, opened by hovering. <b>Hud</b> flashes for a moment when the volume or
/// brightness keys are used.
/// </para>
/// <para>
/// The content is rebuilt whole when its structure changes (a new mode, a new tab, a new track, a file
/// dropped) and ticked in place otherwise, because the AppKit head will not realise views added to a
/// layout that is already on screen. A rebuild that would produce the same thing is skipped.
/// </para>
/// </remarks>
public sealed class NotchController : IDisposable
{
    enum Mode
    {
        Peek,
        Panel,
        Hud
    }

    static readonly TimeSpan HoverCloseDelay = TimeSpan.FromMilliseconds(380);
    static readonly TimeSpan HudDuration = TimeSpan.FromSeconds(1.6);
    /// <summary>How long a finished countdown holds the panel open when nobody is hovering it.</summary>
    static readonly TimeSpan FinishedHold = TimeSpan.FromSeconds(6);
    /// <summary>How long a new song holds the panel open when nobody is hovering it.</summary>
    static readonly TimeSpan TrackChangeHold = TimeSpan.FromSeconds(4);
    /// <summary>How often a game that's on is fetched again.</summary>
    static readonly TimeSpan SportsPollEvery = TimeSpan.FromSeconds(20);
    /// <summary>A display change arrives as a burst of notifications; act once it settles.</summary>
    static readonly TimeSpan ScreensSettleDelay = TimeSpan.FromMilliseconds(400);
    /// <summary>A click on the notch this soon after one of its music buttons was the same click, not a second one.</summary>
    static readonly TimeSpan ButtonClickGuard = TimeSpan.FromMilliseconds(400);
    /// <summary>A new song this soon after the notch's own next or previous was asked for, so it doesn't pop the panel open.</summary>
    static readonly TimeSpan ButtonTrackChangeGuard = TimeSpan.FromSeconds(3);
    /// <summary>How long the notch stays out, even with nothing to show, after its size is changed in Settings.</summary>
    static readonly TimeSpan SizePreviewHold = TimeSpan.FromSeconds(2.5);

    readonly INotchWindowService notch;
    readonly IFileDropService fileDrop;
    readonly AppSettings settings;
    readonly INowPlayingService media;
    readonly SystemControlsService controls;
    readonly SystemStatsService stats;
    readonly ProcessListService processes;
    readonly CalendarService calendar;
    readonly CountdownService countdown;
    readonly KeepAwakeService awake;
    readonly PresentationService presentation;
    readonly FileTrayService tray;
    readonly TeleprompterService prompter;
    readonly WeatherService weather;
    readonly SportsService sports;
    readonly NewsService news;
    readonly RssService rss;
    readonly SocialService social;
    readonly CodeService code;
    readonly StocksService stocks;
    readonly ContactsService contacts;
    readonly ContactSearch contactSearch;
    readonly RemoteImages images;
    readonly VoiceNotesService notes;
    readonly TasksService tasks;
    readonly TaskEntry taskEntry;
    readonly EventEntry eventEntry;
    readonly ClipboardService clipboard;
    readonly CalculatorService calculator;
    readonly ConverterService converter;
    readonly UnitsService units;
    readonly PasswordService passwords;
    readonly ShareService share;
    readonly SpeechModels speechModels;
    readonly TranslationService translation;
    readonly PostService post;
    readonly DisplayService display;
    readonly VirtualDisplayService virtualDisplays;
    readonly bool hasMirror;
    readonly ICameraControls? cameraControls;
    readonly CaptureService capture;
    readonly AirPlayService receiver;
    readonly TabFactory tabs;
    readonly DeckService deck;
    readonly DeckRemote remote;
    readonly IBatteryReader? battery;
    /// <summary>The battery as last read, and when: read at most every <see cref="BatteryReadEvery"/>.</summary>
    (BatteryReading? Reading, DateTimeOffset At) lastBattery = (null, DateTimeOffset.MinValue);
    static readonly TimeSpan BatteryReadEvery = TimeSpan.FromSeconds(30);
    readonly IPlatformShell shell;
    readonly IDispatcher dispatcher;
    readonly TimeProvider time;

    Mode mode = Mode.Peek;
    NotchTab tab;
    HudKind hudKind;
    ILiveView? live;
    string? shownKey;
    /// <summary>What the open panel's neck was built from (see <see cref="BuildNeck"/>).</summary>
    string? neckKey;
    bool dragging;
    /// <summary>The drag carries an app the platform can trust, so the tray shows a target for that too.</summary>
    /// <summary>Files are being dragged over the notch, and the tray offers these targets.</summary>
    TrayDrag? drag;
    /// <summary>Files are being dragged onto the Converter tab, which was showing: they go there.</summary>
    bool draggingToConverter;
    bool pinnedByUser;
    /// <summary>The panel's handle is being dragged: it stays open, even with the pointer outside for a moment.</summary>
    bool resizing;
    /// <summary>The Translation tab's text was typed in the panel: when typing stops, it closes as it would have.</summary>
    bool translationTyped;
    /// <summary>As <see cref="translationTyped"/>, for the Post tab's post.</summary>
    bool postTyped;
    /// <summary>A new resolution was on trial at the last change: when it's settled, the panel closes as it would have.</summary>
    bool displayTrial;
    /// <summary>The last song seen, so a new one can be told from a play/pause or a refresh.</summary>
    string? lastTrackKey;
    /// <summary>The tab to go back to once a song-change pop-open folds away, so it doesn't change the user's tab.</summary>
    NotchTab? tabBeforePop;
    int hoverToken;
    int hudToken;
    bool rendering;
    bool renderQueued;
    bool disposed;
    /// <summary>Takes this notch's handlers back off the shared services (see <see cref="On"/>).</summary>
    readonly List<Action> unsubscribe = [];
    int tickToken;
    int screensToken;
    int previewToken;
    bool previewingSize;
    bool sportsPolling;
    /// <summary>The display changed: an open panel is built again rather than switched in place.</summary>
    bool reseat;
    /// <summary>Whether the open panel's controls carry a play button (see <see cref="ShowIn"/>); null before any.</summary>
    bool? controlsShowPlay;
    /// <summary>When a music button on the closed notch was last clicked.</summary>
    DateTimeOffset musicButtonPressedAt = DateTimeOffset.MinValue;
    /// <summary>When a part of the closed notch with a tab of its own (the share's badge) was last clicked.</summary>
    DateTimeOffset partPressedAt = DateTimeOffset.MinValue;

    public NotchController(
        INotchWindowService notch,
        IFileDropService fileDrop,
        AppSettings settings,
        INowPlayingService media,
        SystemControlsService controls,
        SystemStatsService stats,
        ProcessListService processes,
        CalendarService calendar,
        CountdownService countdown,
        KeepAwakeService awake,
        PresentationService presentation,
        FileTrayService tray,
        TeleprompterService prompter,
        WeatherService weather,
        SportsService sports,
        NewsService news,
        RssService rss,
        SocialService social,
        CodeService code,
        StocksService stocks,
        ContactsService contacts,
        ContactSearch contactSearch,
        RemoteImages images,
        VoiceNotesService notes,
        TasksService tasks,
        TaskEntry taskEntry,
        EventEntry eventEntry,
        ClipboardService clipboard,
        CalculatorService calculator,
        ConverterService converter,
        UnitsService units,
        PasswordService passwords,
        ShareService share,
        TranslationService translation,
        PostService post,
        DisplayService display,
        VirtualDisplayService virtualDisplays,
        IEnumerable<MirrorSupport> mirror,
        IEnumerable<ICameraControls> cameraControls,
        CaptureService capture,
        AirPlayService receiver,
        IEnumerable<IBatteryReader> batteries,
        TabFactory tabs,
        DeckService deck,
        DeckRemote remote,
        SpeechModels speechModels,
        IPlatformShell shell,
        IDispatcher dispatcher,
        TimeProvider time)
    {
        this.speechModels = speechModels;
        this.notch = notch;
        this.fileDrop = fileDrop;
        this.settings = settings;
        Ui.ClosedFill = settings.ClosedNotchFill;
        Ui.OpenFill = settings.OpenNotchFill;
        this.media = media;
        this.controls = controls;
        this.stats = stats;
        this.processes = processes;
        this.calendar = calendar;
        this.countdown = countdown;
        this.awake = awake;
        this.presentation = presentation;
        this.tray = tray;
        this.prompter = prompter;
        this.weather = weather;
        this.sports = sports;
        this.news = news;
        this.rss = rss;
        this.social = social;
        this.code = code;
        this.stocks = stocks;
        this.contacts = contacts;
        this.contactSearch = contactSearch;
        this.images = images;
        this.notes = notes;
        this.tasks = tasks;
        this.taskEntry = taskEntry;
        this.eventEntry = eventEntry;
        this.clipboard = clipboard;
        this.calculator = calculator;
        this.converter = converter;
        this.units = units;
        this.passwords = passwords;
        this.share = share;
        this.translation = translation;
        this.post = post;
        this.display = display;
        this.virtualDisplays = virtualDisplays;
        this.hasMirror = mirror.Any();
        this.cameraControls = cameraControls.FirstOrDefault();
        this.capture = capture;
        this.receiver = receiver;
        this.battery = batteries.FirstOrDefault();
        this.tabs = tabs;
        this.deck = deck;
        this.remote = remote;
        this.shell = shell;
        this.dispatcher = dispatcher;
        this.time = time;
        this.tab = Enum.TryParse<NotchTab>(settings.LastTab, out var t) ? t : NotchTab.Media;
    }

    /// <summary>Opens Settings. Set by <see cref="Notches"/>, from the app, which owns the window.</summary>
    public Action? OpenSettings { get; set; }

    /// <summary>The display this notch is on; null for the primary display.</summary>
    public string? DisplayId => this.notch.DisplayId;

    /// <summary>The tabs this platform has.</summary>
    public IReadOnlyList<NotchTabInfo> AvailableTabs => Available(this.capture.IsAvailable, this.hasMirror, this.contacts.IsSupported, this.receiver.IsAvailable);

    /// <summary>The tabs a platform that can capture the screen or not, with a camera or not, contacts or not, and a receiver or not, has.</summary>
    public static IReadOnlyList<NotchTabInfo> Available(bool hasCapture, bool hasMirror, bool hasContacts, bool hasAirPlay) => NotchTabInfo.All
        .Where(t => t.Tab switch
        {
            NotchTab.Capture => hasCapture,
            NotchTab.Mirror => hasMirror,
            NotchTab.Contacts => hasContacts,
            NotchTab.AirPlay => hasAirPlay,
            _ => true
        })
        .ToList();

    /// <summary>The tabs that can be opened: every one this platform has, on the strip or in All tabs.</summary>
    IReadOnlyList<NotchTabInfo> UsableTabs => this.AvailableTabs.Count > 0 ? this.AvailableTabs : [NotchTabInfo.All[0]];

    /// <summary>The favourites on the strip, in their order: usable ones only. Can be none: All tabs is always there.</summary>
    IReadOnlyList<NotchTabInfo> StripTabs
    {
        get
        {
            var usable = this.UsableTabs;
            return this.settings.StripTabs
                .Select(name => usable.FirstOrDefault(t => t.Tab.ToString() == name))
                .OfType<NotchTabInfo>()
                .ToList();
        }
    }

    /// <summary>Puts a tab on the strip, or takes it off (back to All tabs). The strip holds <see cref="AppSettings.MaxStripTabs"/>.</summary>
    void ToggleStrip(NotchTab tab)
    {
        var name = tab.ToString();
        // Only tabs that can be opened here count towards the limit: a favourite this platform lost doesn't hold a place.
        var usable = this.UsableTabs.Select(t => t.Tab.ToString()).ToHashSet();
        var strip = this.settings.StripTabs.Where(usable.Contains).ToList();
        if (strip.Remove(name))
            this.settings.StripTabs = strip;
        else if (strip.Count < AppSettings.MaxStripTabs)
            this.settings.StripTabs = strip.Append(name).ToList();
    }

    /// <summary>The notch should stay open even when the pointer leaves.</summary>
    bool IsPinned => this.pinnedByUser || this.resizing || this.translation.IsTyping || this.translation.IsDictating || this.post.IsTyping || this.display.Pending != null || this.dragging || this.prompter.IsRunning || this.prompter.IsListening || this.notes.IsRecording || this.taskEntry.IsOpen || this.eventEntry.IsOpen || this.deck.NotchEditing || this.remote.PendingPairing != null;

    public async Task StartAsync()
    {
        this.notch.PointerEntered += (_, _) => this.OnPointer(true);
        this.notch.PointerExited += (_, _) => this.OnPointer(false);
        this.notch.Tapped += (_, _) => this.OnTapped();
        // Grabbed to move: a hover that was about to open it is called off.
        this.notch.DragStarted += (_, _) => ++this.hoverToken;
        this.notch.DragCompleted += (_, _) =>
        {
            if (this.DisplayId is { } id)
                this.settings.SetNotchPosition(id, this.notch.HorizontalPosition);
        };

        this.On<EventHandler<FileDragEventArgs>>(h => this.fileDrop.DragEnter += h, h => this.fileDrop.DragEnter -= h, (_, e) =>
        {
            if (!IsNotchWindow(e.Window))
                return;
            this.dragging = true;
            // Onto the Converter tab while it shows: it takes them. Otherwise the tray, which offers the converter too.
            if (this.mode == Mode.Panel && this.tab == NotchTab.Converter)
            {
                this.draggingToConverter = true;
                return;
            }
            var app = e.Files.Any(f => f.FullPath is { } path && this.tray.Actions.CanRemoveQuarantine(path));
            var convert = this.UsableTabs.Any(t => t.Tab == NotchTab.Converter);
            this.drag = app || convert ? new TrayDrag(convert, app) : null;
            this.Open(NotchTab.Tray);
        });
        this.On<EventHandler<FileDragEventArgs>>(h => this.fileDrop.DragOver += h, h => this.fileDrop.DragOver -= h, (_, e) =>
        {
            if (this.drag != null && IsNotchWindow(e.Window))
                this.LiveTray?.DragMoved(e.Position);
        });
        this.On<EventHandler<FileDragEventArgs>>(h => this.fileDrop.DragLeave += h, h => this.fileDrop.DragLeave -= h, (_, e) =>
        {
            if (!IsNotchWindow(e.Window))
                return;
            this.dragging = false;
            this.draggingToConverter = false;
            this.EndDrag();
            this.ScheduleClose();
        });
        this.On<EventHandler<FileDropEventArgs>>(h => this.fileDrop.Dropped += h, h => this.fileDrop.Dropped -= h, (_, e) =>
        {
            if (!IsNotchWindow(e.Window))
                return;
            this.dragging = false;
            var paths = e.Files.Select(f => f.FullPath).OfType<string>().ToList();
            var target = this.draggingToConverter
                ? DropTargetKind.Convert
                : this.drag != null ? this.LiveTray?.TargetAt(e.Position) ?? DropTargetKind.Tray : DropTargetKind.Tray;
            this.drag = null;
            this.draggingToConverter = false;
            if (target == DropTargetKind.Convert)
            {
                this.converter.Add(paths);
                this.Open(NotchTab.Converter);
                this.ScheduleClose();
                return;
            }
            // Dropped on the trust target: the apps are trusted, not kept. Anything else in the drag still goes in the tray.
            var apps = target == DropTargetKind.Trust ? paths.Where(this.tray.Actions.CanRemoveQuarantine).ToList() : [];
            this.tray.Add(paths.Except(apps));
            foreach (var app in apps)
                _ = this.tray.RemoveQuarantineAsync(app);
            this.Open(NotchTab.Tray);
            this.ScheduleClose();
        });

        this.On<EventHandler>(h => this.media.Changed += h, h => this.media.Changed -= h, (_, _) =>
        {
            this.PopOpenOnNewTrack();
            this.Rebuild(NotchTab.Media);
            // Any tab: the controls bar's play/pause follows the player.
            (this.live as PanelView)?.Controls.Tick();
            this.ScheduleTick();
        });
        this.On<EventHandler>(h => this.countdown.StateChanged += h, h => this.countdown.StateChanged -= h, (_, _) =>
        {
            this.Rebuild(NotchTab.Timer);
            this.ScheduleTick();
        });
        this.On<EventHandler>(h => this.countdown.Finished += h, h => this.countdown.Finished -= h, (_, _) =>
        {
            // Opened to say so, not by a hover - so no pointer leaving will close it. Hovering it keeps it.
            this.Open(NotchTab.Timer);
            this.ScheduleClose(FinishedHold);
        });
        this.On<EventHandler>(h => this.awake.StateChanged += h, h => this.awake.StateChanged -= h, (_, _) =>
        {
            this.Rebuild(NotchTab.Awake);
            // The cup comes and goes in the neck too, which a rebuild of the tab it's on leaves alone.
            this.RefreshNeck();
            this.ScheduleTick();
        });
        // Presentation mode's chips on the Keep Awake and Teleprompter tabs, and its card on the Deck tab.
        this.On<EventHandler>(h => this.presentation.Changed += h, h => this.presentation.Changed -= h, (_, _) =>
        {
            this.Rebuild(NotchTab.Awake);
            this.Rebuild(NotchTab.Deck);
            this.Rebuild(NotchTab.Prompter);
        });
        this.On<EventHandler>(h => this.deck.LayoutChanged += h, h => this.deck.LayoutChanged -= h, (_, _) =>
        {
            this.Rebuild(NotchTab.Deck);
            if (!this.deck.NotchEditing)
                this.ScheduleClose();
        });
        this.On<EventHandler>(h => this.remote.Changed += h, h => this.remote.Changed -= h, (_, _) =>
        {
            // A phone wanting to pair opens the deck, so the Allow / Deny can be answered.
            if (this.remote.PendingPairing != null && !(this.mode == Mode.Panel && this.tab == NotchTab.Deck))
                this.Open(NotchTab.Deck);
            else
                this.Rebuild(NotchTab.Deck);
            // The antenna in the closed notch.
            this.RefreshNeck();
        });
        this.On<EventHandler>(h => this.calendar.Changed += h, h => this.calendar.Changed -= h, (_, _) => this.Rebuild(NotchTab.Calendar));
        this.On<EventHandler>(h => this.tray.Changed += h, h => this.tray.Changed -= h, (_, _) => this.Rebuild(NotchTab.Tray));
        this.On<EventHandler>(h => this.prompter.StateChanged += h, h => this.prompter.StateChanged -= h, (_, _) =>
        {
            this.Rebuild(NotchTab.Prompter);
            if (!this.prompter.IsRunning && !this.prompter.IsListening)
                this.ScheduleClose();
        });
        this.On<EventHandler>(h => this.prompter.WordChanged += h, h => this.prompter.WordChanged -= h, (_, _) =>
        {
            if (this.live is PanelView { Body: PrompterTab prompterTab })
                prompterTab.ShowWord();
        });
        this.On<EventHandler>(h => this.prompter.Scrolled += h, h => this.prompter.Scrolled -= h, (_, _) =>
        {
            if (this.live is PanelView { Body: PrompterTab prompterTab })
                prompterTab.Scroll();
        });
        this.On<EventHandler<HudKind>>(h => this.controls.ChangedExternally += h, h => this.controls.ChangedExternally -= h, (_, kind) => this.ShowHud(kind));
        this.On<EventHandler>(h => this.weather.Changed += h, h => this.weather.Changed -= h, (_, _) => this.Rebuild(NotchTab.Weather));
        this.On<EventHandler>(h => this.news.Changed += h, h => this.news.Changed -= h, (_, _) => this.Rebuild(NotchTab.News));
        this.On<EventHandler>(h => this.rss.Changed += h, h => this.rss.Changed -= h, (_, _) => this.Rebuild(NotchTab.Rss));
        this.On<EventHandler>(h => this.social.Changed += h, h => this.social.Changed -= h, (_, _) => this.Rebuild(NotchTab.Social));
        this.On<EventHandler>(h => this.code.Changed += h, h => this.code.Changed -= h, (_, _) => this.Rebuild(NotchTab.Code));
        this.On<EventHandler>(h => this.stocks.Changed += h, h => this.stocks.Changed -= h, (_, _) => this.Rebuild(NotchTab.Stocks));
        this.On<EventHandler>(h => this.contacts.Changed += h, h => this.contacts.Changed -= h, (_, _) => this.Rebuild(NotchTab.Contacts));
        this.On<EventHandler>(h => this.sports.Changed += h, h => this.sports.Changed -= h, (_, _) =>
        {
            this.Rebuild(NotchTab.Sports);
            // The picked game's score is in the closed notch, which the open panel hangs from.
            this.RefreshNeck();
            this.PollSports();
        });
        this.On<EventHandler>(h => this.tasks.Changed += h, h => this.tasks.Changed -= h, (_, _) => this.Rebuild(NotchTab.Tasks));
        this.On<EventHandler>(h => this.clipboard.Changed += h, h => this.clipboard.Changed -= h, (_, _) => this.Rebuild(NotchTab.Clipboard));
        this.On<EventHandler>(h => this.calculator.Changed += h, h => this.calculator.Changed -= h, (_, _) => this.Rebuild(NotchTab.Calculator));
        this.On<EventHandler>(h => this.converter.Changed += h, h => this.converter.Changed -= h, (_, _) => this.Rebuild(NotchTab.Converter));
        this.On<EventHandler>(h => this.units.Changed += h, h => this.units.Changed -= h, (_, _) => this.Rebuild(NotchTab.Units));
        this.On<EventHandler>(h => this.passwords.Changed += h, h => this.passwords.Changed -= h, (_, _) => this.Rebuild(NotchTab.Passwords));
        this.On<EventHandler>(h => this.share.Changed += h, h => this.share.Changed -= h, (_, _) => this.Rebuild(NotchTab.Share));
        this.On<EventHandler>(h => this.translation.Changed += h, h => this.translation.Changed -= h, (_, _) =>
        {
            // While the text is typed in the panel, the tab updates in place and the panel stays open.
            if (this.translation.IsTyping)
            {
                this.translationTyped = true;
                return;
            }
            this.Rebuild(NotchTab.Translation);
            if (this.translationTyped && this.mode == Mode.Panel && !this.notch.IsPointerOver)
                this.ScheduleClose();
            this.translationTyped = false;
        });
        this.On<EventHandler>(h => this.post.Changed += h, h => this.post.Changed -= h, (_, _) =>
        {
            // As Translation: while the post is typed in the panel, the tab updates in place and the panel stays open.
            if (this.post.IsTyping)
            {
                this.postTyped = true;
                return;
            }
            this.Rebuild(NotchTab.Post);
            if (this.postTyped && this.mode == Mode.Panel && !this.notch.IsPointerOver)
                this.ScheduleClose();
            this.postTyped = false;
        });
        this.On<EventHandler>(h => this.virtualDisplays.Changed += h, h => this.virtualDisplays.Changed -= h, (_, _) => this.Rebuild(NotchTab.Display));
        this.On<EventHandler>(h => this.display.Changed += h, h => this.display.Changed -= h, (_, _) =>
        {
            this.Rebuild(NotchTab.Display);
            // A resolution on trial holds the panel open until it's kept or put back; then it closes as it would have.
            var trying = this.display.Pending != null;
            if (this.displayTrial && !trying && this.mode == Mode.Panel && !this.notch.IsPointerOver)
                this.ScheduleClose();
            this.displayTrial = trying;
        });
        // A Whisper model starting or finishing its download shows on the closed notch at once.
        this.On<EventHandler>(h => this.speechModels.Changed += h, h => this.speechModels.Changed -= h, (_, _) => this.dispatcher.Dispatch(this.OnModelDownload));
        // Someone arriving on the share shows on the closed notch at once, not at the next minute's tick.
        this.On<EventHandler>(h => this.share.Activity.Changed += h, h => this.share.Activity.Changed -= h, (_, _) => this.dispatcher.Dispatch(this.OnShareActivity));
        // Typing a task holds the panel open behind the popup; done typing, it closes as usual.
        // One popup serves both (see EntryWindow), so this hears either closing.
        this.On<EventHandler>(h => this.taskEntry.Closed += h, h => this.taskEntry.Closed -= h, (_, _) => this.ScheduleClose());
        this.On<EventHandler>(h => this.notes.Changed += h, h => this.notes.Changed -= h, (_, _) =>
        {
            this.Rebuild(NotchTab.Notes);
            this.ScheduleTick();
            // A recording keeps the panel open; once it's done, the panel goes back to closing on its own.
            if (!this.notes.IsRecording)
                this.ScheduleClose();
        });
        this.On<EventHandler>(h => this.capture.Changed += h, h => this.capture.Changed -= h, (_, _) =>
        {
            // The closed notch shows the countdown and the recording too, which this re-renders as they come and go.
            this.Rebuild(NotchTab.Capture);
            this.ScheduleTick();
        });
        this.On<EventHandler>(h => this.receiver.Changed += h, h => this.receiver.Changed -= h, (_, _) =>
        {
            this.Rebuild(NotchTab.AirPlay);
            this.ScheduleTick();
            // A code to type on a device: the notch opens on it, and stays while it's asked for.
            if (this.receiver.Code != null && this.mode != Mode.Panel)
                this.Open(NotchTab.AirPlay);
        });
        this.On<EventHandler<CaptureFile>>(h => this.capture.Captured += h, h => this.capture.Captured -= h, (_, _) =>
        {
            // The new capture, with what can be done with it, for a moment; hovering keeps it.
            if (this.mode == Mode.Panel)
                return;
            this.Open(NotchTab.Capture);
            this.ScheduleClose(TrackChangeHold);
        });
        this.On<EventHandler>(h => this.shell.ScreensChanged += h, h => this.shell.ScreensChanged -= h, (_, _) => this.OnScreensChanged());
        // Only the settings the Prompter tab draws with; the speed (say) changes nothing on screen.
        this.On<EventHandler<string>>(h => this.settings.Changed += h, h => this.settings.Changed -= h, (_, key) =>
        {
            if (key is nameof(AppSettings.TeleprompterScript) or nameof(AppSettings.TeleprompterFontSize) or nameof(AppSettings.TeleprompterWidth) or nameof(AppSettings.TeleprompterHeight) or nameof(AppSettings.TeleprompterFollowVoice))
                this.Rebuild(NotchTab.Prompter);
            else if (key is nameof(AppSettings.CalculatorGroupDigits) or nameof(AppSettings.CalculatorShowTape))
                this.Rebuild(NotchTab.Calculator);
            else if (key is nameof(AppSettings.AwakeKeepDisplayOn))
                this.Rebuild(NotchTab.Awake);
            // The sliders along the bottom: the controls are built again, with whichever are on.
            else if (key is nameof(AppSettings.ShowVolumeSlider) or nameof(AppSettings.ShowBrightnessSlider))
            {
                this.controlsShowPlay = null;
                if (this.mode == Mode.Panel)
                    _ = this.RenderAsync();
            }
            // A new colour repaints whatever is showing. An open panel is built again whole: its pieces
            // (the neck, the curves either side, the card) each take the colour when they're made.
            else if (key is nameof(AppSettings.ClosedNotchFill) or nameof(AppSettings.OpenNotchFill))
            {
                Ui.ClosedFill = this.settings.ClosedNotchFill;
                Ui.OpenFill = this.settings.OpenNotchFill;
                this.reseat = this.mode == Mode.Panel;
                _ = this.RenderAsync();
            }
            // The strip changes.
            else if (key is nameof(AppSettings.StripTabs) or nameof(AppSettings.TabStripAtBottom) && this.mode == Mode.Panel)
                _ = this.RenderAsync();
            else if (key is nameof(AppSettings.NotchPositionLocked))
                this.UpdateDraggable();
            else if (key is nameof(AppSettings.NotchPositions) && !this.notch.IsDragging)
                this.notch.HorizontalPosition = this.settings.NotchPosition(this.DisplayId);
            else if (key is nameof(AppSettings.NotchLeftWidth) or nameof(AppSettings.NotchRightWidth) or nameof(AppSettings.NotchWidthsLocked) or nameof(AppSettings.NotchExtraHeight) or nameof(AppSettings.StandInCameraHeight) or nameof(AppSettings.StandInMinWidth))
                this.PreviewSize();
            // The panel picks the change up on closing.
            else if (key is nameof(AppSettings.PeekItems) or nameof(AppSettings.PeekMusicButtons) or nameof(AppSettings.ClickToOpen) or nameof(AppSettings.AwakeShowInPeek))
            {
                if (key is nameof(AppSettings.PeekItems))
                    this.RefreshPeekSources();
                if (this.mode == Mode.Peek)
                    _ = this.RenderAsync();
            }
        });

        this.ScheduleTick();

        this.notch.HorizontalPosition = this.settings.NotchPosition(this.DisplayId);
        this.UpdateDraggable();
        await this.notch.ShowAsync(this.BuildPeek(), this.ConfigurePeek);
        this.shownKey = this.Key();
    }

    /// <summary>A drag or drop over this notch's own window, not another display's notch or Settings.</summary>
    bool IsNotchWindow(Window? window) => window != null && window == this.notch.Window;

    /// <summary>Hears a shared service's event until disposed, when the handler is taken off again.</summary>
    void On<T>(Action<T> add, Action<T> remove, T handler) where T : Delegate
    {
        add(handler);
        this.unsubscribe.Add(() => remove(handler));
    }

    /// <summary>The display went, or the notch was turned off on it: lets go of the shared services and closes the window.</summary>
    public void Dispose()
    {
        if (this.disposed)
            return;
        this.disposed = true;

        foreach (var off in this.unsubscribe)
            off();
        this.unsubscribe.Clear();

        // Lapse every pending close, HUD, tick and size preview.
        this.hoverToken++;
        this.hudToken++;
        this.tickToken++;
        this.screensToken++;
        this.previewToken++;

        (this.live as IDisposable)?.Dispose();
        this.live = null;
        this.notch.Dispose();
    }

    /// <summary>
    /// A display was plugged in, removed or rescaled. The notch service only places its window (and reads
    /// the camera cut-out) when content changes, so the window would keep its old global frame - which,
    /// once the primary display changes, is somewhere in the middle of a screen. Re-render so the content
    /// and the service pick up the new cut-out, then show again to snap the window to its new spot.
    /// </summary>
    void OnScreensChanged()
    {
        var token = ++this.screensToken;
        this.dispatcher.DispatchDelayed(ScreensSettleDelay, async () =>
        {
            if (token != this.screensToken || this.disposed)
                return;

            this.shownKey = null;
            this.reseat = true;
            // A camera notch may have come or gone with the display: only a plain one can be moved.
            this.UpdateDraggable();
            await this.RenderAsync();
            if (!this.disposed)
                await this.notch.ShowAsync();
        });
    }

    /// <summary>
    /// A size slider moved. The peek is what it sizes, so it is re-rendered (and held out for a moment
    /// even when empty, or there would be nothing to watch). The panel picks the new size up on closing.
    /// </summary>
    void PreviewSize()
    {
        var token = ++this.previewToken;
        this.previewingSize = true;
        if (this.mode == Mode.Peek)
            _ = this.RenderAsync();

        this.dispatcher.DispatchDelayed(SizePreviewHold, () =>
        {
            if (token != this.previewToken)
                return;
            this.previewingSize = false;
            if (this.mode == Mode.Peek)
                _ = this.RenderAsync();
        });
    }

    /// <summary>
    /// The collapsed notch's height: exactly the camera's, plus whatever was asked for in Settings. With no
    /// camera notch (an external display), a menu bar's height.
    /// </summary>
    double PeekHeight => this.Cutout.Height + this.settings.NotchExtraHeight;

    /// <summary>
    /// The camera cut-out the notch is built around. A display without one (an external monitor) has no
    /// camera to leave room for, so the wings meet in the middle: no width, at the height Settings says.
    /// </summary>
    Size Cutout => this.notch.HardwareNotchSize is { Width: > 0, Height: > 0 } hardware
        ? hardware
        : new Size(0, this.settings.StandInCameraHeight);

    bool HasHardwareCutout => this.notch.HardwareNotchSize.Width > 0;

    /// <summary>
    /// The narrowest the collapsed notch may be. Around a real camera the black is the hardware itself, but
    /// on a plain screen the collapsed notch has to stay there to hover or click, so it is never narrower
    /// than Settings says - even empty, or with a stand-in camera of 0.
    /// </summary>
    double PeekMinWidth => this.HasHardwareCutout ? 0 : this.settings.StandInMinWidth;

    string SizeKey => $"{this.settings.NotchLeftWidth}|{this.settings.NotchRightWidth}|{this.settings.NotchWidthsLocked}|{this.settings.NotchExtraHeight}|{this.settings.StandInCameraHeight}|{this.settings.StandInMinWidth}";

    // ---------------------------------------------------------------------------------------------
    // Hover
    // ---------------------------------------------------------------------------------------------

    void OnPointer(bool over)
    {
        // Either way a pending close is called off; with click to open, coming back is all hovering does.
        var token = ++this.hoverToken;
        if (over)
        {
            if (this.OpensOnClick)
                return;

            this.dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(this.settings.HoverOpenDelay), () =>
            {
                if (token == this.hoverToken && this.notch.IsPointerOver && !this.notch.IsDragging && this.mode != Mode.Panel)
                    this.Open(this.tab);
            });
        }
        else
        {
            this.ScheduleClose();
        }
    }

    /// <summary>
    /// With click to open, a click on the peek (or a HUD) opens the panel on the last tab. Hovering opens it otherwise.
    /// </summary>
    /// <remarks>
    /// The surface's click can also hear a click on a music button or a part inside it, before or after that
    /// does, depending on the platform. So it waits a turn of the main loop for the button to speak up first.
    /// </remarks>
    void OnTapped()
    {
        if (!this.OpensOnClick || this.mode == Mode.Panel)
            return;

        this.dispatcher.Dispatch(() =>
        {
            var now = this.time.GetUtcNow();
            var pressed = now - this.musicButtonPressedAt < ButtonClickGuard || now - this.partPressedAt < ButtonClickGuard;
            if (!pressed && this.mode != Mode.Panel)
                this.Open(this.tab);
        });
    }

    void OnMusicButtonPressed() => this.musicButtonPressedAt = this.time.GetUtcNow();

    /// <summary>
    /// With click to open, a click on a part with a tab of its own opens that tab rather than the last one.
    /// With that tab turned off, a close cousin opens (Processes for the System readings), else the last tab.
    /// Hovering to open, the part is just part of the notch.
    /// </summary>
    void OnPartPressed(NotchTab tab)
    {
        // The red dot of a screen recording stops it (or calls off its countdown), however the notch opens.
        if (tab == NotchTab.Capture && this.capture.ShowsInPeek)
        {
            this.partPressedAt = this.time.GetUtcNow();
            _ = this.capture.StopAsync();
            return;
        }
        if (!this.OpensOnClick || this.mode == Mode.Panel)
            return;

        this.partPressedAt = this.time.GetUtcNow();
        // Settings can have every click open the last tab, whichever icon it landed on.
        if (!this.settings.PeekIconsOpenTheirTab)
        {
            this.Open(this.tab);
            return;
        }
        var usable = this.UsableTabs;
        NotchTab?[] wanted = [tab, Cousin(tab)];
        var open = wanted.OfType<NotchTab>().Where(t => usable.Any(u => u.Tab == t)).Cast<NotchTab?>().FirstOrDefault();
        this.Open(open ?? this.tab);
    }

    /// <summary>The tab nearest another, for a part whose own tab is turned off.</summary>
    static NotchTab? Cousin(NotchTab tab) => tab switch
    {
        NotchTab.Stats => NotchTab.Processes,
        NotchTab.Processes => NotchTab.Stats,
        _ => null
    };

    /// <summary>
    /// The notch can be dragged here: its position is unlocked in Settings and there's no camera to hug.
    /// </summary>
    bool Movable => !this.settings.NotchPositionLocked && !this.HasHardwareCutout;

    /// <summary>
    /// Opens on a click rather than a hover: asked for in Settings, or while it can be moved, so resting on
    /// it to grab it doesn't open it first.
    /// </summary>
    bool OpensOnClick => this.settings.ClickToOpen || this.Movable;

    /// <summary>The closed notch (or a HUD) can be dragged; the open panel can't, its contents take the mouse.</summary>
    void UpdateDraggable() => this.notch.IsDraggable = this.Movable && this.mode != Mode.Panel;

    /// <summary>The music buttons the closed notch shows: none unless it opens on a click.</summary>
    IReadOnlySet<PeekMusicButton> PeekButtons => this.settings.ClickToOpen
        ? PeekMusicButtonInfo.Shown(this.settings.PeekMusicButtons)
        : new HashSet<PeekMusicButton>();

    /// <summary>The closed notch shows a cup: keeping awake, and Settings hasn't turned it off.</summary>
    bool PeekAwake => this.awake.IsActive && this.settings.AwakeShowInPeek;

    void ScheduleClose(TimeSpan? delay = null)
    {
        var token = ++this.hoverToken;
        this.dispatcher.DispatchDelayed(delay ?? HoverCloseDelay, () =>
        {
            if (token == this.hoverToken && !this.notch.IsPointerOver && !this.IsPinned && this.mode == Mode.Panel)
                this.Show(Mode.Peek);
        });
    }

    // ---------------------------------------------------------------------------------------------
    // Modes
    // ---------------------------------------------------------------------------------------------

    void TogglePin()
    {
        this.pinnedByUser = !this.pinnedByUser;
        _ = this.RenderAsync();
        if (!this.pinnedByUser)
            this.ScheduleClose();
    }

    /// <summary>
    /// Folds the panel back to the peek, pinned or not, for a window that opens where it was (Settings).
    /// Hovering opens it again as usual.
    /// </summary>
    public void FoldAway()
    {
        this.pinnedByUser = false;
        if (this.mode == Mode.Panel)
            this.Show(Mode.Peek);
    }

    /// <summary>Opens the panel on a tab and keeps it open until unpinned.</summary>
    public void OpenPinned(NotchTab tab)
    {
        this.pinnedByUser = true;
        this.Open(tab);
    }

    void Open(NotchTab tab)
    {
        // The tab was turned off, or the platform lost it (a camera unplugged), since it was last open. Any
        // other tab opens, on the strip or not: one that isn't shows at the end of the strip while it's open.
        var usable = this.UsableTabs;
        if (tab != NotchTab.AllTabs && usable.All(t => t.Tab != tab))
            tab = (this.StripTabs.FirstOrDefault() ?? usable[0]).Tab;
        this.tab = tab;
        this.tabBeforePop = null;
        // The launcher is a way to a tab, not one to come back to.
        if (tab != NotchTab.AllTabs)
            this.settings.LastTab = tab.ToString();
        if (tab == NotchTab.Weather)
            _ = this.weather.RefreshAsync();
        // Like the calendar, coming back starts on today's scores.
        // The stories are fetched when the tab opens (each feed only once it's ten minutes old).
        if (tab == NotchTab.News)
            _ = this.news.RefreshAsync();
        if (tab == NotchTab.Rss)
            _ = this.rss.RefreshAsync();
        if (tab == NotchTab.Social)
            _ = this.social.RefreshAsync();
        if (tab == NotchTab.Code)
            _ = this.code.RefreshAsync();
        if (tab == NotchTab.Stocks)
            _ = this.stocks.RefreshAsync();
        // Back to the list, off any search; the contacts are read the first time, and again once changed.
        if (tab == NotchTab.Contacts)
        {
            this.contacts.Reset();
            _ = this.contacts.LoadAsync();
        }
        if (tab == NotchTab.Sports)
        {
            this.sports.Reset();
            _ = this.sports.RefreshAsync();
        }
        // Coming back to the calendar starts on today, not whatever day was last picked.
        if (tab == NotchTab.Calendar && this.calendar.SelectedDate != null)
            _ = this.calendar.SelectAsync(null);
        // The position is carried forward between readings; opening the player is the moment to take one.
        if (tab == NotchTab.Media)
            this.media.Refresh();
        this.Show(Mode.Panel);
    }

    void ShowHud(HudKind kind)
    {
        if (this.mode == Mode.Panel)
        {
            // The panel has the sliders under every tab already; just keep them current. Only the bar:
            // ticking the whole panel would also take an extra, off-schedule reading on the Stats tab.
            (this.live as PanelView)?.Controls.Tick();
            return;
        }

        if (kind == HudKind.Volume && !this.settings.ShowVolumeHud)
            return;
        if (kind == HudKind.Brightness && !this.settings.ShowBrightnessHud)
            return;

        var token = ++this.hudToken;
        if (this.mode == Mode.Hud && this.live is HudView hud)
        {
            // A held key: update in place, and push the dismissal back.
            hud.Show(kind);
            this.hudKind = kind;
        }
        else
        {
            this.hudKind = kind;
            this.Show(Mode.Hud);
        }

        this.dispatcher.DispatchDelayed(HudDuration, () =>
        {
            if (token == this.hudToken && this.mode == Mode.Hud)
                this.Show(Mode.Peek);
        });
    }

    /// <summary>
    /// A new song (not a play/pause, and not the first one seen at launch) opens Now Playing for a few
    /// seconds, if the panel isn't already open. Hovering keeps it, like a finished countdown.
    /// </summary>
    void PopOpenOnNewTrack()
    {
        var now = this.media.Current;
        var previous = this.lastTrackKey;
        this.lastTrackKey = now?.TrackKey ?? previous;
        if (now is not { IsPlaying: true } || previous == null || now.TrackKey == previous)
            return;
        if (!this.settings.ShowTrackChanges || this.mode == Mode.Panel)
            return;
        // Skipped from the closed notch's own buttons: the point of those is not opening it.
        if (this.time.GetUtcNow() - this.musicButtonPressedAt < ButtonTrackChangeGuard)
            return;

        var before = this.tab;
        this.Open(NotchTab.Media);
        this.tabBeforePop = before;
        this.settings.LastTab = before.ToString();
        this.ScheduleClose(TrackChangeHold);
    }

    void Show(Mode next)
    {
        // A song-change pop-open folding away hands the user's own tab back.
        if (next != Mode.Panel && this.tabBeforePop is { } restore)
        {
            this.tab = restore;
            this.tabBeforePop = null;
        }
        this.mode = next;
        this.UpdateDraggable();
        _ = this.RenderAsync();
        this.ScheduleTick();
        this.PollSports();
    }

    /// <summary>
    /// Something behind <paramref name="tab"/> changed structurally. The peek shows a little of every tab,
    /// so it is always re-rendered (and skipped if it would come out the same); the panel only when it is
    /// showing that tab. A HUD is left alone - it goes back to the peek on its own.
    /// </summary>
    void Rebuild(NotchTab tab)
    {
        if (this.mode == Mode.Peek || (this.mode == Mode.Panel && this.tab == tab))
            _ = this.RenderAsync();
        else
            this.RefreshNeck();
    }

    /// <summary>The open panel hangs from the closed notch, so it follows what that would show now.</summary>
    void RefreshNeck()
    {
        if (this.mode == Mode.Panel && this.live is PanelView panel && this.PeekKey != this.neckKey)
            panel.Neck = this.BuildNeck();
    }

    string Key() => this.mode switch
    {
        Mode.Peek => $"peek|{this.previewingSize}|{this.PeekKey}|{Ui.ClosedFill.Serialize()}",
        Mode.Hud => $"hud|{this.SizeKey}|{Ui.ClosedFill.Serialize()}",
        // Panels are rebuilt on every structural change, and those are rare.
        _ => $"panel|{this.tab}|{Guid.NewGuid()}"
    };

    /// <summary>Everything the closed notch is built from.</summary>
    string PeekKey => $"{this.SizeKey}|{String.Join(',', this.settings.PeekItems)}|{String.Join(',', this.PeekButtons.Order())}|{this.PeekAwake}|{this.media.Current?.TrackKey}|{this.media.Current?.IsPlaying}|{this.media.Artwork?.Length}|{this.countdown.IsActive}|{this.countdown.IsPaused}|{this.calendar.StartingWithin(TimeSpan.FromMinutes(15))?.Title}|{this.weather.Selected?.Temperature:0}|{this.weather.Selected?.Code}|{this.sports.PeekKey}|{this.PeekStatus(PeekItemInfo.Shown(this.settings.PeekItems)).Key}";

    /// <summary>
    /// Renders the current state. One render at a time: asking during one queues another, which renders
    /// whatever is current when it runs. Overlapping renders could land out of order, leaving the notch on
    /// older content than <see cref="live"/> and <see cref="shownKey"/> describe.
    /// </summary>
    async Task RenderAsync()
    {
        if (this.disposed)
            return;
        if (this.rendering)
        {
            this.renderQueued = true;
            return;
        }

        this.rendering = true;
        try
        {
            do
            {
                this.renderQueued = false;
                await this.RenderOnceAsync();
            }
            while (this.renderQueued && !this.disposed);
        }
        finally
        {
            this.rendering = false;
        }
    }

    async Task RenderOnceAsync()
    {
        var key = this.Key();
        if (key == this.shownKey)
            return;
        this.shownKey = key;

        // What's on screen now is about to be replaced. Something that holds on to more than views (the
        // mirror's camera, a level meter's subscription) lets go first: once the content is swapped its
        // handlers are out of reach, and the camera would keep running behind the new tab.
        (this.live as IDisposable)?.Dispose();

        switch (this.mode)
        {
            case Mode.Peek:
                var peek = this.BuildPeek();
                this.live = peek;
                // Readings coming or going change how often the clock ticks.
                this.ScheduleTick();
                await this.notch.SetContentAsync(peek, this.ConfigurePeek);
                this.TrimMorph(peek);
                break;

            case Mode.Hud:
                var cutout = this.Cutout;
                var hud = new HudView(this.hudKind, cutout.Width, this.settings.NotchLeftWidth, this.settings.NotchRightWidth, this.settings.NotchWidthsLocked, this.PeekMinWidth, this.PeekHeight, this.controls);
                this.live = hud;
                await this.notch.SetContentAsync(hud, this.ConfigurePeek);
                this.TrimMorph(hud);
                break;

            default:
                var body = this.BuildBody();
                // Already open: switch in place (see PanelView.Show) - unless the display changed, when the
                // notch has to be built again around the new camera.
                if (this.live is PanelView open && !this.reseat)
                {
                    this.ShowIn(open, body);
                }
                else
                {
                    var panel = new PanelView(this.BuildNeck(), this.Open, this.ToggleStrip, this.TogglePin, () => this.OpenSettings?.Invoke(),
                        new PanelResizing(this.TallestPanel, this.OnResizeStarted, this.OnResized, this.OnResizeReset));
                    // A handle being dragged went with the old panel, which won't say when the drag ends.
                    this.resizing = false;
                    this.controlsShowPlay = null;
                    this.ShowIn(panel, body);
                    this.live = panel;
                    await this.notch.SetContentAsync(panel, this.ConfigurePanel);
                }
                this.reseat = false;
                // A fresh teleprompter starts at the top; take it back to where the script is, once it's laid out.
                if (body is PrompterTab prompterTab)
                    WhenLoaded(prompterTab, prompterTab.Scroll);
                break;
        }
    }

    PeekView? BuildPeek()
    {
        var cutout = this.Cutout;
        // An empty peek vanishes into a real camera notch; the stand-in has to stay drawn.
        var keepEmpty = this.previewingSize || !this.HasHardwareCutout;
        var items = PeekItemInfo.Shown(this.settings.PeekItems);
        return PeekView.Create(cutout.Width, this.settings.NotchLeftWidth, this.settings.NotchRightWidth, this.settings.NotchWidthsLocked, this.PeekMinWidth, this.PeekHeight, keepEmpty, items, this.PeekButtons, this.OnMusicButtonPressed, this.OnPartPressed, this.PeekAwake, this.PeekStatus(items), this.media, this.countdown, this.calendar, this.weather, this.sports, this.stats, this.time);
    }

    /// <summary>The rest of what the closed notch shows, read from the services for the items turned on.</summary>
    PeekStatus PeekStatus(IReadOnlySet<PeekItem> items)
    {
        int? deckRemote = this.remote.IsOn ? this.remote.ConnectedCount : null;
        var (download, downloadState, openDownload) = this.PeekDownload();
        if (items.Count == 0)
            return deckRemote == null && download == null && !this.receiver.ShowsInPeek ? Views.PeekStatus.None : new PeekStatus(DeckRemote: deckRemote, ModelDownload: download, ModelDownloadState: downloadState, OpenModelDownload: openDownload, AirPlay: this.PeekAirPlay(), AirPlayShape: this.PeekAirPlayShape);

        var (build, going) = items.Contains(PeekItem.Builds) ? this.code.BuildSummary : (null, 0);
        var shareGlance = items.Contains(PeekItem.Share) ? this.share.Glance : null;
        var symbol = this.stocks.Symbols.FirstOrDefault();
        return new PeekStatus(
            Recording: items.Contains(PeekItem.VoiceRecording) && this.notes.IsRecording ? () => this.notes.Elapsed : null,
            ScreenRecording: items.Contains(PeekItem.ScreenRecording) && this.capture.ShowsInPeek ? () => this.capture.PeekText : null,
            AirPlay: this.PeekAirPlay(),
            AirPlayShape: this.PeekAirPlayShape,
            Prompting: items.Contains(PeekItem.Teleprompter) && (this.prompter.IsRunning || this.prompter.IsListening),
            Build: build,
            BuildsGoing: going,
            Unread: items.Contains(PeekItem.Inbox) ? this.code.UnreadCount : 0,
            Tasks: items.Contains(PeekItem.Tasks) ? this.tasks.Remaining : 0,
            TrayFiles: items.Contains(PeekItem.Tray) ? this.tray.Files.Count : 0,
            Stock: items.Contains(PeekItem.Stock) && symbol != null ? this.stocks.Get(symbol) : null,
            Muted: items.Contains(PeekItem.Mute) && this.controls.IsMuted,
            Battery: items.Contains(PeekItem.Battery) ? this.ReadBattery() : null,
            DeckRemote: deckRemote,
            Share: shareGlance != null ? () => this.share.Glance : null,
            ShareShape: shareGlance is { } glance ? $"{glance.People}|{PeekView.ShareLook(glance).Symbol}" : null,
            ModelDownload: download,
            ModelDownloadState: downloadState,
            OpenModelDownload: openDownload
        );
    }

    /// <summary>
    /// The receiver in the closed notch, like a Live Activity (whatever's turned on): the code a device is asking
    /// for, or a device's recording and its length. Null when there's neither.
    /// </summary>
    Func<string>? PeekAirPlay()
    {
        if (this.receiver.Code is { } code)
            return () => this.receiver.Code ?? code;
        if (this.receiver.Devices.FirstOrDefault(d => d.IsRecording) is { } recording)
            return () => $"{recording.Name} · {(recording.RecordingElapsed.TotalHours >= 1 ? recording.RecordingElapsed.ToString(@"h\:mm\:ss") : recording.RecordingElapsed.ToString(@"m\:ss"))}";
        return null;
    }

    /// <summary>Which receiver badge shows ("code", "recording" or none): a change rebuilds the closed notch.</summary>
    string? PeekAirPlayShape => this.receiver.Code != null ? "code" : this.receiver.Devices.Any(d => d.IsRecording) ? "recording" : null;

    BatteryReading? ReadBattery()
    {
        if (this.battery == null)
            return null;
        var now = this.time.GetUtcNow();
        if (now - this.lastBattery.At >= BatteryReadEvery)
            this.lastBattery = (this.battery.Read(), now);
        return this.lastBattery.Reading;
    }

    /// <summary>
    /// Wings of uneven width just went in: the old content, collapsing with the window, should close onto
    /// their outline rather than the window's even one (see <see cref="IPlatformShell.TrimMorphToWings"/>).
    /// </summary>
    void TrimMorph(IWinged? content)
    {
        if (content?.Wings is { } wings && (wings.LeftInset > 0 || wings.RightInset > 0))
            this.shell.TrimMorphToWings(this.notch.Window, wings, this.PeekHeight, PeekView.CornerRadius);
    }

    /// <summary>
    /// Puts the current tab into a panel. The controls are only built again when the play button comes or
    /// goes (the Media tab has its own) or a slider is turned on or off, so a tab switch leaves their
    /// sliders alone.
    /// </summary>
    void ShowIn(PanelView panel, View body)
    {
        var showPlay = this.tab != NotchTab.Media;
        var controls = showPlay != this.controlsShowPlay ? new ControlsBar(this.media, this.controls, showPlay, this.settings.ShowVolumeSlider, this.settings.ShowBrightnessSlider) : null;
        this.controlsShowPlay = showPlay;
        var width = this.tab == NotchTab.Prompter ? this.prompter.Width : Ui.PanelWidth;
        var strip = this.StripTabs;
        // Opened from All tabs and not a favourite: it joins the end of the strip while it's showing.
        var visiting = this.tab != NotchTab.AllTabs && strip.All(t => t.Tab != this.tab) ? this.UsableTabs.FirstOrDefault(t => t.Tab == this.tab) : null;
        panel.Show(this.tab, strip, visiting, body, controls, width, this.PanelHeight, this.pinnedByUser, this.settings.TabStripAtBottom);
    }

    // ---------------------------------------------------------------------------------------------
    // Panel height
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// The panel's height below the neck on this display, or null to fit each tab: one height for every
    /// tab, so the strip stays put as tabs change. Not the Teleprompter's, which is sized in Settings and
    /// grows the panel for itself, as it does sideways. Never taller than the display has room for now.
    /// </summary>
    double? PanelHeight => this.tab == NotchTab.Prompter
        ? null
        : this.settings.PanelHeight(this.DisplayId) is { } height ? Math.Min(height, this.TallestPanel()) : null;

    /// <summary>
    /// The tallest the panel can be below its neck: the notch window's own limit, or the display's height
    /// down to the Dock or a bottom taskbar when that's less, with a little room left above it.
    /// </summary>
    double TallestPanel()
    {
        var room = this.shell.RoomBelowTop(this.notch.Window) is { } below ? below - 8 : Double.PositiveInfinity;
        return Math.Max(AppSettings.MinPanelHeight, Math.Min(NotchoHosting.MaxNotchHeight, room) - this.PeekHeight);
    }

    /// <summary>A pending close is called off; <see cref="IsPinned"/> holds the panel open until the drag ends.</summary>
    void OnResizeStarted()
    {
        this.resizing = true;
        ++this.hoverToken;
    }

    /// <summary>
    /// Remembers the height for this display, or on the Teleprompter changes its own height by as much (which
    /// builds it again, at that size). The pointer may have been let go of outside the panel: then it closes
    /// as it would have.
    /// </summary>
    void OnResized(double from, double to)
    {
        this.resizing = false;
        if (this.tab == NotchTab.Prompter)
            this.settings.TeleprompterHeight = this.prompter.Height + (to - from);
        else
            this.settings.SetPanelHeight(this.DisplayId, to);

        if (!this.notch.IsPointerOver)
            this.ScheduleClose();
    }

    /// <summary>Back to fitting each tab on this display.</summary>
    void OnResizeReset()
    {
        this.settings.SetPanelHeight(this.DisplayId, null);
        if (this.mode == Mode.Panel)
            _ = this.RenderAsync();
    }

    static void WhenLoaded(View view, Action action)
    {
        if (view.IsLoaded)
        {
            view.Dispatcher.Dispatch(action);
            return;
        }

        void OnLoaded(object? sender, EventArgs e)
        {
            view.Loaded -= OnLoaded;
            view.Dispatcher.Dispatch(action);
        }
        view.Loaded += OnLoaded;
    }

    View BuildBody() => this.tabs.Build(this.tab, new TabHost(() => this.OpenSettings?.Invoke(), () => _ = this.RenderAsync(), this.FoldAway, this.drag)
    {
        Usable = this.UsableTabs,
        OpenTab = this.Open,
        ToggleStrip = this.ToggleStrip
    });

    /// <summary>
    /// What the open panel hangs from: the closed notch as it is, so opening never widens what's in the
    /// menu bar, squared off at the bottom where the panel carries on. With nothing to peek at, just the camera.
    /// </summary>
    View BuildNeck()
    {
        this.neckKey = this.PeekKey;
        if (this.BuildPeek() is { } peek)
        {
            peek.JoinPanel();
            return peek;
        }

        var camera = new Border { StrokeThickness = 0, WidthRequest = Math.Max(this.Cutout.Width, 8), HeightRequest = this.PeekHeight };
        Ui.Paint(camera, Ui.OpenFill.TopOnly());
        return camera;
    }

    TrayTab? LiveTray => (this.live as PanelView)?.Body as TrayTab;

    /// <summary>A drag that left without dropping: back to the plain tray.</summary>
    void EndDrag()
    {
        if (this.drag == null)
            return;
        this.drag = null;
        this.Rebuild(NotchTab.Tray);
    }

    /// <summary>
    /// Wings beside the camera, at the camera's own height (or more, if asked for). No padding at all: the
    /// wings keep their own distance from the edge, so a wing sized to 0 is flush with the camera. And no
    /// surface: the window can only grow evenly from the camera, so the peek draws its own black, over
    /// just the wings asked for (see <see cref="PeekView"/>).
    /// </summary>
    void ConfigurePeek(NotchView view)
    {
        view.ContentPadding = new Thickness(0);
        view.SurfaceColor = Colors.Transparent;
        view.MinNotchHeight = this.PeekHeight;
        view.CornerRadius = 12;
    }

    /// <summary>
    /// The panel draws its own black (see <see cref="PanelView"/>), so either side of the neck it hangs
    /// from, over the menu bar, the window is see-through.
    /// </summary>
    void ConfigurePanel(NotchView view)
    {
        view.ContentPadding = new Thickness(0);
        view.SurfaceColor = Colors.Transparent;
        view.CornerRadius = 22;
    }

    // ---------------------------------------------------------------------------------------------
    // Clock
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Something on screen counts seconds: a running countdown (the peek and the Timer tab show it), a timed
    /// keep-awake session on its tab, the
    /// player's position, the Stats and Processes tabs' sampling or readings in the peek, or a screen recording's length on
    /// the Capture tab. Everything else changes by the minute at most.
    /// </summary>
    bool NeedsSeconds =>
        this.countdown.IsRunning ||
        (this.mode == Mode.Peek && this.live is PeekView { TicksEverySecond: true }) ||
        (this.mode == Mode.Panel && this.live is PanelView { Neck: PeekView { TicksEverySecond: true } }) ||
        (this.mode == Mode.Panel && this.tab switch
        {
            NotchTab.Media => this.media.Current?.IsPlaying == true,
            NotchTab.Stats => true,
            NotchTab.Processes => true,
            // A recording's length, or the countdown before a capture.
            NotchTab.Capture => this.capture.IsBusy,
            NotchTab.Notes => this.notes.IsRecording,
            NotchTab.Awake => this.awake.IsActive && !this.awake.IsIndefinite,
            // Keys show a timer's countdown and a track's position; the pairing code counts down.
            NotchTab.Deck => true,
            // Transfers' progress, speed and time left.
            NotchTab.Share => true,
            // A new resolution's countdown to going back, and the built-in panel's brightness following the keys.
            NotchTab.Display => true,
            // A device's recording length.
            NotchTab.AirPlay => this.receiver.Devices.Any(d => d.IsRecording),
            _ => false
        });

    /// <summary>
    /// The notch's clock. Instead of a timer firing every second for ever, the next tick is set for when
    /// it is needed: the next second while something counts seconds, else the next minute. A resting
    /// notch wakes the app once a minute. Re-scheduled whenever what is on screen changes.
    /// </summary>
    /// <summary>A request on the share: the closed notch is drawn again if what it shows for the share changed.</summary>
    void OnShareActivity()
    {
        if (this.disposed || !this.settings.PeekItems.Contains(nameof(PeekItem.Share)))
            return;
        if (this.mode == Mode.Peek && this.Key() != this.shownKey)
            _ = this.RenderAsync();
        this.RefreshNeck();
        this.ScheduleTick();
    }

    /// <summary>A model download started, moved on a step (paused, verifying) or ended: the closed notch shows it as it is now.</summary>
    void OnModelDownload()
    {
        if (this.disposed)
            return;
        if (this.mode == Mode.Peek && this.Key() != this.shownKey)
            _ = this.RenderAsync();
        this.RefreshNeck();
        this.ScheduleTick();
    }

    /// <summary>
    /// The Whisper download the closed notch shows, while one is under way, and clicking it: Settings at Speech to
    /// Text. Taken as a part's click, so the notch doesn't also open on it.
    /// </summary>
    (Func<ModelDownload?>? Download, ModelDownloadState? State, Action? Open) PeekDownload()
    {
        if (this.speechModels.Current is not { IsInFlight: true } download)
            return (null, null, null);
        return (() => this.speechModels.Current is { IsInFlight: true } now ? now : null, download.State, () =>
        {
            this.partPressedAt = this.time.GetUtcNow();
            SpeechNote.OpenSettings?.Invoke();
        });
    }

    void ScheduleTick()
    {
        var token = ++this.tickToken;
        var now = this.time.GetUtcNow();
        // On the boundary, so a clock steps with the system's rather than up to a second behind it.
        var delay = this.NeedsSeconds
            ? TimeSpan.FromMilliseconds(1000 - now.Millisecond)
            : NextMinute(now) - now;

        this.dispatcher.DispatchDelayed(delay, () =>
        {
            if (token != this.tickToken || this.disposed)
                return;
            this.OnTick();
            this.ScheduleTick();
        });
    }

    void OnTick()
    {
        // The calendar, the forecast and the tasks are refreshed once for every notch (see Notches).
        // Stories, while their tab shows: each feed is fetched again once it's ten minutes old.
        if (this.mode == Mode.Panel && this.tab == NotchTab.News)
            _ = this.news.RefreshAsync();
        if (this.mode == Mode.Panel && this.tab == NotchTab.Rss)
            _ = this.rss.RefreshAsync();
        // Posts, issues, builds and prices the same way, each service deciding what's stale.
        if (this.mode == Mode.Panel && this.tab is NotchTab.Social or NotchTab.Code or NotchTab.Stocks)
            this.tabs.Refresh(this.tab);

        this.RefreshPeekSources();

        // Scores refresh themselves when stale; only asked while they show, or a game is picked for the
        // closed notch. Every 20 seconds while one is on (see PollSports); the minute is plenty otherwise.
        if (this.SportsShowing || this.sports.PinnedKey != null)
            _ = this.sports.RefreshAsync();

        this.live?.Tick();

        // The peek re-renders when what it would show has changed - a meeting coming within 15 minutes.
        if (this.mode == Mode.Peek && this.Key() != this.shownKey)
            _ = this.RenderAsync();
        this.RefreshNeck();
    }

    bool SportsShowing => this.mode == Mode.Panel && this.tab == NotchTab.Sports;

    /// <summary>
    /// Notifications, CI runs and the first stock for the closed notch, whatever tab is open, while their
    /// items are on. The services decide what's stale, so asking every minute fetches no more than they allow.
    /// </summary>
    void RefreshPeekSources()
    {
        var items = PeekItemInfo.Shown(this.settings.PeekItems);
        if (items.Contains(PeekItem.Inbox) || items.Contains(PeekItem.Builds))
            _ = this.code.RefreshForPeekAsync(items.Contains(PeekItem.Inbox), items.Contains(PeekItem.Builds));
        if (items.Contains(PeekItem.Stock) && !(this.mode == Mode.Panel && this.tab == NotchTab.Stocks))
            _ = this.stocks.RefreshAsync();
    }

    /// <summary>
    /// Every 20 seconds while a game is on - the one picked for the closed notch, or one on the Sports tab
    /// while it's open - the scores are fetched again. One loop at a time; it ends itself once nothing is on,
    /// and starts again when the scores, the tab or the mode change.
    /// </summary>
    void PollSports()
    {
        if (this.sportsPolling || !this.sports.NeedsPolling(this.SportsShowing))
            return;

        this.sportsPolling = true;
        this.dispatcher.DispatchDelayed(SportsPollEvery, () =>
        {
            this.sportsPolling = false;
            if (!this.sports.NeedsPolling(this.SportsShowing))
                return;
            _ = this.sports.RefreshAsync();
            this.PollSports();
        });
    }

    static DateTimeOffset NextMinute(DateTimeOffset now)
        => new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0, now.Offset).AddMinutes(1);
}

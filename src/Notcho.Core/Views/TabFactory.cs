using Notcho.Tray;
using Notcho.Chips;
using Shiny;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Services.Deck;

namespace Notcho.Views;

/// <summary>
/// What a tab needs from wherever it's shown - the notch's panel, or a desktop widget - beyond the
/// services it reads.
/// </summary>
/// <param name="OpenSettings">Opens Settings, from a tab's "Add ... in Settings".</param>
/// <param name="Rebuild">Builds the tab again (the Calendar tab, on a new day picked).</param>
/// <param name="FoldAway">Folds the notch's panel away (the Capture tab, before a capture); nothing on the desktop.</param>
/// <param name="Drag">Files are being dragged over the notch: the tray offers its other targets.</param>
public sealed record TabHost(Action OpenSettings, Action Rebuild, Action FoldAway, TrayDrag? Drag = null)
{
    /// <summary>Every tab that can be opened, for All tabs.</summary>
    public IReadOnlyList<NotchTabInfo> Usable { get; init; } = [];

    /// <summary>Opens a tab (All tabs' tiles).</summary>
    public Action<NotchTab> OpenTab { get; init; } = _ => { };

    /// <summary>Puts a tab on the strip or takes it off (All tabs' stars).</summary>
    public Action<NotchTab> ToggleStrip { get; init; } = _ => { };
}

/// <summary>
/// Builds a tab's body, says when it should be built again, and refreshes what it shows from the network:
/// shared by the notch's panel and the desktop widgets (see <see cref="DesktopWidgets"/>).
/// </summary>
[Singleton]
public sealed class TabFactory
{
    readonly AppSettings settings;
    readonly INowPlayingService media;
    readonly SystemStatsService stats;
    readonly ProcessListService processes;
    readonly CalendarService calendar;
    readonly ChipRegistry chips;
    readonly KeepAwakeService awake;
    readonly PresentationService presentation;
    readonly FileTrayService tray;
    readonly DropService drop;
    readonly TeleprompterService prompter;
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
    readonly MetadataEntry metadataEntry;
    readonly UnitsService units;
    readonly PasswordService passwords;
    readonly ShareService share;
    readonly TranslationService translation;
    readonly TranslationEntry translationEntry;
    readonly PostService post;
    readonly PostEntry postEntry;
    readonly DisplayService display;
    readonly VirtualDisplayService virtualDisplays;
    readonly DeckService deck;
    readonly DeckRemote remote;
    readonly ICameraControls? cameraControls;
    readonly CaptureService capture;
    readonly IPlatformShell shell;
    readonly TimeProvider time;
    readonly AirPlayService receiver;
    /// <summary>For each tab's strings: its generated FooLocalized, in the language Notcho is shown in.</summary>
    readonly IServiceProvider services;

    public TabFactory(
        AppSettings settings,
        INowPlayingService media,
        SystemStatsService stats,
        ProcessListService processes,
        CalendarService calendar,
        ChipRegistry chips,
        KeepAwakeService awake,
        PresentationService presentation,
        FileTrayService tray,
        DropService drop,
        TeleprompterService prompter,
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
        MetadataEntry metadataEntry,
        UnitsService units,
        PasswordService passwords,
        ShareService share,
        TranslationService translation,
        TranslationEntry translationEntry,
        PostService post,
        PostEntry postEntry,
        DisplayService display,
        VirtualDisplayService virtualDisplays,
        DeckService deck,
        DeckRemote remote,
        IEnumerable<ICameraControls> cameraControls,
        CaptureService capture,
        IPlatformShell shell,
        TimeProvider time,
        AirPlayService receiver,
        IServiceProvider services)
    {
        this.receiver = receiver;
        this.services = services;
        this.settings = settings;
        this.media = media;
        this.stats = stats;
        this.processes = processes;
        this.calendar = calendar;
        this.chips = chips;
        this.awake = awake;
        this.presentation = presentation;
        this.tray = tray;
        this.drop = drop;
        this.prompter = prompter;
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
        this.metadataEntry = metadataEntry;
        this.units = units;
        this.passwords = passwords;
        this.share = share;
        this.translation = translation;
        this.translationEntry = translationEntry;
        this.post = post;
        this.postEntry = postEntry;
        this.display = display;
        this.virtualDisplays = virtualDisplays;
        this.deck = deck;
        this.remote = remote;
        this.cameraControls = cameraControls.FirstOrDefault();
        this.capture = capture;
        this.shell = shell;
        this.time = time;
    }

    /// <summary>
    /// The tabs that can be desktop widgets. Not the ones tied to the notch itself: the tray (files are
    /// dropped on the notch), capture (it folds the notch away first), the mirror (the camera behind the
    /// notch) and the teleprompter (read beside the camera).
    /// </summary>
    public static bool CanBeWidget(NotchTab tab) => tab is not (NotchTab.Tray or NotchTab.Converter or NotchTab.Capture or NotchTab.Mirror or NotchTab.Prompter or NotchTab.Deck or NotchTab.AirPlay);

    /// <summary>The chip tab standing for <paramref name="tab"/> while the enum and chips live side by side (SPIKE).</summary>
    TabRegistration? Chip(NotchTab tab) => this.chips.Tab(tab.ToString().ToLowerInvariant());

    public View Build(NotchTab tab, TabHost host)
        => this.Chip(tab) is { } chip
            ? chip.Build(this.services, new ChipTabHost(host.OpenSettings, host.Rebuild, host.FoldAway))
            : this.BuildBuiltIn(tab, host);

    View BuildBuiltIn(NotchTab tab, TabHost host) => tab switch
    {
        NotchTab.Media => new MediaTab(this.media, this.L<MediaTabLocalized>()),
        NotchTab.Deck => new DeckTab(this.deck, this.remote, this.presentation, this.settings, host.OpenSettings, host.Rebuild, this.L<DeckTabLocalized>())
,
        NotchTab.Sports => new SportsTab(this.sports, host.OpenSettings, this.L<SportsTabLocalized>()),
        NotchTab.News => new FeedTab(this.news, this.L<FeedTabLocalized>().News, "newspaper.fill", Ui.Red, this.L<FeedTabLocalized>().NewsEmpty, host.OpenSettings, this.time, this.L<FeedTabLocalized>()),
        NotchTab.Rss => new FeedTab(this.rss, this.L<FeedTabLocalized>().Rss, "dot.radiowaves.up.forward", Ui.Orange, this.L<FeedTabLocalized>().RssEmpty, host.OpenSettings, this.time, this.L<FeedTabLocalized>()),
        NotchTab.Social => new SocialTab(this.social, this.images, host.OpenSettings, this.time, this.L<SocialTabLocalized>()),
        NotchTab.Code => new CodeTab(this.code, this.images, host.OpenSettings, this.time, this.L<CodeTabLocalized>()),
        NotchTab.Stocks => new StocksTab(this.stocks, host.OpenSettings, this.L<StocksTabLocalized>()),
        NotchTab.Contacts => new ContactsTab(this.contacts, this.contactSearch.Show, this.L<ContactsTabLocalized>()),
        NotchTab.Tray => this.BuildTray(host.Drag),
        NotchTab.Stats => new StatsTab(this.stats, this.L<StatsTabLocalized>()),
        NotchTab.Processes => new ProcessesTab(this.processes, this.L<ProcessesTabLocalized>()),
        NotchTab.Calendar => new CalendarTab(this.calendar, this.time, this.shell, host.Rebuild, this.eventEntry.Show, this.L<CalendarTabLocalized>()),
        NotchTab.Awake => new KeepAwakeTab(this.awake, this.settings, this.presentation, this.L<KeepAwakeTabLocalized>()),
        NotchTab.Capture when this.capture.IsAvailable => new CaptureTab(this.capture, host.FoldAway, host.OpenTab, this.L<CaptureTabLocalized>()),
        NotchTab.Mirror => new MirrorTab(this.settings, this.tray, this.cameraControls, this.L<MirrorTabLocalized>()),
        NotchTab.Notes => new NotesTab(this.notes, this.tray, this.L<NotesTabLocalized>()),
        NotchTab.Tasks => new TasksTab(this.tasks, this.taskEntry.Show, this.L<TasksTabLocalized>()),
        NotchTab.Clipboard => new ClipboardTab(this.clipboard, this.time, this.L<ClipboardTabLocalized>()),
        NotchTab.Calculator => new CalculatorTab(this.calculator, this.settings, this.L<CalculatorTabLocalized>()),
        NotchTab.Units => new UnitsTab(this.units, this.L<UnitsTabLocalized>()),
        NotchTab.Passwords => new PasswordTab(this.passwords, this.L<PasswordTabLocalized>()),
        NotchTab.Share => new ShareTab(this.share, this.L<ShareTabLocalized>()),
        NotchTab.AllTabs => new AllTabsView(host.Usable, this.settings.StripTabs.Where(n => host.Usable.Any(t => t.Tab.ToString() == n)).ToList(), host.OpenTab, host.ToggleStrip, this.L<AllTabsViewLocalized>()),
        NotchTab.Converter => new ConverterTab(this.converter, this.tray, this.metadataEntry, this.L<ConverterTabLocalized>()),
        NotchTab.Translation => new TranslationTab(this.translation, this.translationEntry.Show, this.L<TranslationTabLocalized>())
,
        NotchTab.Post => new PostTab(this.post, this.postEntry.Show, host.OpenSettings, this.L<PostTabLocalized>()),
        NotchTab.AirPlay => new AirPlayTab(this.receiver, this.settings, host.OpenSettings, this.L<AirPlayTabLocalized>()),
        NotchTab.Display => new DisplayTab(this.display, this.virtualDisplays, this.L<DisplayTabLocalized>()),
        _ => new PrompterTab(this.prompter, this.presentation, host.OpenSettings, this.L<PrompterTabLocalized>())
    };

    /// <summary>A tab's strings (see <see cref="services"/>).</summary>
    T L<T>() where T : notnull => this.services.GetRequiredService<T>();

    TrayTab BuildTray(TrayDrag? drag)
    {
        this.tray.Prune();
        return new TrayTab(this.tray, this.drop, this.L<TrayTabLocalized>(), drag);
    }

    /// <summary>
    /// Calls <paramref name="changed"/> whenever what the tab shows changes, so it can be built again, until
    /// disposed. Tabs that sample by the second (System, Processes) tick in place instead.
    /// </summary>
    public IDisposable Watch(NotchTab tab, Action changed)
    {
        var watch = new Subscriptions();
        void On(Action<EventHandler> add, Action<EventHandler> remove)
        {
            EventHandler handler = (_, _) => changed();
            add(handler);
            watch.Add(() => remove(handler));
        }
        void OnSettings(params string[] keys)
        {
            EventHandler<string> handler = (_, key) =>
            {
                if (keys.Contains(key))
                    changed();
            };
            this.settings.Changed += handler;
            watch.Add(() => this.settings.Changed -= handler);
        }

        foreach (var (service, add, remove) in this.Chip(tab)?.Options.RebuildOnEvents ?? [])
        {
            var source = this.services.GetRequiredService(service);
            EventHandler handler = (_, _) => changed();
            add(source, handler);
            watch.Add(() => remove(source, handler));
        }

        switch (tab)
        {
            case NotchTab.Media: On(h => this.media.Changed += h, h => this.media.Changed -= h); break;
            case NotchTab.Deck:
                On(h => this.deck.LayoutChanged += h, h => this.deck.LayoutChanged -= h);
                On(h => this.remote.Changed += h, h => this.remote.Changed -= h);
                break;
            case NotchTab.Sports: On(h => this.sports.Changed += h, h => this.sports.Changed -= h); break;
            case NotchTab.News: On(h => this.news.Changed += h, h => this.news.Changed -= h); break;
            case NotchTab.Rss: On(h => this.rss.Changed += h, h => this.rss.Changed -= h); break;
            case NotchTab.Social: On(h => this.social.Changed += h, h => this.social.Changed -= h); break;
            case NotchTab.Code: On(h => this.code.Changed += h, h => this.code.Changed -= h); break;
            case NotchTab.Stocks: On(h => this.stocks.Changed += h, h => this.stocks.Changed -= h); break;
            case NotchTab.Contacts: On(h => this.contacts.Changed += h, h => this.contacts.Changed -= h); break;
            case NotchTab.Tray:
                On(h => this.tray.Changed += h, h => this.tray.Changed -= h);
                On(h => this.drop.Changed += h, h => this.drop.Changed -= h);
                break;
            case NotchTab.Calendar: On(h => this.calendar.Changed += h, h => this.calendar.Changed -= h); break;
                case NotchTab.Awake:
                On(h => this.awake.StateChanged += h, h => this.awake.StateChanged -= h);
                OnSettings(nameof(AppSettings.AwakeKeepDisplayOn));
                break;
            case NotchTab.Notes: On(h => this.notes.Changed += h, h => this.notes.Changed -= h); break;
            case NotchTab.Tasks: On(h => this.tasks.Changed += h, h => this.tasks.Changed -= h); break;
            case NotchTab.Clipboard: On(h => this.clipboard.Changed += h, h => this.clipboard.Changed -= h); break;
            case NotchTab.Units: On(h => this.units.Changed += h, h => this.units.Changed -= h); break;
            case NotchTab.Passwords: On(h => this.passwords.Changed += h, h => this.passwords.Changed -= h); break;
            case NotchTab.Share: On(h => this.share.Changed += h, h => this.share.Changed -= h); break;
            case NotchTab.Converter: On(h => this.converter.Changed += h, h => this.converter.Changed -= h); break;
            case NotchTab.Translation:
                // Not while the text is typed in the panel: the tab updates itself then, keeping the keyboard.
                EventHandler translated = (_, _) =>
                {
                    if (!this.translation.IsTyping)
                        changed();
                };
                this.translation.Changed += translated;
                watch.Add(() => this.translation.Changed -= translated);
                break;
            case NotchTab.Post:
                // As Translation: not while the post is typed in the panel, where the tab follows in place.
                EventHandler posted = (_, _) =>
                {
                    if (!this.post.IsTyping)
                        changed();
                };
                this.post.Changed += posted;
                watch.Add(() => this.post.Changed -= posted);
                break;
            case NotchTab.Display:
                On(h => this.display.Changed += h, h => this.display.Changed -= h);
                On(h => this.virtualDisplays.Changed += h, h => this.virtualDisplays.Changed -= h);
                break;
            case NotchTab.AirPlay:
                On(h => this.receiver.Changed += h, h => this.receiver.Changed -= h);
                OnSettings(nameof(AppSettings.AirPlayEnabled));
                break;
            case NotchTab.Calculator:
                On(h => this.calculator.Changed += h, h => this.calculator.Changed -= h);
                OnSettings(nameof(AppSettings.CalculatorGroupDigits), nameof(AppSettings.CalculatorShowTape));
                break;
        }
        return watch;
    }

    /// <summary>
    /// Fetches what the tab shows from the network where it's stale: asked every minute while it shows.
    /// Each service decides what's stale, so asking more often fetches no more.
    /// </summary>
    public void Refresh(NotchTab tab)
    {
        foreach (var service in this.Chip(tab)?.Options.RefreshWhileShownServices ?? [])
            _ = ((IRefreshable)this.services.GetRequiredService(service)).RefreshAsync(CancellationToken.None);

        switch (tab)
        {
            case NotchTab.News: _ = this.news.RefreshAsync(); break;
            case NotchTab.Rss: _ = this.rss.RefreshAsync(); break;
            case NotchTab.Social: _ = this.social.RefreshAsync(); break;
            case NotchTab.Code: _ = this.code.RefreshAsync(); break;
            case NotchTab.Stocks: _ = this.stocks.RefreshAsync(); break;
            case NotchTab.Sports: _ = this.sports.RefreshAsync(); break;
        }
    }

    /// <summary>Handlers to take off again, all at once.</summary>
    sealed class Subscriptions : IDisposable
    {
        readonly List<Action> undo = [];

        public void Add(Action remove) => this.undo.Add(remove);

        public void Dispose()
        {
            foreach (var remove in this.undo)
                remove();
            this.undo.Clear();
        }
    }
}

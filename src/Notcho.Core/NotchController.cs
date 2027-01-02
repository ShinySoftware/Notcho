using Microsoft.Extensions.Logging;
using Shiny.Maui.Controls;
using Shiny.Maui.Controls.Desktop.FileDrop;
using Shiny.Maui.Controls.Desktop.Notch;
using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;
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
/// <para>
/// Every tab, every part of the closed notch and everything that opens or holds the panel is a chip's (see
/// <see cref="ChipRegistry"/>): this is the notch itself, the same for all of them.
/// </para>
/// </remarks>
public sealed class NotchController : INotch, IDisposable
{
    enum Mode
    {
        Peek,
        Panel,
        Hud
    }

    static readonly TimeSpan HoverCloseDelay = TimeSpan.FromMilliseconds(380);
    static readonly TimeSpan HudDuration = TimeSpan.FromSeconds(1.6);
    /// <summary>A display change arrives as a burst of notifications; act once it settles.</summary>
    static readonly TimeSpan ScreensSettleDelay = TimeSpan.FromMilliseconds(400);
    /// <summary>A click on the notch this soon after one of its buttons was the same click, not a second one.</summary>
    static readonly TimeSpan ButtonClickGuard = TimeSpan.FromMilliseconds(400);
    /// <summary>How long the notch stays out, even with nothing to show, after its size is changed in Settings.</summary>
    static readonly TimeSpan SizePreviewHold = TimeSpan.FromSeconds(2.5);

    readonly INotchWindowService notch;
    readonly IFileDropService fileDrop;
    readonly AppSettings settings;
    readonly INowPlayingService media;
    readonly SystemControlsService controls;
    readonly ChipRegistry chips;
    readonly TabFactory tabs;
    readonly IPlatformShell shell;
    readonly IDispatcher dispatcher;
    readonly ILogger<NotchController> logger;
    readonly TimeProvider time;
    /// <summary>The closed notch's width, kept as what it shows comes and goes; the open panel hangs from the same.</summary>
    readonly SteadyWings steady = new();

    /// <summary>
    /// How long after folding away for another window (Settings, a file picker) hovering doesn't open the panel: the
    /// pointer is still where the button that opened it was, over the notch, and the panel came straight back over it.
    /// </summary>
    static readonly TimeSpan HoverAfterFold = TimeSpan.FromSeconds(1.5);

    /// <summary>The sounds of the notch opening and folding away, embedded WAV files.</summary>
    const string OpenSound = "Notcho.NotchOpen.wav";
    const string CloseSound = "Notcho.NotchClose.wav";

    /// <summary>The embedded sounds' bytes, read once.</summary>
    static readonly Dictionary<string, byte[]> sounds = [];

    /// <summary>Opening for a moment by itself (<see cref="INotch.PopOpen"/>), which makes no sound.</summary>
    bool popping;

    void PlaySound(string name)
    {
        if (!sounds.TryGetValue(name, out var wav))
        {
            using var stream = typeof(NotchController).Assembly.GetManifestResourceStream(name);
            using var copy = new MemoryStream();
            stream?.CopyTo(copy);
            wav = copy.ToArray();
            sounds[name] = wav;
        }
        if (wav.Length > 0)
            this.shell.PlayInterfaceSound(name, wav);
    }

    /// <summary>When the panel last folded away for another window: see <see cref="HoverAfterFold"/>.</summary>
    DateTimeOffset foldedAt = DateTimeOffset.MinValue;
    readonly IServiceProvider services;

    /// <summary>What each chip does on this notch (see <see cref="NotchBehaviour"/>); made at start, disposed with it.</summary>
    IReadOnlyList<NotchBehaviour> behaviours = [];
    /// <summary>Every running chip's items for the closed notch.</summary>
    IReadOnlyList<NotchItem> items = [];

    Mode mode = Mode.Peek;
    string tab;
    HudKind hudKind;
    /// <summary>What a trackpad slide or corner shows in the flash's place, while one does; null for the volume's or brightness'.</summary>
    SlideShown? slideShown;
    ILiveView? live;
    string? shownKey;
    /// <summary>What the open panel's neck was built from (see <see cref="BuildNeck"/>).</summary>
    string? neckKey;
    bool dragging;
    /// <summary>The panel is opening for the person to type in its search (see <see cref="OpenMenu"/>).</summary>
    bool typeInMenu;
    /// <summary>The open panel was asked for as the menu, by its button or shortcut: asked for again, it folds away.</summary>
    bool menuAsked;
    /// <summary>Files are being dragged over the notch, and the drop tab offers these targets besides its own.</summary>
    IReadOnlyList<IFileDropTarget>? dropTargets;
    /// <summary>Files are being dragged onto a tab that takes every drop itself (the Converter's), which was showing.</summary>
    IFileDropTarget? droppingStraightTo;
    bool pinnedByUser;
    /// <summary>The page of Settings showing in the open tab's place (the gear), or null for the tab itself.</summary>
    string? settingsPage;
    /// <summary>The settings showing are Notcho's own rather than the open tab's: a page of <see cref="CorePages"/>, or a feature's from More.</summary>
    bool notchoSettings;
    /// <summary>The page Notcho's settings were last on, which they open on again.</summary>
    static string lastNotchoPage = CorePages.General;
    /// <summary>
    /// Whether the panel was pinned before its settings were opened, which pins it: what it goes back to with them. Null
    /// once the person has used the pin themselves, or with no settings showing.
    /// </summary>
    bool? pinnedBefore;
    /// <summary>Where the settings were scrolled to, for the page built again.</summary>
    double settingsScrolled;
    /// <summary>The pointer was found to be elsewhere, though the window still says it's over the notch (see <see cref="IPointerPresence"/>).</summary>
    bool pointerAway;
    /// <summary>The panel's handle is being dragged: it stays open, even with the pointer outside for a moment.</summary>
    bool resizing;
    /// <summary>The tab to go back to once a pop-open (a new song) folds away, so it doesn't change the user's tab.</summary>
    string? tabBeforePop;
    int hoverToken;
    int hudToken;
    bool rendering;
    bool renderQueued;
    bool disposed;
    /// <summary>Takes this notch's handlers back off the shared services (see <see cref="On"/>).</summary>
    readonly List<Action> unsubscribe = [];
    /// <summary>The clock's one timer, moved on each time it's re-scheduled rather than a new delayed call queued each time.</summary>
    IDispatcherTimer? ticker;
    int screensToken;
    int previewToken;
    bool previewingSize;
    /// <summary>The display changed: an open panel is built again rather than switched in place.</summary>
    bool reseat;
    /// <summary>Whether the open panel's controls carry a play button (see <see cref="ShowIn"/>); null before any.</summary>
    bool? controlsShowPlay;
    /// <summary>When a button on the closed notch was last clicked.</summary>
    DateTimeOffset buttonPressedAt = DateTimeOffset.MinValue;
    /// <summary>What the closed notch may wear (see <see cref="INotchDressing"/>): the first that's dressed.</summary>
    readonly IReadOnlyList<INotchDressing> dressings;
    /// <summary>What may wash the closed notch in a colour (see <see cref="INotchAttention"/>): the first that asks.</summary>
    readonly IReadOnlyList<INotchAttention> attentions;

    /// <summary>When a part of the closed notch with a tab of its own (the share's badge) was last clicked.</summary>
    DateTimeOffset partPressedAt = DateTimeOffset.MinValue;

    public NotchController(
        INotchWindowService notch,
        IFileDropService fileDrop,
        AppSettings settings,
        INowPlayingService media,
        SystemControlsService controls,
        ChipRegistry chips,
        TabFactory tabs,
        IPlatformShell shell,
        IDispatcher dispatcher,
        TimeProvider time,
        ILogger<NotchController> logger,
        IServiceProvider services,
        IEnumerable<INotchDressing> dressings,
        IEnumerable<INotchAttention> attentions)
    {
        this.dressings = dressings.ToList();
        this.attentions = attentions.ToList();
        this.notch = notch;
        this.fileDrop = fileDrop;
        this.settings = settings;
        Ui.ClosedFill = settings.ClosedNotchFill;
        Ui.OpenFill = settings.OpenNotchFill;
        this.media = media;
        this.controls = controls;
        this.chips = chips;
        this.tabs = tabs;
        this.shell = shell;
        this.dispatcher = dispatcher;
        this.time = time;
        this.logger = logger;
        this.services = services;
        this.tab = settings.LastTab;
    }

    /// <summary>Opens the Settings window on a page, for one the panel can't show. Set by <see cref="Notches"/>, from the app, which owns the window.</summary>
    public Action<string>? OpenSettingsWindow { get; set; }

    /// <summary>The display this notch is on; null for the primary display.</summary>
    public string? DisplayId => this.notch.DisplayId;

    /// <summary>The tabs this platform has.</summary>
    public IReadOnlyList<NotchTabInfo> AvailableTabs => this.chips.AvailableTabs();

    /// <summary>The tabs that can be opened: every one this platform has.</summary>
    IReadOnlyList<NotchTabInfo> UsableTabs => this.AvailableTabs is { Count: > 0 } tabs ? tabs : [HostTabs.AllTabs];

    /// <summary>The favourites, in their order: usable ones only. Can be none: every tab is in the panel's list.</summary>
    IReadOnlyList<NotchTabInfo> StripTabs
    {
        get
        {
            var usable = this.UsableTabs;
            // A favourite saved before its tab became a part is its host's.
            return NotchTabInfo.Leads(this.settings.StripTabs, usable)
                .Select(name => usable.FirstOrDefault(t => t.Id == name))
                .OfType<NotchTabInfo>()
                .ToList();
        }
    }

    /// <summary>
    /// Makes a tab a favourite, the last of them, or takes it out of them (back to its group). A part's is its host's, so
    /// the host and every part of it come off together.
    /// </summary>
    void ToggleStrip(string tab)
    {
        var family = NotchTabInfo.Family(tab, this.UsableTabs).Select(t => t.Id).DefaultIfEmpty(tab).ToList();
        var strip = this.settings.StripTabs.ToList();
        if (strip.RemoveAll(family.Contains) == 0)
            strip.Add(family[0]);
        this.settings.StripTabs = strip;
    }

    /// <summary>The pointer is over the notch, as far as anything can tell.</summary>
    bool IsPointerOver => this.notch.IsPointerOver && !this.pointerAway;

    /// <summary>The notch should stay open even when the pointer leaves.</summary>
    bool IsPinned => this.pinnedByUser || this.resizing || this.dragging || this.live is PanelView { Menu.IsTyping: true } || this.behaviours.Any(b => b.HoldsOpen(this));

    // ---------------------------------------------------------------------------------------------
    // INotch: what chips ask of this notch
    // ---------------------------------------------------------------------------------------------

    bool INotch.IsOpen => this.mode == Mode.Panel;

    string INotch.Tab => this.tab;

    /// <remarks>The tab's own view under a host's switch (see <see cref="TabFamilyView"/>), so a chip finds its own tab there.</remarks>
    View? INotch.Body => (this.live as PanelView)?.Body is TabFamilyView family ? family.Tab : (this.live as PanelView)?.Body;

    bool INotch.IsPointerOver => this.IsPointerOver;

    void INotch.Open(string tab) => this.Open(tab);

    void INotch.PopOpen(string tab, TimeSpan hold)
    {
        if (this.mode == Mode.Panel)
            return;
        var before = this.tab;
        this.popping = true;
        try
        {
            this.Open(tab);
        }
        finally
        {
            this.popping = false;
        }
        this.tabBeforePop = before;
        this.settings.LastTab = before;
        this.ScheduleClose(hold);
    }

    void INotch.Rebuild(string tab) => this.Rebuild(tab);

    void INotch.CloseSoon(TimeSpan? hold) => this.ScheduleClose(hold);

    void INotch.Tick() => this.ScheduleTick();

    void INotch.RefreshPeek() => this.OnPeekChanged();

    // ---------------------------------------------------------------------------------------------
    // Start
    // ---------------------------------------------------------------------------------------------

    public async Task StartAsync()
    {
        // Neither says the pointer is back once it's been found to be away: only IPointerPresence does.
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

        this.On<EventHandler<FileDragEventArgs>>(h => this.fileDrop.DragEnter += h, h => this.fileDrop.DragEnter -= h, (_, e) => this.OnDragEnter(e));
        this.On<EventHandler<FileDragEventArgs>>(h => this.fileDrop.DragOver += h, h => this.fileDrop.DragOver -= h, (_, e) =>
        {
            if (this.dropTargets != null && IsNotchWindow(e.Window))
                this.LiveDropView?.DragMoved(e.Position);
        });
        this.On<EventHandler<FileDragEventArgs>>(h => this.fileDrop.DragLeave += h, h => this.fileDrop.DragLeave -= h, (_, e) =>
        {
            if (!IsNotchWindow(e.Window))
                return;
            this.dragging = false;
            this.droppingStraightTo = null;
            this.EndDrag();
            this.ScheduleClose();
        });
        this.On<EventHandler<FileDropEventArgs>>(h => this.fileDrop.Dropped += h, h => this.fileDrop.Dropped -= h, (_, e) => this.OnDropped(e));

        // Any tab: the controls bar's play/pause follows the player.
        this.On<EventHandler>(h => this.media.Changed += h, h => this.media.Changed -= h, (_, _) =>
        {
            (this.live as PanelView)?.Controls.Tick();
            this.ScheduleTick();
        });
        this.On<EventHandler<HudKind>>(h => this.controls.ChangedExternally += h, h => this.controls.ChangedExternally -= h, (_, kind) => this.ShowHud(kind));
        if (this.services.GetService<TouchPresses>() is { } touch)
        {
            this.On<EventHandler<SlideShown>>(h => touch.Shown += h, h => touch.Shown -= h, (_, shown) => this.ShowSlide(shown));
            this.On<EventHandler>(h => touch.Ended += h, h => touch.Ended -= h, (_, _) => this.SlideEnded());
        }
        this.On<EventHandler>(h => this.shell.ScreensChanged += h, h => this.shell.ScreensChanged -= h, (_, _) => this.OnScreensChanged());

        // Every chip's tabs are built again when what they show changes; their parts of the closed notch too.
        foreach (var registration in this.chips.Tabs)
        {
            var id = registration.Id;
            foreach (var (service, subscribe) in registration.Options.RebuildOnEvents)
                this.unsubscribe.Add(subscribe(this.services.GetRequiredService(service), (_, _) => this.Rebuild(id)));
        }
        this.items = this.chips.Items();
        foreach (var item in this.items)
            this.On<EventHandler>(h => item.Changed += h, h => item.Changed -= h, (_, _) => this.dispatcher.Dispatch(this.OnPeekChanged));
        foreach (var dressing in this.dressings)
            this.On<EventHandler>(h => dressing.Changed += h, h => dressing.Changed -= h, (_, _) => this.dispatcher.Dispatch(this.OnPeekChanged));
        foreach (var attention in this.attentions)
            this.On<EventHandler>(h => attention.Changed += h, h => attention.Changed -= h, (_, _) => this.dispatcher.Dispatch(this.OnPeekChanged));
        this.behaviours = this.chips.NotchBehaviours();
        foreach (var behaviour in this.behaviours)
            behaviour.Attach(this);

        this.On<EventHandler<string>>(h => this.settings.Changed += h, h => this.settings.Changed -= h, (_, key) => this.OnSettingChanged(key));
        if (this.services.GetService<QuickToolsService>() is { } quickTools)
            this.On<EventHandler>(h => quickTools.Changed += h, h => quickTools.Changed -= h, (_, _) => this.dispatcher.Dispatch(this.OnQuickToolsChanged));

        this.ScheduleTick();

        this.notch.HorizontalPosition = this.settings.NotchPosition(this.DisplayId);
        this.UpdateDraggable();
        await this.notch.ShowAsync(this.BuildPeek(), this.ConfigurePeek);
        this.shownKey = this.Key();
        // Where the window system can lose a pointer that left: found out another way, and taken as the leave it was.
        if (this.notch.Window is { } window && this.services.GetService<IPointerPresence>() is { } presence)
        {
            var tracking = presence.Track(window, here =>
            {
                this.pointerAway = !here;
                this.OnPointer(here);
            });
            this.unsubscribe.Add(tracking.Dispose);
        }
    }

    void OnSettingChanged(string key)
    {
        // The sliders along the bottom: the controls are built again, with whichever are on.
        if (key is nameof(AppSettings.ShowVolumeSlider) or nameof(AppSettings.ShowBrightnessSlider))
        {
            if (this.mode == Mode.Panel && this.live is PanelView open)
                open.ShowControls(this.BuildControls(this.controlsShowPlay == true));
        }
        // A new colour repaints whatever is showing. An open panel is built again whole: its pieces
        // (the neck, the curves either side, the card) each take the colour when they're made.
        else if (key is nameof(AppSettings.ClosedNotchFill) or nameof(AppSettings.OpenNotchFill))
        {
            Ui.ClosedFill = this.settings.ClosedNotchFill;
            Ui.OpenFill = this.settings.OpenNotchFill;
            this.reseat = this.mode == Mode.Panel;
            // Picked in the panel itself: the page built again carries on from where this one is.
            if (this.live is PanelView { Body: PanelSettings page })
                this.settingsScrolled = page.Scrolled;
            _ = this.RenderAsync();
        }
        // A star: the list changes in place, rather than the whole panel built again.
        else if (key is nameof(AppSettings.StripTabs))
        {
            if (this.mode == Mode.Panel && this.live is PanelView panel)
                panel.ShowFavourites(this.StripTabs.Select(t => t.Id).ToList());
        }
        else if (key is nameof(AppSettings.PanelBarAtBottom))
        {
            if (this.mode == Mode.Panel && this.live is PanelView panel)
                panel.BarAtBottom = this.settings.PanelBarAtBottom;
        }
        else if (key is nameof(AppSettings.NotchPositionLocked))
            this.UpdateDraggable();
        else if (key is nameof(AppSettings.NotchPositions) && !this.notch.IsDragging)
            this.notch.HorizontalPosition = this.settings.NotchPosition(this.DisplayId);
        else if (key is nameof(AppSettings.NotchLeftWidth) or nameof(AppSettings.NotchRightWidth) or nameof(AppSettings.NotchWidthsLocked) or nameof(AppSettings.NotchExtraHeight) or nameof(AppSettings.StandInCameraHeight) or nameof(AppSettings.StandInMinWidth))
            this.PreviewSize();
        // The open panel's neck is the closed notch, so what's changed in its settings shows over them at once.
        else if (key is nameof(AppSettings.PeekItems) or nameof(AppSettings.ClickToOpen) or nameof(AppSettings.NotchMenuButton))
        {
            this.steady.Reset();
            if (key is nameof(AppSettings.PeekItems))
                this.RefreshPeekSources();
            if (this.mode == Mode.Peek)
                _ = this.RenderAsync();
            else
                this.RefreshNeck();
        }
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
        foreach (var behaviour in this.behaviours)
            behaviour.Dispose();

        // Lapse every pending close, HUD, tick and size preview.
        this.hoverToken++;
        this.hudToken++;
        if (this.ticker != null)
        {
            this.ticker.Stop();
            this.ticker.Tick -= this.OnTicker;
            this.ticker = null;
        }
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
    /// even when empty, or there would be nothing to watch). An open panel shows it on its neck.
    /// </summary>
    void PreviewSize()
    {
        var token = ++this.previewToken;
        this.previewingSize = true;
        if (this.mode == Mode.Peek)
            _ = this.RenderAsync();
        else
            this.RefreshNeck();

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
    public double PeekHeight => this.Cutout.Height + this.settings.NotchExtraHeight;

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
    // Files dragged over the notch
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Files dragged in. Onto a tab that takes every drop itself while it shows (the Converter's): they go there.
    /// Otherwise the drop tab (the tray) opens, offering every other target that wants them.
    /// </summary>
    void OnDragEnter(FileDragEventArgs e)
    {
        if (!IsNotchWindow(e.Window))
            return;
        this.dragging = true;
        var targets = this.chips.DropTargets();
        if (this.mode == Mode.Panel && targets.FirstOrDefault(t => t.TakesDropsOn == this.tab) is { } straight)
        {
            this.droppingStraightTo = straight;
            return;
        }
        var paths = e.Files.Select(f => f.FullPath).OfType<string>().ToList();
        var usable = this.UsableTabs;
        var offered = targets.Where(t => t.Offers(paths) && (t.TakesDropsOn == null || usable.Any(u => u.Id == t.TakesDropsOn))).ToList();
        this.dropTargets = offered.Count > 1 ? offered : null;
        if (this.DropTab is { } dropTab)
            this.Open(dropTab);
    }

    void OnDropped(FileDropEventArgs e)
    {
        if (!IsNotchWindow(e.Window))
            return;
        this.dragging = false;
        var paths = e.Files.Select(f => f.FullPath).OfType<string>().ToList();
        var targets = this.chips.DropTargets();
        var target = this.droppingStraightTo
            ?? (this.dropTargets != null && this.LiveDropView?.TargetAt(e.Position) is { } id ? targets.FirstOrDefault(t => t.Id == id) : null)
            ?? targets.FirstOrDefault();
        this.dropTargets = null;
        this.droppingStraightTo = null;
        target?.Drop(paths, this);
        this.ScheduleClose();
    }

    /// <summary>The tab files dragged over the notch open, which draws the drop targets (the tray's).</summary>
    string? DropTab => this.chips.Tabs.FirstOrDefault(t => t.Options.IsDropTab)?.Id;

    IDropTargetsView? LiveDropView => (this.live as PanelView)?.Body as IDropTargetsView;

    /// <summary>A drag that left without dropping: back to the plain drop tab.</summary>
    void EndDrag()
    {
        if (this.dropTargets == null)
            return;
        this.dropTargets = null;
        if (this.DropTab is { } dropTab)
            this.Rebuild(dropTab);
    }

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
                var justFolded = this.time.GetUtcNow() - this.foldedAt < HoverAfterFold;
                if (token == this.hoverToken && this.IsPointerOver && !this.notch.IsDragging && this.mode != Mode.Panel && !justFolded)
                    this.OpenByPointer(this.tab);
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
    /// The surface's click can also hear a click on a button or a part inside it, before or after that
    /// does, depending on the platform. So it waits a turn of the main loop for the button to speak up first.
    /// </remarks>
    void OnTapped()
    {
        if (!this.OpensOnClick || this.mode == Mode.Panel)
            return;

        this.dispatcher.Dispatch(() =>
        {
            var now = this.time.GetUtcNow();
            var pressed = now - this.buttonPressedAt < ButtonClickGuard || now - this.partPressedAt < ButtonClickGuard;
            if (!pressed && this.mode != Mode.Panel)
                this.OpenByPointer(this.tab);
        });
    }

    /// <summary>
    /// The menu's button was clicked, on the closed notch or on the open panel's neck, which is the same notch: hovering
    /// opens the panel before most clicks land. However the notch opens, this opens it ready to type; again, it folds away.
    /// </summary>
    void OnMenuPressed()
    {
        this.OnButtonPressed();
        Usage.Action("notch.menu", ("from", "button"));
        if (this.mode == Mode.Panel && this.menuAsked)
            this.FoldAway();
        else
            this.OpenMenu(this.OpenByPointer);
    }

    /// <summary>The open panel's list with this many made-up favourites, until it's shown again: nothing is saved (DevFlow).</summary>
    internal void PreviewFavourites(int count)
    {
        if (this.mode == Mode.Panel && this.live is PanelView panel)
            panel.ShowFavourites(this.StripTabs.Concat(this.UsableTabs).DistinctBy(t => t.Id).Take(count).Select(t => t.Id).ToList());
    }

    /// <summary>The open panel's list button pressed, or Keep the list here (DevFlow).</summary>
    internal void PressList(bool keep)
    {
        if (this.live is PanelView panel)
            (keep ? panel.Menu.ListKept : panel.Menu.ListAsked)?.Invoke();
    }

    /// <summary>The panel from the shortcut, ready to type; the shortcut again folds it away. Not pinned: it's in and out.</summary>
    public void ToggleMenu()
    {
        if (this.mode == Mode.Panel && this.menuAsked)
            this.FoldAway();
        else
            this.OpenMenu(this.Open);
    }

    /// <summary>
    /// The panel on the last tab, its search taking the keyboard: the person asked for the menu itself, to say what they
    /// want. Already open, it stays on the tab it's on.
    /// </summary>
    void OpenMenu(Action<string> open)
    {
        if (this.mode == Mode.Panel && this.live is PanelView panel)
        {
            panel.Menu.StartTyping();
        }
        else
        {
            this.typeInMenu = true;
            // Already on its way open, it's ready to type once it's there.
            if (this.mode != Mode.Panel)
                open(this.tab);
        }
        this.menuAsked = true;
    }

    /// <summary>Something was done from the menu: the panel gets out of the way, unless it's pinned.</summary>
    void MenuDone()
    {
        if (!this.pinnedByUser)
            this.FoldAway();
    }

    void OnButtonPressed() => this.buttonPressedAt = this.time.GetUtcNow();

    /// <summary>
    /// With click to open, a click on a part with a tab of its own opens that tab rather than the last one.
    /// With that tab turned off, a close cousin opens (Processes for the System readings), else the last tab.
    /// Hovering to open, the part is just part of the notch. A part that acts itself (the red dot of a screen
    /// recording stops it) does so however the notch opens.
    /// </summary>
    void OnPartPressed(NotchItem item)
    {
        if (item.PeekPressed())
        {
            this.partPressedAt = this.time.GetUtcNow();
            return;
        }
        if (!this.OpensOnClick || this.mode == Mode.Panel || item.Tab is not { } tab)
            return;

        this.partPressedAt = this.time.GetUtcNow();
        // Settings can have every click open the last tab, whichever icon it landed on.
        if (!this.settings.PeekIconsOpenTheirTab)
        {
            this.OpenByPointer(this.tab);
            return;
        }
        var usable = this.UsableTabs;
        string?[] wanted = [tab, this.chips.Tab(tab)?.Options.Cousin];
        var open = wanted.OfType<string>().FirstOrDefault(t => usable.Any(u => u.Id == t));
        this.OpenByPointer(open ?? this.tab);
    }

    /// <summary>The person opened the panel themselves (hovering or clicking): Get started's first step.</summary>
    void OpenByPointer(string tab)
    {
        this.services.GetService<GuideMarks>()?.Mark(GuideService.OpenStep);
        this.Open(tab);
    }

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

    void ScheduleClose(TimeSpan? delay = null)
    {
        var token = ++this.hoverToken;
        this.dispatcher.DispatchDelayed(delay ?? HoverCloseDelay, () =>
        {
            if (token != this.hoverToken || this.disposed || this.IsPointerOver || this.pinnedByUser || this.mode != Mode.Panel)
                return;
            // Held by something that ends by itself (typing in the search, a tour, a file being dragged), which doesn't
            // always say so: asked again until it has, or the panel would wait for the pointer to come and go once more.
            if (this.IsPinned)
                this.ScheduleClose();
            else
                this.Show(Mode.Peek);
        });
    }

    // ---------------------------------------------------------------------------------------------
    // Modes
    // ---------------------------------------------------------------------------------------------

    /// <summary>What keeps the panel open now, for DevFlow: each hold by name, and where the pointer is.</summary>
    internal string DescribeHolds()
        => $"mode={this.mode} tab={this.tab} settings={this.settingsPage} pin={this.pinnedByUser} pinnedBefore={this.pinnedBefore} pointerOver={this.IsPointerOver} resizing={this.resizing} dragging={this.dragging} searching={this.live is PanelView { Menu.IsTyping: true }} held by=[{String.Join(", ", this.behaviours.Where(b => b.HoldsOpen(this)).Select(b => b.GetType().Name))}]";

    internal void TogglePin()
    {
        this.pinnedByUser = !this.pinnedByUser;
        this.pinnedBefore = null;
        // Settings are left as they are: built again, what's being typed in them would be lost.
        if (this.settingsPage != null && this.live is PanelView panel)
            panel.Menu.ShowPin(this.pinnedByUser);
        else
            _ = this.RenderAsync();
        if (!this.pinnedByUser)
            this.ScheduleClose();
    }

    /// <summary>The gear: the open tab's settings in its place, or back to the tab. Notcho's own for a tab with none.</summary>
    void ToggleSettings()
    {
        var page = this.tabs.SettingsPageOf(this.tab);
        if (this.settingsPage != null && (!this.notchoSettings || page == null))
            this.HideSettings();
        else if (page != null)
            this.OpenSettingsPage(page);
        else
            this.OpenNotchoSettings();
    }

    /// <summary>Notcho's own settings, on the page they were last on.</summary>
    internal void OpenNotchoSettings() => this.OpenSettingsPage(lastNotchoPage);

    /// <summary>Back to the tab, and the pin as it was.</summary>
    void HideSettings()
    {
        this.LeaveSettings();
        _ = this.RenderAsync();
        if (!this.IsPointerOver)
            this.ScheduleClose();
    }

    /// <summary>The settings are done with: the pin they put on comes off again, unless the person has used it since.</summary>
    void LeaveSettings()
    {
        this.settingsPage = null;
        this.notchoSettings = false;
        if (this.pinnedBefore is { } before)
            this.pinnedByUser = before;
        this.pinnedBefore = null;
    }

    /// <summary>
    /// A page of Settings by its id: over the tab whose gear opens it, else among Notcho's own; in the Settings window only
    /// where the panel can't show it (a page typed in, on Linux on Wayland itself). In the panel it's pinned open, so the pointer
    /// leaving doesn't take away what's being set; the pin can be taken off.
    /// </summary>
    internal void OpenSettingsPage(string page)
    {
        page = CorePages.Page(page);
        // The open tab first: a chip with several tabs has one page for them all, and its other pages are links on that one.
        // From Notcho's settings the tab underneath isn't what's being looked at.
        var linked = !this.notchoSettings && this.mode == Mode.Panel && this.tabs.HasPanelSettings(this.tab, page);
        var tab = linked ? this.tab : this.UsableTabs.FirstOrDefault(t => this.tabs.SettingsPageOf(t.Id) == page && this.tabs.HasPanelSettings(t.Id, page))?.Id;
        if (tab == null && !this.tabs.ShowsInPanel(page))
        {
            this.OpenSettingsWindow?.Invoke(page);
            return;
        }
        Usage.Screen($"settings/{page}");
        if (tab == null && CorePages.Under(page) == page)
            lastNotchoPage = page;
        this.settingsScrolled = 0;
        // Only as settings open, not from one page of them to the next: the pin taken off in between stays off.
        if (this.settingsPage == null || this.mode != Mode.Panel)
        {
            this.pinnedBefore = this.pinnedByUser;
            this.pinnedByUser = true;
        }
        this.Open(tab ?? this.tab, page, tab == null);
    }

    /// <summary>
    /// Folds the panel back to the peek, pinned or not, for a window that opens where it was (Settings, where the head can't put it over the panel).
    /// Hovering opens it again as usual, once the pointer has had a moment to get to the new window.
    /// </summary>
    public void FoldAway()
    {
        this.pinnedByUser = false;
        this.pinnedBefore = null;
        if (this.mode == Mode.Panel)
        {
            this.foldedAt = this.time.GetUtcNow();
            this.Show(Mode.Peek);
        }
    }

    /// <summary>Opens the panel on a tab and keeps it open until unpinned.</summary>
    public void OpenPinned(string tab)
    {
        // Settings first: leaving them puts the pin back as it was.
        this.LeaveSettings();
        this.pinnedByUser = true;
        this.Open(tab);
    }

    void Open(string tab)
    {
        this.LeaveSettings();
        this.Open(tab, page: null);
    }

    /// <param name="page">The page of Settings to show in the tab's place, or null for the tab.</param>
    /// <param name="notcho">The page is among Notcho's own settings, not the tab's.</param>
    void Open(string tab, string? page, bool notcho = false)
    {
        // The tabs in general, rather than one of them: the one that was open last.
        if (tab == NotchTabInfo.AllTabsId)
            tab = this.tab;
        // The tab was turned off, or the platform lost it (a camera unplugged), since it was last open.
        var usable = this.UsableTabs;
        if (usable.All(t => t.Id != tab))
            tab = (this.StripTabs.FirstOrDefault() ?? usable[0]).Id;
        this.tab = tab;
        this.settingsPage = page;
        this.notchoSettings = notcho;
        this.tabBeforePop = null;
        this.menuAsked = false;
        if (tab != NotchTabInfo.AllTabsId)
            this.settings.LastTab = tab;
        // The tab fetches what it shows, or goes back to its start (the calendar to today).
        this.chips.Tab(tab)?.Options.OnOpen?.Invoke(this.services);
        // A chip's tour shown the first time its tab opens, not its settings.
        if (page == null)
            this.services.GetService<TourService>()?.TabOpened(tab);
        // A tab the person opened, not one that popped open on its own (a new song).
        if (!this.popping && page == null)
            Usage.Screen($"tab/{tab}");
        this.Show(Mode.Panel);
    }

    /// <summary>
    /// The slide pill: a trackpad slide's or a corner's action, its value and its words in the volume flash's place, kept up
    /// while the finger slides and gone <see cref="TouchPresses.PillLinger"/> after it lifts. Not over the open panel.
    /// </summary>
    void ShowSlide(SlideShown shown)
    {
        if (this.mode == Mode.Panel)
            return;
        ++this.hudToken;
        this.slideShown = shown;
        if (this.mode == Mode.Hud && this.live is HudView hud)
            hud.ShowSlide(shown);
        else
            this.Show(Mode.Hud);
    }

    void SlideEnded()
    {
        var token = this.hudToken;
        this.dispatcher.DispatchDelayed(TouchPresses.PillLinger, () =>
        {
            if (token != this.hudToken || this.slideShown == null)
                return;
            this.slideShown = null;
            if (this.mode == Mode.Hud)
                this.Show(Mode.Peek);
        });
    }

    void ShowHud(HudKind kind)
    {
        this.slideShown = null;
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

    void Show(Mode next)
    {
        // Opening and folding away sound, when asked for: not for a pop-open (a new song), which comes and goes by itself.
        var popped = this.popping || this.tabBeforePop != null;
        if (this.settings.NotchSounds && !popped && (next == Mode.Panel) != (this.mode == Mode.Panel))
            this.PlaySound(next == Mode.Panel ? OpenSound : CloseSound);
        if ((next == Mode.Panel) != (this.mode == Mode.Panel))
            Breadcrumbs.Add(CrumbKind.Lifecycle, "notch", next == Mode.Panel ? "Panel opened" : "Panel folded away", ("tab", this.tab), ("popped", popped ? "yes" : null));

        // A pop-open folding away hands the user's own tab back.
        if (next != Mode.Panel && this.tabBeforePop is { } restore)
        {
            this.tab = restore;
            this.tabBeforePop = null;
        }
        if (next != Mode.Panel)
        {
            this.menuAsked = this.typeInMenu = false;
            this.LeaveSettings();
        }
        this.mode = next;
        this.UpdateDraggable();
        _ = this.RenderAsync();
        this.ScheduleTick();
        foreach (var behaviour in this.behaviours)
            behaviour.OnTick(this);
    }

    /// <summary>
    /// Something behind <paramref name="tab"/> changed structurally. The peek shows a little of every tab,
    /// so it is always re-rendered (and skipped if it would come out the same); the panel only when it is
    /// showing that tab. A HUD is left alone - it goes back to the peek on its own.
    /// </summary>
    void Rebuild(string tab)
    {
        // Not while its settings show: the change is most likely one being made there, and building them again would take
        // the row from under the pointer. The tab is built fresh once they're put away.
        if (this.mode == Mode.Peek || (this.mode == Mode.Panel && this.tab == tab && this.settingsPage == null))
            _ = this.RenderAsync();
        else
            this.RefreshNeck();
    }

    /// <summary>What the closed notch shows changed between the minutes: drawn again if so, and the open panel's neck too.</summary>
    void OnPeekChanged()
    {
        if (this.disposed)
            return;
        if (this.mode == Mode.Peek && this.Key() != this.shownKey)
            _ = this.RenderAsync();
        this.RefreshNeck();
        this.ScheduleTick();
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

    /// <summary>The items the closed notch shows: those turned on in Settings, and those shown whatever's turned on.</summary>
    IReadOnlyList<NotchItem> PeekItems() => PeekItemsOf(this.items, this.settings.PeekItems);

    /// <summary>
    /// The items the closed notch shows, of <paramref name="items"/>: those <paramref name="turnedOn"/> in Settings, and
    /// every one that's <see cref="NotchItem.AlwaysInPeek"/> whatever is, in their order. Nothing else filters an always
    /// item out (a recording under way says so here, whatever's turned on, open or hidden): keep it that way.
    /// </summary>
    public static IReadOnlyList<NotchItem> PeekItemsOf(IEnumerable<NotchItem> items, IReadOnlyList<string> turnedOn)
        => items.Where(i => i.AlwaysInPeek || (i.PeekSettingsOrder != null && turnedOn.Contains(i.Id))).OrderBy(i => i.PeekOrder).ToList();

    /// <summary>Everything the closed notch is built from.</summary>
    string PeekKey => $"{this.SizeKey}|{String.Join(',', this.settings.PeekItems)}|{this.settings.ClickToOpen}|{this.settings.NotchMenuButton}|{String.Join('|', this.PeekItems().Select(i => i.Key))}|{String.Join('|', this.dressings.Select(d => d.Key))}|{String.Join('|', this.attentions.Select(a => a.Key))}";

    /// <summary>What the closed notch wears now, from the first feature dressing it; null for nothing.</summary>
    IDrawable? Dress => this.dressings.Select(d => d.Dress).FirstOrDefault(d => d != null);

    /// <summary>The colour the closed notch is washed in now, from the first feature asking; null for none.</summary>
    Color? Attention => this.attentions.Select(a => a.Attention).FirstOrDefault(c => c != null);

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
        var foldBack = false;
        try
        {
            do
            {
                this.renderQueued = false;
                await this.RenderOnceAsync();
            }
            while (this.renderQueued && !this.disposed);
        }
        catch (Exception ex)
        {
            // Every caller lets the render go on its own, so it's said here. What's shown is no longer what the
            // key says: forgotten, so the next render puts it right rather than taking it as already there.
            this.logger.LogError(ex, "The notch couldn't render");
            this.shownKey = null;
            // A tab that couldn't be built left the notch taking itself for open with nothing showing, and a click never
            // opened it again: it folds back to the peek instead, which works whatever the tab's trouble.
            foldBack = this.mode == Mode.Panel;
        }
        finally
        {
            this.rendering = false;
        }

        if (foldBack)
        {
            this.pinnedByUser = false;
            this.Show(Mode.Peek);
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
                var hud = new HudView(this.hudKind, cutout.Width, Math.Max(this.settings.NotchLeftWidth, this.steady.Left), Math.Max(this.settings.NotchRightWidth, this.steady.Right), this.settings.NotchWidthsLocked, this.PeekMinWidth, this.PeekHeight, this.controls);
                if (this.slideShown is { } pill)
                    hud.ShowSlide(pill);
                this.live = hud;
                await this.notch.SetContentAsync(hud, this.ConfigurePeek);
                this.TrimMorph(hud);
                break;

            default:
                var body = this.BuildBody();
                // Opening, not a tab changing in a panel already out.
                var opening = this.live is not PanelView;
                // Already open: switch in place (see PanelView.Show) - unless the display changed, when the
                // notch has to be built again around the new camera.
                if (this.live is PanelView open && !this.reseat)
                {
                    this.ShowIn(open, body);
                }
                else
                {
                    var started = this.time.GetTimestamp();
                    var panel = new PanelView(this.BuildNeck(), this.tabs.Menu(this.UsableTabs, this.Open, this.ToggleStrip, this.OpenSettingsPage, this.ToggleSettings, this.OpenNotchoSettings, this.TogglePin, this.MenuDone),
                        new PanelResizing(this.TallestPanel, this.OnResizeStarted, this.OnResized, this.OnResizeReset),
                        this.settings.PanelListFolded, folded => this.settings.PanelListFolded = folded);
                    // A handle being dragged went with the old panel, which won't say when the drag ends.
                    this.resizing = false;
                    this.controlsShowPlay = null;
                    panel.ShowFavourites(this.StripTabs.Select(t => t.Id).ToList());
                    this.ShowIn(panel, body);
                    this.live = panel;
                    var built = this.time.GetElapsedTime(started);
                    await this.notch.SetContentAsync(panel, this.ConfigurePanel);
                    this.logger.LogDebug("The panel was built in {Built} ms and open in {Open} ms", built.TotalMilliseconds, this.time.GetElapsedTime(started).TotalMilliseconds);
                }
                this.reseat = false;
                if (this.typeInMenu && this.live is PanelView asked)
                {
                    this.typeInMenu = false;
                    WhenLoaded(asked, asked.Menu.StartTyping);
                }
                // The tab's rows drip in after the panel opens, when that's asked for (Settings ▸ Notch ▸ Motion).
                if (opening && this.settings.NotchMotion == AppSettings.NotchMotionPour)
                    MotionKit.Drip(body);
                // A tab that wants to know once it's on screen (a fresh teleprompter goes back to where the script is).
                if (body is IShownView shown)
                    WhenLoaded(body, shown.Shown);
                break;
        }
    }

    /// <param name="dressed">
    /// With what the notch wears (see <see cref="INotchDressing"/>) and any colour it's asked to show
    /// (<see cref="INotchAttention"/>): the closed notch, not the open panel's neck.
    /// </param>
    PeekView? BuildPeek(bool dressed = true)
    {
        var cutout = this.Cutout;
        var dress = dressed ? this.Dress : null;
        var attention = dressed ? this.Attention : null;
        // An empty peek vanishes into a real camera notch; the stand-in has to stay drawn, and so does one that's dressed
        // or asked to show something's wrong.
        var keepEmpty = this.previewingSize || !this.HasHardwareCutout || dress != null || attention != null;
        return PeekView.Create(cutout.Width, this.settings.NotchLeftWidth, this.settings.NotchRightWidth, this.settings.NotchWidthsLocked, this.PeekMinWidth, this.PeekHeight, keepEmpty, this.PeekItems(), this.settings.ClickToOpen, this.OnButtonPressed, this.OnPartPressed, dress, attention, this.settings.NotchMenuButton ? this.OnMenuPressed : null,
            (left, right) => this.steady.Hold(left, right, this.time.GetUtcNow()));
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

    /// <summary>What the open tab asks of the panel: nothing while its settings are in its place.</summary>
    TabOptions? Options => this.settingsPage != null ? null : this.chips.Tab(this.tab)?.Options;

    /// <summary>
    /// Puts the current tab into a panel. The controls are only built again when the play button comes or
    /// goes (a tab with its own, like Media's) or a slider is turned on or off, so a tab switch leaves their
    /// sliders alone.
    /// </summary>
    void ShowIn(PanelView panel, View body)
    {
        var options = this.Options;
        var showPlay = options?.HasOwnPlayButton != true;
        var controls = showPlay != this.controlsShowPlay ? this.BuildControls(showPlay) : null;
        this.controlsShowPlay = showPlay;
        panel.BarAtBottom = this.settings.PanelBarAtBottom;
        panel.Show(this.tab, body, controls, options?.Width?.Invoke(this.services) ?? Ui.PanelWidth, this.PanelHeight, options?.ResizeBy != null, this.pinnedByUser, this.settingsPage != null && !this.notchoSettings, this.notchoSettings);
    }

    ControlsBar BuildControls(bool showPlay)
    {
        var quick = this.services.GetService<QuickToolsService>();
        this.barTools = quick == null ? "" : String.Join('|', quick.Bar.Select(t => t.BindingId));
        return new(this.media, this.controls, showPlay, this.settings.ShowVolumeSlider, this.settings.ShowBrightnessSlider, quick, this.FoldAway);
    }

    /// <summary>The quick buttons in the bar showing, by binding: it's built again only when they're others, not when one lights.</summary>
    string barTools = "";

    /// <summary>A quick button came or went: the bar under the tab is built again with those picked.</summary>
    void OnQuickToolsChanged()
    {
        if (this.mode != Mode.Panel || this.live is not PanelView open || this.services.GetService<QuickToolsService>() is not { } quick)
            return;
        var ids = String.Join('|', quick.Bar.Select(t => t.BindingId));
        if (ids != this.barTools)
            open.ShowControls(this.BuildControls(this.controlsShowPlay == true));
    }

    // ---------------------------------------------------------------------------------------------
    // Panel height
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// The panel's height below the neck on this display: one height for every tab, so the panel stays put as tabs change
    /// and nothing moves from under the pointer. Null for a tab with a size of its own (the Teleprompter's), which grows the
    /// panel for itself, as it does sideways. Never taller than the display has room for now.
    /// </summary>
    double? PanelHeight => this.Options?.ResizeBy != null
        ? null
        : Math.Min(this.settings.PanelHeight(this.DisplayId) ?? AppSettings.DefaultPanelHeight, this.TallestPanel());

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
    /// Remembers the height for this display, or on a tab with a size of its own changes that by as much (which
    /// builds it again, at that size). The pointer may have been let go of outside the panel: then it closes
    /// as it would have.
    /// </summary>
    void OnResized(double from, double to)
    {
        this.resizing = false;
        if (this.Options?.ResizeBy is { } resize)
            resize(this.services, to - from);
        else
            this.settings.SetPanelHeight(this.DisplayId, to);

        if (!this.IsPointerOver)
            this.ScheduleClose();
    }

    /// <summary>Back to the height it starts with on this display.</summary>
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

    View BuildBody() => this.settingsPage is { } page ? this.BuildSettings(page) : this.BuildTab();

    PanelSettings BuildSettings(string page)
    {
        var window = this.notch.Window?.Page ?? Application.Current!.Windows[0].Page!;
        void Rebuild(double scrolled)
        {
            this.settingsScrolled = scrolled;
            _ = this.RenderAsync();
        }
        return this.notchoSettings
            ? this.tabs.BuildNotchoSettings(this.tab, page, window, this.settingsScrolled, Rebuild, this.OpenSettingsPage, this.HideSettings)
            : this.tabs.BuildSettings(this.tab, page, window, this.settingsScrolled, Rebuild, this.OpenSettingsPage, this.HideSettings);
    }

    View BuildTab() => this.tabs.Build(this.tab, new TabHost(this.OpenNotchoSettings, () => _ = this.RenderAsync(), this.FoldAway, this.dropTargets)
    {
        OpenTab = this.Open,
        OpenPage = this.OpenSettingsPage
    });

    /// <summary>
    /// What the open panel hangs from: the closed notch as it is, so opening never widens what's in the
    /// menu bar, squared off at the bottom where the panel carries on. With nothing to peek at, just the camera.
    /// </summary>
    View BuildNeck()
    {
        this.neckKey = this.PeekKey;
        // Undressed: the panel carries on from the neck, where a hat's trim would cut across it.
        if (this.BuildPeek(dressed: false) is { } peek)
        {
            peek.JoinPanel();
            return peek;
        }

        var camera = new Border { StrokeThickness = 0, WidthRequest = Math.Max(this.Cutout.Width, 8), HeightRequest = this.PeekHeight };
        Ui.Paint(camera, Ui.OpenFill.TopOnly());
        return camera;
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
    /// Something on screen counts seconds: readings or a recording's length in the peek (or the neck under the
    /// open panel), or anything a chip says counts seconds (a countdown, the player's position, a tab that
    /// samples). Everything else changes by the minute at most.
    /// </summary>
    bool NeedsSeconds =>
        (this.mode == Mode.Peek && this.live is PeekView { TicksEverySecond: true }) ||
        (this.mode == Mode.Panel && this.live is PanelView { Neck: PeekView { TicksEverySecond: true } }) ||
        this.behaviours.Any(b => b.NeedsSeconds(this));

    /// <summary>
    /// The notch's clock. Instead of a timer firing every second for ever, the next tick is set for when
    /// it is needed: the next second while something counts seconds, else the next minute. A resting
    /// notch wakes the app once a minute. Re-scheduled whenever what is on screen changes.
    /// </summary>
    void ScheduleTick()
    {
        if (this.disposed)
            return;
        // A chip's Tick can come from any thread; the timer is the main thread's.
        if (this.dispatcher.IsDispatchRequired)
        {
            this.dispatcher.Dispatch(this.ScheduleTick);
            return;
        }
        var now = this.time.GetUtcNow();
        // On the boundary, so a clock steps with the system's rather than up to a second behind it.
        var delay = this.NeedsSeconds
            ? TimeSpan.FromMilliseconds(1000 - now.Millisecond)
            : NextMinute(now) - now;

        if (this.ticker == null)
        {
            this.ticker = this.dispatcher.CreateTimer();
            this.ticker.IsRepeating = false;
            this.ticker.Tick += this.OnTicker;
        }
        this.ticker.Stop();
        this.ticker.Interval = delay;
        this.ticker.Start();
    }

    void OnTicker(object? sender, EventArgs e)
    {
        if (this.disposed)
            return;
        this.OnTick();
        this.ScheduleTick();
    }

    void OnTick()
    {
        // The open tab's stories, posts, issues and prices: each service decides what's stale.
        if (this.mode == Mode.Panel)
            this.tabs.Refresh(this.tab);

        this.RefreshPeekSources();
        foreach (var behaviour in this.behaviours)
            behaviour.OnTick(this);

        this.live?.Tick();

        // The peek re-renders when what it would show has changed - a meeting coming within 15 minutes.
        if (this.mode == Mode.Peek && this.Key() != this.shownKey)
            _ = this.RenderAsync();
        this.RefreshNeck();
    }

    /// <summary>
    /// What the closed notch's items show (notifications, CI runs, the first stock), whatever tab is open, while
    /// they're on. Their services decide what's stale, so asking every minute fetches no more than they allow.
    /// </summary>
    void RefreshPeekSources()
    {
        foreach (var item in this.PeekItems())
            item.Refresh(this);
    }

    static DateTimeOffset NextMinute(DateTimeOffset now)
        => new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0, now.Offset).AddMinutes(1);
}

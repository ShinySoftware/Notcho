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
/// The closed notch's parts each have a popout of their own, which drops down under the part
/// (<see cref="NotchItem.Popout"/>, or its tab) in a window beside the notch's, joined to it as the open panel is to its neck. The
/// notch itself goes on as it was above it, so it's still there to open. It counts as the panel being open, on that tab: one or the
/// other is open on a display, never both, and what a chip asks of <see cref="INotch"/> is true of either.
/// </para>
/// <para>
/// With a solid plate the whole width across the top, the plate holds the closed notch itself (<see cref="OneBar"/>): it's
/// drawn in the plate's middle, one surface with no seam, and hovering or clicking it there acts as on the notch. The
/// notch's own window is then off screen until the open panel or the volume is shown, growing out of the closed notch as it
/// always has and folding back into it before it goes. Popouts hang from the plate either way.
/// </para>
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

    /// <summary>What the open panel drops down from, when that's a part of the notch rather than the notch.</summary>
    /// <param name="Item">The part's item.</param>
    /// <param name="Centre">The middle of the part, in points from the display's left edge.</param>
    /// <param name="TabBefore">The notch's own tab, which it has again once the popout is away.</param>
    /// <param name="FromPlate">It's a widget on the top plate beside the notch, rather than a part of the notch.</param>
    sealed record Dropped(NotchItem Item, double Centre, string TabBefore, bool FromPlate);

    /// <summary>Resting this long on another part slides an open popout along to it: passing over one doesn't.</summary>
    static readonly TimeSpan SlideDelay = TimeSpan.FromMilliseconds(120);

    readonly INotchWindowService notch;
    /// <summary>The window the parts' popouts are in.</summary>
    readonly NotchPopout popout;
    /// <summary>The wide plate either side of the notch, on a platform with one; nothing until Settings widens it.</summary>
    readonly TopPlate? plate;
    /// <summary>How far from the top the notch's window is placed, which a plate keeping the top for itself moves (see <see cref="NotchTop"/>).</summary>
    readonly NotchTop top;
    /// <summary>Where the closed notch's black was last, from the middle of the notch: what the plate is laid out from.</summary>
    (double Left, double Right)? blackEnds;
    /// <summary>A popout is rolling back up, and the plate above it stays joined to it until it has.</summary>
    bool rollingUp;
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
    ILiveView? live;
    string? shownKey;
    /// <summary>What the open panel's neck was built from (see <see cref="BuildNeck"/>).</summary>
    string? neckKey;
    /// <summary>The part whose popout is open, or null while the open panel is the notch's own (or nothing's open).</summary>
    Dropped? dropped;
    /// <summary>What the notch itself shows while a popout is open under it: the closed notch, or for a moment the volume.</summary>
    ILiveView? resting;
    /// <summary>What <see cref="resting"/> was built from, as <see cref="shownKey"/> is for what's live.</summary>
    string? restingKey;
    /// <summary>The volume or brightness is on the notch over an open popout.</summary>
    bool restingHud;
    /// <summary>How wide what dropped down is, to join it again when the notch above it changes.</summary>
    double droppedWidth;
    int joinToken;
    int slideToken;
    bool dragging;
    /// <summary>Files are being dragged over the notch, and the drop tab offers these targets besides its own.</summary>
    IReadOnlyList<IFileDropTarget>? dropTargets;
    /// <summary>Files are being dragged onto a tab that takes every drop itself (the Converter's), which was showing.</summary>
    IFileDropTarget? droppingStraightTo;
    bool pinnedByUser;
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
        INotchWindowFactory windows,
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
        IEnumerable<INotchAttention> attentions,
        NotchTop top)
    {
        this.top = top;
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
        this.popout = new NotchPopout(windows, notch.DisplayId, services.GetService<IPointerPresence>());
        this.popout.PointerChanged += this.OnPopoutPointer;
        if (services.GetService<ITopPlateWindows>() is { } plateWindows)
            this.plate = new TopPlate(plateWindows, settings, dispatcher, services.GetService<IPresentationMode>(), notch.DisplayId, this.dressings, this.OnPlatePressed, this.OnPlateRested, this.OnPlatePointer,
                this.OnPointer, this.OnTapped, this.OnPlateHoldsNotch);
    }

    /// <summary>Opens Settings. Set by <see cref="Notches"/>, from the app, which owns the window.</summary>
    public Action? OpenSettings { get; set; }

    /// <summary>The display this notch is on; null for the primary display.</summary>
    public string? DisplayId => this.notch.DisplayId;

    /// <summary>The tabs this platform has.</summary>
    public IReadOnlyList<NotchTabInfo> AvailableTabs => this.chips.AvailableTabs();

    /// <summary>The tabs that can be opened: every one this platform has, on the strip or in All tabs.</summary>
    IReadOnlyList<NotchTabInfo> UsableTabs => this.AvailableTabs is { Count: > 0 } tabs ? tabs : [HostTabs.AllTabs];

    /// <summary>The favourites on the strip, in their order: usable ones only. Can be none: All tabs is always there.</summary>
    IReadOnlyList<NotchTabInfo> StripTabs
    {
        get
        {
            var usable = this.UsableTabs;
            return this.settings.StripTabs
                .Select(name => usable.FirstOrDefault(t => t.Id == name))
                .OfType<NotchTabInfo>()
                .ToList();
        }
    }

    /// <summary>Puts a tab on the strip, or takes it off (back to All tabs). The strip holds <see cref="AppSettings.MaxStripTabs"/>.</summary>
    void ToggleStrip(string tab)
    {
        // Only tabs that can be opened here count towards the limit: a favourite this platform lost doesn't hold a place.
        var usable = this.UsableTabs.Select(t => t.Id).ToHashSet();
        var strip = this.settings.StripTabs.Where(usable.Contains).ToList();
        if (strip.Remove(tab))
            this.settings.StripTabs = strip;
        else if (strip.Count < AppSettings.MaxStripTabs)
            this.settings.StripTabs = strip.Append(tab).ToList();
    }

    /// <summary>The pointer is over the notch, as far as anything can tell.</summary>
    bool IsPointerOver => (this.notch.IsPointerOver && !this.pointerAway) || this.popout.IsPointerOver
        // The closed notch the plate holds, while its own window is away.
        || this.plate?.IsPointerOverNotch == true
        // Along the plate to another widget: only a popout stays for that, not the notch's own panel.
        || (this.dropped != null && this.plate?.IsPointerOver == true);

    /// <summary>The notch should stay open even when the pointer leaves.</summary>
    bool IsPinned => this.pinnedByUser || this.resizing || this.dragging || this.behaviours.Any(b => b.HoldsOpen(this));

    // ---------------------------------------------------------------------------------------------
    // INotch: what chips ask of this notch
    // ---------------------------------------------------------------------------------------------

    bool INotch.IsOpen => this.mode == Mode.Panel;

    string INotch.Tab => this.tab;

    View? INotch.Body => this.OpenBody;

    /// <summary>The open tab's view, in the notch's panel or a popout.</summary>
    View? OpenBody => this.live switch
    {
        PanelView panel => panel.Body,
        PopoutView popped => popped.Body,
        _ => null
    };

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
            this.UpdatePlate();
        };

        this.On<EventHandler<FileDragEventArgs>>(h => this.fileDrop.DragEnter += h, h => this.fileDrop.DragEnter -= h, (_, e) => this.OnDragEnter(e));
        this.On<EventHandler<FileDragEventArgs>>(h => this.fileDrop.DragOver += h, h => this.fileDrop.DragOver -= h, (_, e) =>
        {
            // Over the plate the drop targets are in the panel below, not under the pointer yet.
            if (this.dropTargets != null && IsNotchWindow(e.Window) && e.Window != this.plate?.Window)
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
            this.On<EventHandler>(h => dressing.Changed += h, h => dressing.Changed -= h, (_, _) => this.dispatcher.Dispatch(this.OnPlateChanged));
        foreach (var attention in this.attentions)
            this.On<EventHandler>(h => attention.Changed += h, h => attention.Changed -= h, (_, _) => this.dispatcher.Dispatch(this.OnPeekChanged));
        this.behaviours = this.chips.NotchBehaviours();
        foreach (var behaviour in this.behaviours)
            behaviour.Attach(this);

        this.On<EventHandler<string>>(h => this.settings.Changed += h, h => this.settings.Changed -= h, (_, key) => this.OnSettingChanged(key));

        this.ScheduleTick();

        this.notch.HorizontalPosition = this.settings.NotchPosition(this.DisplayId);
        this.UpdateDraggable();
        // Kept as what's showing, as every later render keeps it: the plate measures the black from it, and it's ticked.
        var first = this.BuildPeek();
        this.live = first;
        await this.notch.ShowAsync(first, this.ConfigurePeek);
        this.shownKey = this.Key();
        if (this.services.GetService<IPresentationMode>() is { } presentation)
            this.On<EventHandler>(h => presentation.Changed += h, h => presentation.Changed -= h, (_, _) => this.dispatcher.Dispatch(this.OnPlateChanged));
        this.OnPlateChanged();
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
        // A star in All tabs: its tiles and the strip change in place, rather than the whole panel built again.
        else if (key is nameof(AppSettings.StripTabs) && this.mode == Mode.Panel && this.live is PanelView { Body: AllTabsView all } panel)
        {
            var strip = this.StripTabs;
            all.ShowStrip(strip.Select(t => t.Id).ToList());
            panel.ShowStrip(strip, null, this.pinnedByUser);
        }
        // The strip changes.
        else if (key is nameof(AppSettings.StripTabs) or nameof(AppSettings.TabStripAtBottom) && this.mode == Mode.Panel)
            _ = this.RenderAsync();
        else if (key is nameof(AppSettings.NotchPositionLocked))
            this.UpdateDraggable();
        else if (key is nameof(AppSettings.NotchPositions) && !this.notch.IsDragging)
        {
            this.notch.HorizontalPosition = this.settings.NotchPosition(this.DisplayId);
            this.UpdatePlate();
        }
        else if (key is nameof(AppSettings.TopPlateWidths) or nameof(AppSettings.TopPlateStyles) or nameof(AppSettings.TopPlateWidgets) or nameof(AppSettings.TopPlateIsMenuBar) or nameof(AppSettings.TopPlateKeepsWindowsClear))
            this.OnPlateChanged();
        else if (key is nameof(AppSettings.NotchLeftWidth) or nameof(AppSettings.NotchRightWidth) or nameof(AppSettings.NotchWidthsLocked) or nameof(AppSettings.NotchExtraHeight) or nameof(AppSettings.StandInCameraHeight) or nameof(AppSettings.StandInMinWidth))
            this.PreviewSize();
        // The panel picks the change up on closing.
        else if (key is nameof(AppSettings.PeekItems) or nameof(AppSettings.ClickToOpen))
        {
            if (key is nameof(AppSettings.PeekItems))
                this.RefreshPeekSources();
            if (this.mode == Mode.Peek)
                _ = this.RenderAsync();
        }
    }

    /// <summary>A drag or drop over this notch's own window or its popout's, not another display's notch or Settings.</summary>
    bool IsNotchWindow(Window? window) => window != null && (window == this.notch.Window || window == this.popout.Window || window == this.plate?.Window);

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
        this.popout.Dispose();
        this.plate?.Dispose();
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

            // Dropped down from a place on a display that's no longer the same: put away rather than moved.
            if (this.dropped != null)
            {
                this.restingKey = null;
                this.Show(Mode.Peek);
            }
            this.shownKey = null;
            this.reseat = true;
            // A camera notch may have come or gone with the display: only a plain one can be moved.
            this.UpdateDraggable();
            await this.RenderAsync();
            // Off screen while the plate holds the closed notch: it comes out for the panel by itself.
            if (!this.disposed && this.notch.IsVisible)
                await this.notch.ShowAsync();
            this.UpdatePlate();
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
            ?? (this.dropTargets != null && e.Window != this.plate?.Window && this.LiveDropView?.TargetAt(e.Position) is { } id ? targets.FirstOrDefault(t => t.Id == id) : null)
            ?? targets.FirstOrDefault();
        this.dropTargets = null;
        this.droppingStraightTo = null;
        target?.Drop(paths, this);
        this.ScheduleClose();
    }

    /// <summary>The tab files dragged over the notch open, which draws the drop targets (the tray's).</summary>
    string? DropTab => this.chips.Tabs.FirstOrDefault(t => t.Options.IsDropTab)?.Id;

    IDropTargetsView? LiveDropView => this.OpenBody as IDropTargetsView;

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
        // Over an open popout the notch is still the notch: a click on it opens it, however it usually opens.
        if (this.dropped == null && (!this.OpensOnClick || this.mode == Mode.Panel))
            return;

        this.dispatcher.Dispatch(() =>
        {
            var now = this.time.GetUtcNow();
            var pressed = now - this.buttonPressedAt < ButtonClickGuard || now - this.partPressedAt < ButtonClickGuard;
            if (!pressed && (this.dropped != null || this.mode != Mode.Panel))
                this.OpenByPointer(this.dropped?.TabBefore ?? this.tab);
        });
    }

    void OnButtonPressed() => this.buttonPressedAt = this.time.GetUtcNow();

    /// <summary>
    /// A part was clicked: its popout drops down under it, or goes away if it was the one open. However the notch opens,
    /// and from the open panel's neck too. A part that acts itself (the red dot of a screen recording stops it) does so.
    /// </summary>
    void OnPartPressed(NotchItem item)
    {
        if (item.PeekPressed())
        {
            this.partPressedAt = this.time.GetUtcNow();
            return;
        }
        // Settings can have every click open the last tab, whichever icon it landed on.
        if (!this.settings.PeekIconsOpenTheirTab)
        {
            if (this.OpensOnClick && this.mode != Mode.Panel && item.Tab != null)
            {
                this.partPressedAt = this.time.GetUtcNow();
                this.OpenByPointer(this.tab);
            }
            return;
        }
        if (this.dropped is { FromPlate: false } open && open.Item == item)
        {
            this.partPressedAt = this.time.GetUtcNow();
            this.Show(Mode.Peek);
        }
        else if (this.DropDown(item))
        {
            this.partPressedAt = this.time.GetUtcNow();
            this.services.GetService<GuideMarks>()?.Mark(GuideService.OpenStep);
        }
    }

    /// <summary>With a popout open, resting on another part slides it along to that one, as menus do.</summary>
    void OnPartRested(NotchItem item)
    {
        var token = ++this.slideToken;
        if (this.dropped == null || (!this.dropped.FromPlate && this.dropped.Item == item))
            return;
        this.dispatcher.DispatchDelayed(SlideDelay, () =>
        {
            if (token == this.slideToken && !this.disposed && this.dropped != null && this.notch.IsPointerOver)
                this.DropDown(item);
        });
    }

    /// <summary>
    /// Drops a part's popout down under it: its own, or the tab it opens. With that tab turned off, a close cousin's
    /// (Processes for the System readings), else the notch's last tab. False for a part with nothing to drop down.
    /// </summary>
    bool DropDown(NotchItem item)
    {
        return this.ClosedNotch?.CentreOf(item) is { } centre && this.DropDown(item, this.Middle + centre, fromPlate: false);
    }

    /// <summary>The same for a widget on the plate beside the notch.</summary>
    bool DropDownFromPlate(NotchItem item)
        => this.plate?.CentreOf(item) is { } centre && this.DropDown(item, centre, fromPlate: true);

    bool DropDown(NotchItem item, double centre, bool fromPlate)
    {
        string tab;
        if (item.Tab is { } own)
        {
            var usable = this.UsableTabs;
            string?[] wanted = [own, this.chips.Tab(own)?.Options.Cousin];
            tab = wanted.OfType<string>().FirstOrDefault(t => t == NotchTabInfo.AllTabsId || usable.Any(u => u.Id == t)) ?? this.NotchTab;
        }
        else if (this.OwnPopout(item) != null)
            tab = $"popout/{item.Id}";
        else
            return false;

        this.dropped = new Dropped(item, centre, this.NotchTab, fromPlate);
        this.tab = tab;
        this.tabBeforePop = null;
        this.pinnedByUser = false;
        // Called off: the hover that was about to open the notch, and a close the last popout was about to have.
        ++this.hoverToken;
        this.chips.Tab(tab)?.Options.OnOpen?.Invoke(this.services);
        Usage.Screen($"popout/{item.Id}");
        this.Show(Mode.Panel);
        return true;
    }

    /// <summary>Drops down the popout of the part with this item's id, as a click on it does; false when it isn't showing.</summary>
    public bool DropDown(string item) => this.items.FirstOrDefault(i => i.Id == item) is { } found && (this.DropDown(found) || this.DropDownFromPlate(found));

    // ---------------------------------------------------------------------------------------------
    // The plate beside the notch
    // ---------------------------------------------------------------------------------------------

    /// <summary>Something that changes the notch's own shape as well: whether there's a solid plate either side of it.</summary>
    void OnPlateChanged()
    {
        this.UpdatePlate();
        this.OnPeekChanged();
        this.RefreshPeekSources();
    }

    /// <summary>The plate follows the notch: laid out again from where its black is now, when that or anything on it changed.</summary>
    void UpdatePlate()
    {
        if (this.plate == null || this.disposed)
            return;
        if (this.ClosedNotch is { } closed)
            this.blackEnds = closed.BlackEnds;
        // Nothing to peek at: just the camera, which the plate then meets.
        else if (this.mode == Mode.Peek && this.dropped == null)
            this.blackEnds = null;
        var camera = this.Cutout.Width / 2;
        var (left, right) = this.blackEnds ?? (-camera, camera);
        var middle = this.Middle;
        this.plate.Update(this.items, new Rect(middle + left, this.plate.ClearTop, right - left, this.PeekHeight), this.notch.DisplaySize, this.notch.Window);
        this.KeepAtTop();
        this.dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(400), this.KeepAtTop);
        if (this.dropped == null && !this.rollingUp)
            this.plate.SetOpen(this.mode == Mode.Panel, null);
        this.ScheduleTick();
    }

    /// <summary>
    /// Keeps the notch at the very top when the plate has the top of the display to itself, and the work area the notch's
    /// window is placed from starts below it. Looked at again a moment after the plate's placed: the system moves the work
    /// area once it has heard.
    /// </summary>
    void KeepAtTop()
    {
        if (this.top.Options is not { } options || this.plate == null || this.disposed)
            return;
        var margin = this.top.Margin - this.plate.TopInset;
        if (Math.Abs(options.TopMargin - margin) < 0.5)
            return;
        options.TopMargin = margin;
        // Placed again where it is along the top, from the new margin.
        this.notch.HorizontalPosition = this.notch.HorizontalPosition;
    }

    /// <summary>A widget was clicked: it acts itself, or its popout drops down under it, or goes away if it was the one open.</summary>
    void OnPlatePressed(NotchItem item)
    {
        if (item.WidgetPressed())
            return;
        if (this.dropped is { FromPlate: true } open && open.Item == item)
            this.Show(Mode.Peek);
        else if (this.DropDownFromPlate(item))
            this.services.GetService<GuideMarks>()?.Mark(GuideService.OpenStep);
    }

    /// <summary>With a popout open, resting on a widget slides it along to that one, from the notch's parts too.</summary>
    void OnPlateRested(NotchItem item)
    {
        var token = ++this.slideToken;
        if (this.dropped == null || (this.dropped.FromPlate && this.dropped.Item == item))
            return;
        this.dispatcher.DispatchDelayed(SlideDelay, () =>
        {
            if (token == this.slideToken && !this.disposed && this.dropped != null && this.plate?.IsPointerOver == true)
                this.DropDownFromPlate(item);
        });
    }

    void OnPlatePointer(bool over)
    {
        if (this.dropped == null)
            return;
        if (over)
            ++this.hoverToken;
        else
            this.ScheduleClose();
    }

    /// <summary>What the plate is showing and where, for DevFlow.</summary>
    public string DescribePlate() => (this.plate?.Describe() ?? "not on this platform") + $" | notch window {(this.notch.IsVisible ? "on screen" : "away")}";

    /// <summary>The plate holds the closed notch (see <see cref="TopPlate.HoldsNotch"/>), and the notch's own window is only for the panel.</summary>
    bool OneBar => this.plate?.HoldsNotch == true;

    /// <summary>Hides the notch's window once it's done with, and calls off one about to go when it's wanted again.</summary>
    int awayToken;

    /// <summary>
    /// Where the middle of the notch is along its display, in points: where its window is, or, while the plate holds the
    /// closed notch and that window is away, where it would be.
    /// </summary>
    double Middle
    {
        get
        {
            if (!this.OneBar && this.notch.Frame is { Width: > 0 } frame)
                return frame.Center.X;
            var width = this.ClosedNotch?.Wings.Width ?? this.Cutout.Width;
            return TopPlateLayout.NotchMiddle(this.notch.DisplaySize.Width, this.notch.HorizontalPosition, width, this.HasHardwareCutout);
        }
    }

    /// <summary>
    /// The plate started or stopped holding the closed notch (it went aside, full screen came, it was made narrower): the
    /// closed notch is drawn again where it now goes. An open panel is left alone, and goes there as it folds away.
    /// </summary>
    void OnPlateHoldsNotch()
    {
        if (this.disposed)
            return;
        this.UpdateDraggable();
        if (this.dropped != null)
        {
            this.restingKey = null;
            _ = this.RefreshRestingAsync();
        }
        else if (this.mode == Mode.Peek)
        {
            this.shownKey = null;
            _ = this.RenderAsync();
        }
    }

    /// <summary>The closed notch where it's drawn: in the plate's middle while that holds it, else in the notch's own window.</summary>
    async Task ShowClosedAsync(PeekView? peek)
    {
        if (this.plate != null && this.OneBar)
        {
            var middle = this.Middle;
            var top = this.plate.Frame.Y;
            if (peek != null)
            {
                var (left, right) = peek.BlackEnds;
                var wings = peek.Wings;
                this.plate.ShowNotch(peek, new Rect(middle + left, top, right - left, this.PeekHeight), new Thickness(-wings.LeftInset, 0, -wings.RightInset, 0));
            }
            else
            {
                var camera = this.Cutout.Width;
                this.plate.ShowNotch(null, new Rect(middle - camera / 2, top, camera, this.PeekHeight), new Thickness(0));
            }
            _ = this.PutNotchWindowAwayAsync();
            return;
        }
        this.plate?.ShowNotch(null, Rect.Zero, new Thickness(0));
        await this.ShowInNotchWindowAsync(peek, this.ConfigurePeek);
        this.TrimMorph(peek);
    }

    /// <summary>Puts something in the notch's own window, bringing the window back first if the plate had the notch.</summary>
    async Task ShowInNotchWindowAsync(View? content, Action<NotchView> configure)
    {
        ++this.awayToken;
        await this.notch.SetContentAsync(content, configure);
        if (!this.notch.IsVisible && !this.disposed)
            await this.notch.ShowAsync();
    }

    /// <summary>
    /// Takes the notch's window off screen while the plate holds the closed notch. After the open panel or the volume it
    /// folds back to the closed notch first, as it always has, so it closes onto the one the plate draws in the same place.
    /// </summary>
    async Task PutNotchWindowAwayAsync()
    {
        if (!this.notch.IsVisible)
            return;
        var token = ++this.awayToken;
        try
        {
            if (this.notch.Content is PanelView or HudView)
            {
                await this.notch.SetContentAsync(this.BuildPeek(), this.ConfigurePeek);
                await Task.Delay(TimeSpan.FromMilliseconds(NotchoHosting.MorphDuration));
            }
            if (token == this.awayToken && this.OneBar && !this.disposed)
                this.notch.Hide();
        }
        catch (Exception ex)
        {
            this.logger.LogError(ex, "The notch's window couldn't fold away into the plate");
        }
    }

    /// <summary>The shortcut for what's under the plate: aside until it's pressed again. A popout under it goes away first.</summary>
    public void TogglePlateAside()
    {
        if (this.dropped != null)
            this.Show(Mode.Peek);
        this.plate?.ToggleAside();
    }

    /// <summary>The tabs of the widgets there was no room for on the plate.</summary>
    IReadOnlyList<string> PlateLeftOut => this.plate?.LeftOut.Select(i => i.Tab).OfType<string>().Distinct().ToList() ?? [];

    /// <summary>Moves the plate aside, or back, for DevFlow.</summary>
    public void SetPlateAside(bool aside) => this.plate?.SetAside(aside);

    /// <summary>The closed notch as it shows now: by itself, over a popout, or as the open panel's neck.</summary>
    PeekView? ClosedNotch => (this.dropped != null ? this.resting : this.live) switch
    {
        PeekView peek => peek,
        PanelView { Neck: PeekView neck } => neck,
        _ => null
    };

    /// <summary>The notch's own tab, whatever popped open or dropped down since.</summary>
    string NotchTab => this.dropped?.TabBefore ?? this.tabBeforePop ?? this.tab;

    PopoutPart? OwnPopout(NotchItem item) => item.Popout(new PopoutHost(
        () =>
        {
            if (item.Tab is { } tab)
                this.OpenInNotch(tab);
        },
        () =>
        {
            if (this.dropped?.Item == item)
                this.Show(Mode.Peek);
        }));

    /// <summary>The pointer came onto the popout, which calls off a close, or left it.</summary>
    void OnPopoutPointer(bool over)
    {
        ++this.slideToken;
        if (over)
            ++this.hoverToken;
        else
            this.ScheduleClose();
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
    void UpdateDraggable() => this.notch.IsDraggable = this.Movable && this.mode != Mode.Panel && !this.OneBar;

    void ScheduleClose(TimeSpan? delay = null)
    {
        var token = ++this.hoverToken;
        this.dispatcher.DispatchDelayed(delay ?? HoverCloseDelay, () =>
        {
            if (token == this.hoverToken && !this.IsPointerOver && !this.IsPinned && this.mode == Mode.Panel)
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
    /// Folds the panel back to the peek, pinned or not, for a window that opens where it was (Settings, where the head can't put it over the panel).
    /// Hovering opens it again as usual, once the pointer has had a moment to get to the new window.
    /// </summary>
    public void FoldAway()
    {
        this.pinnedByUser = false;
        if (this.mode == Mode.Panel)
        {
            this.foldedAt = this.time.GetUtcNow();
            this.Show(Mode.Peek);
        }
    }

    /// <summary>Opens the panel on a tab and keeps it open until unpinned.</summary>
    public void OpenPinned(string tab)
    {
        this.pinnedByUser = true;
        this.Open(tab);
    }

    void Open(string tab)
    {
        // Already showing, dropped down from its part: it stays there (a countdown that finished under its own popout),
        // drawn again for whatever it was opened to show.
        if (this.dropped != null && this.tab == tab)
        {
            _ = this.RenderAsync();
            return;
        }
        this.OpenInNotch(tab);
    }

    void OpenInNotch(string tab)
    {
        this.dropped = null;
        // The tab was turned off, or the platform lost it (a camera unplugged), since it was last open. Any
        // other tab opens, on the strip or not: one that isn't shows at the end of the strip while it's open.
        var usable = this.UsableTabs;
        if (tab != NotchTabInfo.AllTabsId && usable.All(t => t.Id != tab))
            tab = (this.StripTabs.FirstOrDefault() ?? usable[0]).Id;
        this.tab = tab;
        this.tabBeforePop = null;
        // The launcher is a way to a tab, not one to come back to.
        if (tab != NotchTabInfo.AllTabsId)
            this.settings.LastTab = tab;
        // The tab fetches what it shows, or goes back to its start (the calendar to today).
        this.chips.Tab(tab)?.Options.OnOpen?.Invoke(this.services);
        // A chip's tour shown the first time its tab opens.
        this.services.GetService<TourService>()?.TabOpened(tab);
        // A tab the person opened, not one that popped open on its own (a new song).
        if (!this.popping)
        {
            Usage.Screen($"tab/{tab}");
            // All tabs' Recently used: the tabs the person went to, so not the launcher, nor one that popped open.
            if (tab != NotchTabInfo.AllTabsId)
                this.settings.RecentTabs = RecentTabList.Used(this.settings.RecentTabs, tab);
        }
        this.Show(Mode.Panel);
    }

    void ShowHud(HudKind kind)
    {
        if (this.mode == Mode.Panel && this.dropped == null)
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
        if (this.dropped != null)
        {
            // A popout has no sliders, and the notch above it is free: there, as with nothing open.
            this.hudKind = kind;
            this.restingHud = true;
            if (this.resting is HudView over)
                over.Show(kind);
            else
                this.RefreshNeck();
        }
        else if (this.mode == Mode.Hud && this.live is HudView hud)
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
            if (token != this.hudToken)
                return;
            if (this.mode == Mode.Hud)
                this.Show(Mode.Peek);
            else if (this.restingHud)
            {
                this.restingHud = false;
                this.RefreshNeck();
            }
        });
    }

    void Show(Mode next)
    {
        // Opening and folding away sound, when asked for: not for a pop-open (a new song), which comes and goes by itself.
        var popped = this.popping || this.tabBeforePop != null;
        if (this.settings.NotchSounds && !popped && (next == Mode.Panel) != (this.mode == Mode.Panel))
            this.PlaySound(next == Mode.Panel ? OpenSound : CloseSound);

        // A pop-open folding away hands the user's own tab back.
        if (next != Mode.Panel && this.tabBeforePop is { } restore)
        {
            this.tab = restore;
            this.tabBeforePop = null;
        }
        // So does a popout going away.
        if (next != Mode.Panel && this.dropped is { } was)
        {
            this.tab = was.TabBefore;
            this.dropped = null;
        }
        this.mode = next;
        this.UpdateDraggable();
        if (this.dropped == null)
            this.plate?.SetOpen(next == Mode.Panel, null);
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
        // A part's own popout isn't the tab: it's built again by its item's key (see OnPeekChanged).
        var own = this.live is PopoutView { OwnKey: not null };
        if (this.mode == Mode.Peek || (this.mode == Mode.Panel && this.tab == tab && !own))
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
        else if (this.dropped is { } open && this.live is PopoutView { OwnKey: { } built } && built != open.Item.Key)
            _ = this.RenderAsync();
        this.RefreshNeck();
        this.UpdatePlate();
        this.ScheduleTick();
    }

    /// <summary>The open panel hangs from the closed notch, or a popout is open under it: either way it follows what that would show now.</summary>
    void RefreshNeck()
    {
        if (this.dropped != null && this.live is PopoutView)
            _ = this.RefreshRestingAsync();
        if (this.mode == Mode.Panel && this.live is PanelView panel && this.PeekKey != this.neckKey)
            panel.Neck = this.BuildNeck();
    }

    string ClosedKey => $"peek|{this.previewingSize}|{this.PeekKey}|{Ui.ClosedFill.Serialize()}";

    string HudKey => $"hud|{this.SizeKey}|{Ui.ClosedFill.Serialize()}";

    string Key() => this.mode switch
    {
        Mode.Peek => this.ClosedKey,
        Mode.Hud => this.HudKey,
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
    string PeekKey => $"{this.SizeKey}|{String.Join(',', this.settings.PeekItems)}|{this.settings.ClickToOpen}|{String.Join('|', this.PeekItems().Select(i => i.Key))}|{String.Join('|', this.dressings.Select(d => d.Key))}|{String.Join('|', this.attentions.Select(a => a.Key))}|{this.BesidePlate}";

    /// <summary>A solid plate carries on either side of the notch, which then only shows its dip below it.</summary>
    bool BesidePlate => this.plate?.IsWanted == true && this.settings.TopPlateStyle(this.DisplayId) == TopPlateStyle.Solid;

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
        // The popout went: what the notch went on showing above it is what's live again.
        if (this.dropped == null && this.live is PopoutView gone)
        {
            gone.Dispose();
            this.live = this.resting;
            this.shownKey = this.restingKey;
            this.resting = null;
            this.restingKey = null;
            this.restingHud = false;
            if (this.mode == Mode.Panel)
                await this.popout.HideAsync(roll: false);
            else
                _ = this.RollUpAsync(this.live as PeekView);
        }
        if (this.dropped is { } from)
        {
            await this.RenderPopoutAsync(from);
            return;
        }
        // Once this is drawn, whatever it is: the plate goes by how wide the closed notch came out.
        this.dispatcher.Dispatch(this.UpdatePlate);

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
                await this.ShowClosedAsync(peek);
                break;

            case Mode.Hud:
                var hud = this.BuildHud();
                this.live = hud;
                await this.ShowInNotchWindowAsync(hud, this.ConfigurePeek);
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
                    // Away while the plate held the closed notch: back as that first, to grow out of it as it always has.
                    if (!this.notch.IsVisible)
                        await this.ShowInNotchWindowAsync(this.BuildPeek(), this.ConfigurePeek);
                    await this.ShowInNotchWindowAsync(panel, this.ConfigurePanel);
                }
                this.reseat = false;
                // A tab that wants to know once it's on screen (a fresh teleprompter goes back to where the script is).
                if (body is IShownView shown)
                    WhenLoaded(body, shown.Shown);
                break;
        }
    }

    /// <summary>
    /// Shows the open part's popout under it: built afresh, or in place of what another part (or the same one, before
    /// something changed) had there. The notch above is left as it is, and kept up to date on its own.
    /// </summary>
    async Task RenderPopoutAsync(Dropped open)
    {
        var current = this.live as PopoutView;
        if (current == null)
        {
            // What the notch shows now stays there, when that's the closed notch; an open panel or a HUD gives way to it.
            var closed = this.live is PeekView && this.shownKey != null;
            if (!closed)
                (this.live as IDisposable)?.Dispose();
            this.resting = closed ? this.live : null;
            this.restingKey = closed ? this.shownKey : null;
            this.controlsShowPlay = null;
        }
        else
        {
            current.Dispose();
        }
        this.shownKey = null;
        // Before what hangs from it, which is shaped to it.
        await this.RefreshRestingAsync();

        var own = this.OwnPopout(open.Item);
        // It had only its own popout, and that has nothing left to show.
        if (own == null && open.Item.Tab == null)
        {
            this.live = current ?? this.resting;
            this.dispatcher.Dispatch(() =>
            {
                if (this.dropped == open)
                    this.Show(Mode.Peek);
            });
            return;
        }
        var body = own?.View ?? this.BuildBody();
        var width = own?.Width ?? this.Options?.Width?.Invoke(this.services) ?? Ui.PanelWidth;
        var (at, join) = this.PopoutPlace(open, width);
        var ownKey = own != null ? open.Item.Key : null;
        if (current != null && !this.reseat)
        {
            current.Show(body, width, ownKey);
            current.Join(join);
            this.JoinAbove(open, join);
            this.popout.MoveTo(at);
        }
        else
        {
            var view = new PopoutView();
            view.Show(body, width, ownKey);
            view.Join(join);
            this.live = view;
            this.JoinAbove(open, join);
            await this.popout.ShowAsync(view, at);
        }
        this.droppedWidth = width;
        this.reseat = false;
        this.ScheduleTick();
        if (body is IShownView shown)
            WhenLoaded(body, shown.Shown);
    }

    /// <summary>
    /// Shapes the notch on screen to a popout, or back. Its window gains or loses room for the curves either side of
    /// what's drawn, at once: morphing to it would drift the parts in and back out.
    /// </summary>
    async void JoinNotch(PeekView? notch, PopoutJoin? join)
    {
        if (notch == null)
            return;
        var token = ++this.joinToken;
        this.notch.AnimatesResize = false;
        notch.Join(join);
        // Joined, its parts coming and going are as instant; let go, the new size is only known once it's laid out, a
        // frame or two later.
        if (join != null)
            return;
        await Task.Delay(100);
        if (token == this.joinToken)
            this.notch.AnimatesResize = true;
    }

    /// <summary>
    /// Shapes what a popout hangs from to it: the notch, or with a solid plate either side the whole of it, whose ends it's
    /// joined to. Under an island it hangs from nothing, and the notch is left as it is.
    /// </summary>
    void JoinAbove(Dropped open, PopoutJoin? join)
    {
        var notch = this.resting as PeekView;
        if (this.plate?.IsSolid == true)
        {
            notch?.PaintOpen(true);
            this.plate.SetOpen(true, join);
        }
        else
            this.JoinNotch(notch, open.FromPlate ? null : join);
    }

    void LetGoAbove(PeekView? notch)
    {
        this.JoinNotch(notch, null);
        if (this.mode == Mode.Peek)
            notch?.PaintOpen(false);
        this.plate?.SetOpen(this.mode == Mode.Panel, null);
    }

    /// <summary>The popout went: it rolls up into the notch, which is the closed notch again once it has.</summary>
    async Task RollUpAsync(PeekView? notch)
    {
        this.rollingUp = true;
        try
        {
            if (await this.popout.HideAsync(roll: true) && this.dropped == null)
                this.LetGoAbove(notch);
        }
        catch (Exception ex)
        {
            this.logger.LogError(ex, "A popout couldn't roll up");
        }
        finally
        {
            this.rollingUp = false;
        }
    }

    /// <summary>
    /// Where the popout's window goes: hanging from the notch under its part, kept on the display and on the part's own side
    /// of the camera (see <see cref="TopPlateLayout.Popout"/>), or of the notch's middle without one. And how the two join.
    /// </summary>
    (Point At, PopoutJoin? Join) PopoutPlace(Dropped open, double width)
    {
        var size = this.notch.DisplaySize;
        var middle = this.Middle;
        var camera = this.Cutout.Width;
        var notch = new Rect(middle - camera / 2, this.OneBar ? this.plate!.Frame.Y : this.notch.Frame.Y, camera, this.PeekHeight);
        if (this.plate?.IsUp == true && (open.FromPlate || this.plate.IsSolid))
        {
            var solid = this.plate.IsSolid;
            var bar = this.plate.Frame;
            var below = TopPlateLayout.Popout(new Rect(0, 0, size.Width, size.Height), notch, bar, open.Centre, width, solid ? TopPlateStyle.Solid : TopPlateStyle.Islands);
            if (!solid)
                return (below, null);
            var ends = TopPlateLayout.Join(bar.X, bar.Right, below.X, width);
            return (new Point(below.X - PopoutView.Room(ends.Left), below.Y), ends);
        }
        var at = TopPlateLayout.Popout(new Rect(0, 0, size.Width, size.Height), notch, notch, open.Centre, width, TopPlateStyle.Solid);
        var (left, right) = (this.resting as PeekView)?.BlackEnds ?? (-camera / 2, camera / 2);
        var join = TopPlateLayout.Join(middle + left, middle + right, at.X, width);
        return (new Point(at.X - PopoutView.Room(join.Left), at.Y), join);
    }

    /// <summary>The notch itself, above an open popout: built again only when what it shows has changed.</summary>
    async Task RefreshRestingAsync()
    {
        var key = this.restingHud ? this.HudKey : this.ClosedKey;
        if (key == this.restingKey)
            return;
        this.restingKey = key;
        try
        {
            if (this.restingHud)
            {
                var hud = this.BuildHud();
                this.resting = hud;
                await this.ShowInNotchWindowAsync(hud, this.ConfigurePeek);
                this.TrimMorph(hud);
            }
            else
            {
                var peek = this.BuildPeek();
                this.resting = peek;
                // Its ends may be somewhere else now (a part came or went): joined again as they are.
                if (this.dropped is { } open && this.live is PopoutView hanging)
                {
                    var (at, join) = this.PopoutPlace(open, this.droppedWidth);
                    if (this.plate?.IsSolid == true)
                        peek?.PaintOpen(true);
                    else if (!open.FromPlate)
                        peek?.Join(join);
                    this.plate?.SetOpen(true, join);
                    hanging.Join(join);
                    this.popout.MoveTo(at);
                }
                await this.ShowClosedAsync(peek);
            }
        }
        catch (Exception ex)
        {
            this.logger.LogError(ex, "The notch couldn't render over a popout");
            this.restingKey = null;
        }
    }

    HudView BuildHud() => new(this.hudKind, this.Cutout.Width, this.settings.NotchLeftWidth, this.settings.NotchRightWidth, this.settings.NotchWidthsLocked, this.PeekMinWidth, this.PeekHeight, this.controls);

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
        return PeekView.Create(cutout.Width, this.settings.NotchLeftWidth, this.settings.NotchRightWidth, this.settings.NotchWidthsLocked, this.PeekMinWidth, this.PeekHeight, keepEmpty, this.PeekItems(), this.settings.ClickToOpen, this.OnButtonPressed, this.OnPartPressed, this.OnPartRested, dress, attention, this.BesidePlate ? TopPlateLayout.Dip : PeekView.CornerRadius);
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

    TabOptions? Options => this.chips.Tab(this.tab)?.Options;

    /// <summary>
    /// Puts the current tab into a panel. The controls are only built again when the play button comes or
    /// goes (a tab with its own, like Media's) or a slider is turned on or off, so a tab switch leaves their
    /// sliders alone.
    /// </summary>
    void ShowIn(PanelView panel, View body)
    {
        var options = this.Options;
        var showPlay = options?.HasOwnPlayButton != true;
        var controls = showPlay != this.controlsShowPlay ? new ControlsBar(this.media, this.controls, showPlay, this.settings.ShowVolumeSlider, this.settings.ShowBrightnessSlider) : null;
        this.controlsShowPlay = showPlay;
        var width = options?.Width?.Invoke(this.services) ?? Ui.PanelWidth;
        var strip = this.StripTabs;
        // Opened from All tabs and not a favourite: it joins the end of the strip while it's showing.
        var visiting = this.tab != NotchTabInfo.AllTabsId && strip.All(t => t.Id != this.tab) ? this.UsableTabs.FirstOrDefault(t => t.Id == this.tab) : null;
        panel.Show(this.tab, strip, visiting, body, controls, width, this.PanelHeight, options?.ResizeBy != null, this.pinnedByUser, this.settings.TabStripAtBottom);
    }

    // ---------------------------------------------------------------------------------------------
    // Panel height
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// The panel's height below the neck on this display, or null to fit each tab: one height for every
    /// tab, so the strip stays put as tabs change. Not a tab with a size of its own (the Teleprompter's), which
    /// grows the panel for itself, as it does sideways. Never taller than the display has room for now.
    /// </summary>
    double? PanelHeight => this.Options?.ResizeBy != null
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

    View BuildBody() => this.tabs.Build(this.tab, new TabHost(() => this.OpenSettings?.Invoke(), () => _ = this.RenderAsync(), this.FoldAway, this.dropTargets)
    {
        Usable = this.UsableTabs,
        OpenTab = this.OpenInNotch,
        ToggleStrip = this.ToggleStrip,
        LeftOut = this.PlateLeftOut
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
        (this.dropped != null && (this.resting is PeekView { TicksEverySecond: true } || this.live is PopoutView { OwnKey: not null, Body: ILiveView })) ||
        this.plate?.NeedsSeconds == true ||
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
        if (this.dropped != null)
            this.resting?.Tick();
        this.plate?.Tick();
        this.UpdatePlate();
        this.KeepAtTop();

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
        var onPlate = this.plate?.IsWanted == true ? TopPlate.Picked(this.settings.TopPlateWidgets, this.items).Select(p => p.Item) : [];
        foreach (var item in this.PeekItems().Union(onPlate))
            item.Refresh(this);
    }

    static DateTimeOffset NextMinute(DateTimeOffset now)
        => new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0, now.Offset).AddMinutes(1);
}

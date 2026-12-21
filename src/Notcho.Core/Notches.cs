using Shiny;
using Shiny.Maui.Controls.Desktop.Notch;
using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Views;

namespace Notcho;

/// <summary>
/// The notches: one <see cref="NotchController"/> for each display the notch is on (the primary display
/// unless Settings picks others), made and let go of as displays come and go or the choice changes. And
/// what's done once however many there are: starting the chips and the shared services, and asking the chips'
/// refreshes on a clock.
/// </summary>
/// <remarks>Registered as itself: Shiny's generator would otherwise register it only by its interfaces.</remarks>
[Singleton(AsSelf = true)]
public sealed class Notches : INotches
{
    /// <summary>A display change arrives as a burst of notifications; act once it settles.</summary>
    static readonly TimeSpan ScreensSettleDelay = TimeSpan.FromMilliseconds(400);

    readonly IServiceProvider services;
    readonly INotchWindowFactory factory;
    readonly AppSettings settings;
    readonly IPlatformShell shell;
    readonly IDispatcher dispatcher;
    readonly TimeProvider time;
    readonly SystemControlsService controls;
    readonly ChipRegistry chips;
    readonly List<NotchController> notches = [];
    /// <summary>For the shortcut that moves the top plates aside; null on a head that can't watch one.</summary>
    readonly IGlobalKey? keys;

    /// <summary>The shortcut's owner with <see cref="IGlobalKey"/>.</summary>
    const string AsideKeyOwner = "TopPlate.Aside";

    Action? openSettings;
    bool started;
    bool reconciling;
    bool reconcileQueued;
    int screensToken;

    public Notches(
        IServiceProvider services,
        INotchWindowFactory factory,
        AppSettings settings,
        IPlatformShell shell,
        IDispatcher dispatcher,
        TimeProvider time,
        SystemControlsService controls,
        ChipRegistry chips,
        IEnumerable<IGlobalKey> keys)
    {
        this.keys = services.GetService<ITopPlateWindows>() == null ? null : keys.FirstOrDefault(k => k.CanWatchShortcuts);
        this.services = services;
        this.factory = factory;
        this.settings = settings;
        this.shell = shell;
        this.dispatcher = dispatcher;
        this.time = time;
        this.controls = controls;
        this.chips = chips;
    }

    /// <summary>Opens Settings. Set by the app, which owns the window; every notch's gear calls it.</summary>
    public Action? OpenSettings
    {
        get => this.openSettings;
        set
        {
            this.openSettings = value;
            foreach (var notch in this.notches)
                notch.OpenSettings = value;
        }
    }

    /// <summary>Opens Settings on a page, by its id. Set by the app.</summary>
    public Action<string>? OpenSettingsPage { get; set; }

    /// <summary>The tabs this platform has.</summary>
    public IReadOnlyList<NotchTabInfo> AvailableTabs => this.chips.AvailableTabs();

    /// <summary>The displays connected now, the primary first.</summary>
    public IReadOnlyList<NotchDisplay> Displays => this.factory.GetDisplays();

    /// <summary>How deep the closed notch on a display is (the primary, for null); 0 when there's none on it.</summary>
    public double ClosedHeight(string? displayId)
    {
        var primary = this.Displays.FirstOrDefault(d => d.IsPrimary)?.Id;
        return this.notches.FirstOrDefault(n => (n.DisplayId ?? primary) == (displayId ?? primary))?.PeekHeight ?? 0;
    }

    /// <summary>Displays came or went, and the notches have caught up. Settings lists them again.</summary>
    public event EventHandler? DisplaysChanged;

    /// <summary>
    /// The connected displays the notch is on: those picked in Settings, or the primary display when none
    /// of them is connected (or none was ever picked), so there's always a notch somewhere.
    /// </summary>
    public static IReadOnlyList<NotchDisplay> Chosen(IReadOnlyList<NotchDisplay> displays, IReadOnlyList<string> picked)
    {
        var chosen = displays.Where(d => picked.Contains(d.Id)).ToList();
        if (chosen.Count > 0)
            return chosen;
        return displays.Where(d => d.IsPrimary).Take(1).ToList();
    }

    /// <summary>The plate's list before it's set: the closed notch's items that are tiles, in Settings' order, then the tiles on by default.</summary>
    public static IReadOnlyList<string> PlateDefaults(IReadOnlyList<NotchItem> items, IReadOnlyList<string> peek)
        => items.Where(i => i.PlateSettingsOrder != null && i.PeekSettingsOrder != null && peek.Contains(i.Id)).OrderBy(i => i.PeekSettingsOrder)
            .Concat(items.Where(i => i.PlateOnByDefault).OrderBy(i => i.PlateSettingsOrder))
            .Select(i => i.Id).Distinct().ToList();

    public async Task StartAsync()
    {
        if (this.started)
            return;
        this.started = true;

        // Chips first: their settings loaded and migrated, their background work started (what a Notcho that quit
        // too soon left changed put back first of all), before any notch is built.
        await this.chips.StartAsync();
        this.settings.DefaultStripTabs = this.chips.DefaultStrip();
        this.settings.AllTabIds = this.chips.Tabs.Select(t => t.Id).ToList();
        var items = this.chips.Items();
        this.settings.PlateDefaults = peek => PlateDefaults(items, peek);

        this.controls.Start();
        this.ScheduleClock();

        this.shell.ScreensChanged += (_, _) => this.OnScreensChanged();
        this.settings.Changed += (_, key) =>
        {
            if (key == nameof(AppSettings.NotchDisplays))
                _ = this.ReconcileAsync();
            else if (key is nameof(AppSettings.TopPlateAsideKey) or nameof(AppSettings.TopPlateWidths))
                this.WatchAsideKey();
        };
        if (this.keys != null)
            this.keys.Changed += (_, e) => this.OnKey(e);
        this.WatchAsideKey();
        // The menu bar hidden before the plates go up, where the plate is to take its place.
        this.services.GetService<PlateMenuBar>()?.Start();

        await this.ReconcileAsync();
    }

    /// <summary>Folds every open panel back to its peek, pinned or not (see <see cref="NotchController.FoldAway"/>).</summary>
    /// <summary>A panel is open on any notch.</summary>
    public bool IsPanelOpen => this.notches.Any(n => ((INotch)n).IsOpen);

    public void FoldAway()
    {
        foreach (var notch in this.notches)
            notch.FoldAway();
    }

    /// <summary>Opens the primary display's panel (or the first notch's) on a tab, pinned.</summary>
    public void OpenPinned(string tab)
    {
        var primary = this.Displays.FirstOrDefault(d => d.IsPrimary)?.Id;
        var notch = this.notches.FirstOrDefault(n => n.DisplayId == primary) ?? this.notches.FirstOrDefault();
        notch?.OpenPinned(tab);
    }

    /// <summary>
    /// Drops down the popout of a part of the closed notch, by its item's id, on the primary display (or the first notch):
    /// false when that part isn't showing.
    /// </summary>
    public bool DropDown(string item)
    {
        var primary = this.Displays.FirstOrDefault(d => d.IsPrimary)?.Id;
        var notch = this.notches.FirstOrDefault(n => n.DisplayId == primary) ?? this.notches.FirstOrDefault();
        return notch?.DropDown(item) == true;
    }

    /// <summary>Watches the shortcut only while there's a plate wider than the notch for it to move.</summary>
    void WatchAsideKey()
    {
        if (this.keys == null)
            return;
        var isWide = Chosen(this.Displays, this.settings.NotchDisplays).Any(d => this.settings.TopPlateWidth(d.Id) > 0);
        if (isWide && KeyShortcuts.Normalise(this.settings.TopPlateAsideKey) is { } shortcut)
            this.keys.Watch(AsideKeyOwner, shortcut);
        else
            this.keys.Stop(AsideKeyOwner);
    }

    void OnKey(GlobalKeyEventArgs e)
    {
        if (e.Owner != AsideKeyOwner || e.Event != GlobalKeyEvent.Down)
            return;
        foreach (var notch in this.notches)
            notch.TogglePlateAside();
    }

    /// <summary>What each notch's plate shows and where, for DevFlow.</summary>
    public string DescribePlates() => String.Join("\n", this.notches.Select(n => $"{n.DisplayId ?? "primary"}: {n.DescribePlate()}"));

    /// <summary>Moves every notch's plate aside, or back, for DevFlow.</summary>
    public void SetPlatesAside(bool aside)
    {
        foreach (var notch in this.notches)
            notch.SetPlateAside(aside);
    }

    /// <summary>The shortcut pressed, for DevFlow.</summary>
    public void TogglePlatesAside() => this.OnKey(new GlobalKeyEventArgs(AsideKeyOwner, GlobalKeyEvent.Down));

    /// <summary>Opens Settings, on a chip's page when one is given (a tab's "Add ... in Settings").</summary>
    void INotches.OpenSettings(string? page)
    {
        if (page == null)
            this.openSettings?.Invoke();
        else
            this.OpenSettingsPage?.Invoke(page);
    }

    void OnScreensChanged()
    {
        var token = ++this.screensToken;
        this.dispatcher.DispatchDelayed(ScreensSettleDelay, async () =>
        {
            if (token != this.screensToken)
                return;
            await this.ReconcileAsync();
            this.WatchAsideKey();
            this.DisplaysChanged?.Invoke(this, EventArgs.Empty);
        });
    }

    /// <summary>
    /// A notch on every chosen display and nowhere else: the ones on displays that went, or were turned
    /// off, close; the ones on displays newly chosen start. One at a time, like a render.
    /// </summary>
    async Task ReconcileAsync()
    {
        if (this.reconciling)
        {
            this.reconcileQueued = true;
            return;
        }

        this.reconciling = true;
        try
        {
            do
            {
                this.reconcileQueued = false;
                await this.ReconcileOnceAsync();
            }
            while (this.reconcileQueued);
        }
        finally
        {
            this.reconciling = false;
        }
    }

    async Task ReconcileOnceAsync()
    {
        var displays = this.Displays;
        // No display listed at all (a platform that can't say): one notch on the primary, as before.
        IReadOnlyList<string?> wanted = displays.Count == 0
            ? [null]
            : Chosen(displays, this.settings.NotchDisplays).Select(d => (string?)d.Id).ToList();

        var leaving = this.notches.Where(n => !wanted.Contains(n.DisplayId)).ToList();
        foreach (var notch in leaving)
        {
            this.notches.Remove(notch);
            notch.Dispose();
        }

        var arriving = wanted.Where(id => this.notches.All(n => n.DisplayId != id)).ToList();
        foreach (var id in arriving)
        {
            var (window, top) = NotchTop.Create(this.services, this.factory, id);
            var notch = ActivatorUtilities.CreateInstance<NotchController>(this.services, window, top);
            notch.OpenSettings = this.openSettings;
            this.notches.Add(notch);
            await notch.StartAsync();
        }
    }

    /// <summary>Once a minute, whatever the notches are doing: each chip's refreshes that are due (the calendar, the forecast, the tasks).</summary>
    void ScheduleClock()
    {
        this.dispatcher.DispatchDelayed(TimeSpan.FromMinutes(1), () =>
        {
            this.chips.RefreshDue(this.time.GetUtcNow());
            this.ScheduleClock();
        });
    }
}

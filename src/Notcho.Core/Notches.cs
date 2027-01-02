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
        ChipRegistry chips)
    {
        this.services = services;
        this.factory = factory;
        this.settings = settings;
        this.shell = shell;
        this.dispatcher = dispatcher;
        this.time = time;
        this.controls = controls;
        this.chips = chips;
    }

    /// <summary>Opens the Settings window on a page (null: as last left), for what no notch's panel can show. Set by the app, which owns it.</summary>
    public Action<string?>? OpenSettingsWindow { get; set; }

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
        // A favourite of a tab that's since become a part of another is its host's, written once so Settings ▸ Tabs agrees.
        var strip = this.settings.StripTabs;
        var leads = NotchTabInfo.Leads(strip, this.chips.AvailableTabs());
        if (!leads.SequenceEqual(strip))
            this.settings.StripTabs = leads;
        var items = this.chips.Items();
        this.settings.PlateDefaults = peek => PlateDefaults(items, peek);

        this.controls.Start();
        this.ScheduleClock();

        this.shell.ScreensChanged += (_, _) => this.OnScreensChanged();
        this.settings.Changed += (_, key) =>
        {
            if (key == nameof(AppSettings.NotchDisplays))
                _ = this.ReconcileAsync();
        };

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
        this.Main?.OpenPinned(tab);
    }

    /// <summary>Every drop target whose tab (if it takes drops on one) this head has.</summary>
    public IReadOnlyList<IFileDropTarget> DropTargets
    {
        get
        {
            var tabs = this.AvailableTabs;
            return this.chips.DropTargets().Where(t => t.TakesDropsOn == null || tabs.Any(a => a.Id == t.TakesDropsOn)).ToList();
        }
    }

    /// <summary>Files handed to a target as a drop on the primary display's notch would be.</summary>
    public void Drop(IFileDropTarget target, IReadOnlyList<string> paths)
    {
        if (this.Main is { } main)
            target.Drop(paths, main);
    }

    /// <summary>Opens All tabs on the primary display's notch (or the first), or folds it away if it's open there: the shortcut's.</summary>
    public void ToggleMenu()
    {
        this.Main?.ToggleMenu();
    }

    /// <summary>Shows the open menu and its strip with this many favourites, made up and never saved, to see how a long list looks (DevFlow).</summary>
    internal void PreviewFavourites(int count)
    {
        foreach (var notch in this.notches)
            notch.PreviewFavourites(count);
    }

    /// <summary>Opens each panel on a page of Settings, where it can be there (DevFlow).</summary>
    internal void ShowPanelSettings(string page)
    {
        foreach (var notch in this.notches)
            notch.OpenSettingsPage(page);
    }

    /// <summary>What keeps each notch's panel open (DevFlow).</summary>
    internal string DescribeHolds() => String.Join(" | ", this.notches.Select(n => n.DescribeHolds()));

    /// <summary>Presses each panel's pin (DevFlow).</summary>
    internal void PressPin()
    {
        foreach (var notch in this.notches)
            notch.TogglePin();
    }

    /// <summary>Presses each open panel's list button, or Keep the list here (DevFlow).</summary>
    internal void PressPanelList(bool keep)
    {
        foreach (var notch in this.notches)
            notch.PressList(keep);
    }

    /// <summary>
    /// Opens Settings, on a page when one is given (a tab's "Add ... in Settings"), else Notcho's own as last left: in the
    /// primary display's panel, or the first notch's, which hands on to the window what it can't show.
    /// </summary>
    void INotches.OpenSettings(string? page)
    {
        if (this.Main is not { } notch)
            this.OpenSettingsWindow?.Invoke(page);
        else if (page == null)
            notch.OpenNotchoSettings();
        else
            notch.OpenSettingsPage(page);
    }

    /// <summary>The primary display's notch, or the first; null before any is made.</summary>
    NotchController? Main
    {
        get
        {
            var primary = this.Displays.FirstOrDefault(d => d.IsPrimary)?.Id;
            return this.notches.FirstOrDefault(n => n.DisplayId == primary) ?? this.notches.FirstOrDefault();
        }
    }

    void OnScreensChanged()
    {
        var token = ++this.screensToken;
        this.dispatcher.DispatchDelayed(ScreensSettleDelay, async () =>
        {
            if (token != this.screensToken)
                return;
            await this.ReconcileAsync();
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
            var notch = ActivatorUtilities.CreateInstance<NotchController>(this.services, this.factory.Create(id));
            notch.OpenSettingsWindow = page => this.OpenSettingsWindow?.Invoke(page);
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

using Notcho.Chips;
using Microsoft.Extensions.Logging;
using Notcho.Deck;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Services.Deck;

namespace Notcho.Views;

/// <summary>
/// What a tab needs from wherever it's shown - the notch's panel, or a desktop widget - beyond the
/// services it reads.
/// </summary>
/// <param name="OpenSettings">Opens Settings, from a tab's "Add ... in Settings" when its chip has no page of its own.</param>
/// <param name="Rebuild">Builds the tab again (the Calendar tab, on a new day picked).</param>
/// <param name="FoldAway">Folds the notch's panel away (the Capture tab, before a capture); nothing on the desktop.</param>
/// <param name="DropTargets">Files are being dragged over the notch: the targets offered besides the drop tab's own.</param>
public sealed record TabHost(Action OpenSettings, Action Rebuild, Action FoldAway, IReadOnlyList<IFileDropTarget>? DropTargets = null)
{
    /// <summary>Every tab that can be opened, for All tabs.</summary>
    public IReadOnlyList<NotchTabInfo> Usable { get; init; } = [];

    /// <summary>Opens a tab (All tabs' tiles, the Capture tab's new capture).</summary>
    public Action<string> OpenTab { get; init; } = _ => { };

    /// <summary>Puts a tab on the strip or takes it off (All tabs' stars).</summary>
    public Action<string> ToggleStrip { get; init; } = _ => { };

    /// <summary>Something was done from All tabs: the panel folds away unless it's pinned.</summary>
    public Action Done { get; init; } = () => { };

    /// <summary>All tabs' search takes the keyboard at once: opened from the closed notch's button or the shortcut.</summary>
    public bool ReadyToType { get; init; }
}

/// <summary>
/// Builds a tab's body, says when it should be built again, and refreshes what it shows from the network:
/// shared by the notch's panel and the desktop widgets (see <see cref="DesktopWidgets"/>). Every tab is a chip's;
/// All tabs, the launcher, is Notcho's own.
/// </summary>
[Singleton]
public sealed class TabFactory
{
    readonly AppSettings settings;
    readonly ChipRegistry chips;
    /// <summary>For each tab's own services, and All tabs' strings.</summary>
    readonly IServiceProvider services;

    public TabFactory(AppSettings settings, ChipRegistry chips, IServiceProvider services)
    {
        this.settings = settings;
        this.chips = chips;
        this.services = services;
    }

    /// <summary>Whether a tab can be a desktop widget: not the ones tied to the notch itself (files dropped on it, the camera behind it).</summary>
    public bool CanBeWidget(string tab) => this.chips.Tab(tab)?.Options.CanBeWidget == true;

    public View Build(string tab, TabHost host)
    {
        if (tab == NotchTabInfo.AllTabsId)
        {
            var strip = this.settings.StripTabs.Where(n => host.Usable.Any(t => t.Id == n)).ToList();
            var recent = RecentTabList.Showing(this.settings.RecentTabs, host.Usable);
            var actions = this.Actions();
            var notches = this.services.GetRequiredService<INotches>();
            var kit = new PeekKit(() => { }, clickToOpen: false);
            var tabs = host.Usable.Select(t => new MenuTab(t, this.About(t.Id), this.Keywords(t.Id), this.SettingsPageOf(t.Id))).ToList();
            var pages = this.chips.SettingsPages().Where(p => p.IsShown).Select(p => new AskPage(p.Id, p.Title, p.Keywords)).ToList();
            return new AllTabsView(
                new MenuContent(tabs, strip, recent.Select(t => t.Id).ToList(), this.Now(kit), kit, actions, pages),
                new MenuActions(host.OpenTab, host.ToggleStrip, page => notches.OpenSettings(page == "" ? null : page), result => this.Do(result, actions, host.Done)),
                this.services.GetService<Shiny.Maui.Controls.QuickEntry.IQuickEntryService>(),
                this.services.GetRequiredService<AllTabsViewLocalized>(),
                host.ReadyToType);
        }

        var registration = this.chips.Tab(tab) ?? throw new InvalidOperationException($"No running chip has a {tab} tab.");
        var chipHost = new ChipTabHost(() => this.OpenSettings(registration.ChipId, host.OpenSettings), host.Rebuild, host.FoldAway) { OpenTab = host.OpenTab, DropTargets = host.DropTargets };
        return registration.Build(this.services, chipHost);
    }

    string About(string tab) => this.chips.Tab(tab)?.Options.About(this.services) ?? "";

    string Keywords(string tab) => this.chips.Tab(tab)?.Options.Keywords(this.services) ?? "";

    string? SettingsPageOf(string tab) => this.chips.Tab(tab) is { } registration ? this.chips.SettingsPageOf(registration.ChipId) : null;

    /// <summary>Everything that can be done from the menu: the Deck's catalogue, or without the Deck the chips' own.</summary>
    IReadOnlyList<DeckAction> Actions()
        => this.services.GetServices<IActionCatalog>().FirstOrDefault() is { } catalog
            ? catalog.Actions.ToList()
            : this.chips.DeckSources.OrderBy(s => s.Order).SelectMany(s => s.Actions).ToList();

    /// <summary>
    /// What's going on now, as the closed notch would show it whatever's turned on there: what always shows itself (a
    /// recording, a share, a download) and what takes turns at the right end (the countdown, a meeting, the weather).
    /// </summary>
    IReadOnlyList<(NotchItem Item, PeekPart Part)> Now(PeekKit kit)
        => this.chips.Items()
            .Where(i => i.IsAvailable && (i.AlwaysInPeek || i.RightEndPriority != null))
            .OrderByDescending(i => i.RightEndPriority ?? int.MaxValue)
            .Select(i => (Item: i, Part: i.Peek(kit)))
            .Where(n => n.Part != null)
            .Select(n => (n.Item, n.Part!))
            .ToList();

    /// <summary>
    /// Does what was asked for in the menu, as a key on the Deck would. The panel folds away first: what's done may be to
    /// the window in front, or a picture of the screen.
    /// </summary>
    void Do(MenuResult result, IReadOnlyList<DeckAction> actions, Action done)
    {
        if (actions.FirstOrDefault(a => a.Id == result.Id) is not { } action)
            return;
        Usage.Action($"menu/{action.Id}");
        done();
        var key = new DeckKey { Id = "menu", ActionId = action.Id, Parameters = result.Parameters };
        this.services.GetRequiredService<IDispatcher>().DispatchDelayed(FoldTime, async () =>
        {
            try
            {
                await action.Run(key, CancellationToken.None);
            }
            catch (Exception ex)
            {
                this.services.GetRequiredService<ILogger<TabFactory>>().LogWarning(ex, "The menu couldn't do {Action}", action.Id);
                this.services.GetRequiredService<IPlatformShell>().ShowAlert(this.services.GetRequiredService<AllTabsViewLocalized>().Failed, ex.Message);
            }
        });
    }

    /// <summary>How long the panel takes to be out of the way.</summary>
    static readonly TimeSpan FoldTime = TimeSpan.FromMilliseconds(300);

    /// <summary>A tab's "Add ... in Settings": Settings on its chip's page, or as last left for a chip without one.</summary>
    void OpenSettings(string chipId, Action openSettings)
    {
        if (this.chips.SettingsPageOf(chipId) is { } page)
            this.services.GetRequiredService<INotches>().OpenSettings(page);
        else
            openSettings();
    }

    /// <summary>
    /// Calls <paramref name="changed"/> whenever what the tab shows changes, so it can be built again, until
    /// disposed. Tabs that sample by the second (System, Processes) tick in place instead.
    /// </summary>
    public IDisposable Watch(string tab, Action changed)
    {
        var watch = new Subscriptions();
        foreach (var (service, subscribe) in this.chips.Tab(tab)?.Options.RebuildOnEvents ?? [])
            watch.Add(subscribe(this.services.GetRequiredService(service), (_, _) => changed()));
        return watch;
    }

    /// <summary>
    /// Fetches what the tab shows from the network where it's stale: asked every minute while it shows.
    /// Each service decides what's stale, so asking more often fetches no more.
    /// </summary>
    public void Refresh(string tab)
    {
        foreach (var service in this.chips.Tab(tab)?.Options.RefreshWhileShownServices ?? [])
            _ = ((IRefreshable)this.services.GetRequiredService(service)).RefreshAsync(CancellationToken.None);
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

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
    /// <summary>Opens a tab (the Capture tab's new capture).</summary>
    public Action<string> OpenTab { get; init; } = _ => { };

    /// <summary>Opens a page of Settings by its id, in the panel where it can be; null on the desktop, which has only the window.</summary>
    public Action<string>? OpenPage { get; init; }
}

/// <summary>
/// Builds a tab's body, says when it should be built again, and refreshes what it shows from the network:
/// shared by the notch's panel and the desktop widgets (see <see cref="DesktopWidgets"/>). Every tab is a chip's. It makes
/// the open panel's menu too (see <see cref="PanelMenu"/>).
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
            // Nothing to open at all: the list beside it is empty too.
            return new ContentView();
        }

        var registration = this.chips.Tab(tab) ?? throw new InvalidOperationException($"No running chip has a {tab} tab.");
        var chipHost = new ChipTabHost(() => this.OpenSettings(registration.ChipId, host), host.Rebuild, host.FoldAway) { OpenPage = page => this.OpenPage(page, host), OpenTab = host.OpenTab, DropTargets = host.DropTargets, InPanel = host.OpenPage != null };
        return registration.Build(this.services, chipHost);
    }

    /// <summary>The open panel's menu: the list of tabs, and the search.</summary>
    /// <param name="usable">Every tab that can be opened.</param>
    /// <param name="openSettings">Opens a page of Settings the search found, by its id.</param>
    /// <param name="toggleSettings">The gear: the open tab's settings, or back to the tab.</param>
    /// <param name="done">Something was done from it: the panel folds away unless it's pinned.</param>
    internal PanelMenu Menu(IReadOnlyList<NotchTabInfo> usable, Action<string> open, Action<string> toggleFavourite, Action<string> openSettings, Action toggleSettings, Action togglePin, Action done)
    {
        var tabs = usable.Where(t => t.Id != NotchTabInfo.AllTabsId).Select(t => new MenuTab(t, this.About(t.Id), this.Keywords(t.Id), this.PageOf(t.Id)?.Id)).ToList();
        var actions = new Lazy<IReadOnlyList<DeckAction>>(this.Actions);
        var pages = new Lazy<IReadOnlyList<AskPage>>(() => SettingsPage.CoreAskPages(this.services.GetRequiredService<SettingsPageLocalized>(), this.services.GetRequiredService<NotchoPlate>().IsSupported)
            .Concat(this.chips.SettingsPages().Where(p => p.IsShown).Select(p => new AskPage(p.Id, p.Title, p.Keywords)))
            .ToList());
        return new PanelMenu(
            new MenuContent(tabs, actions, pages),
            new MenuActions(open, toggleFavourite, openSettings, toggleSettings, result => this.Do(result, actions.Value, done), togglePin),
            this.services.GetService<Shiny.Maui.Controls.QuickEntry.IQuickEntryService>(),
            this.services.GetRequiredService<PanelMenuLocalized>());
    }

    string About(string tab) => this.chips.Tab(tab)?.Options.About(this.services) ?? "";

    string Keywords(string tab) => this.chips.Tab(tab)?.Options.Keywords(this.services) ?? "";

    /// <summary>A tab's chip's page in Settings, made fresh: its first, or the one asked for. Null for none.</summary>
    ChipSettingsPage? PageOf(string tab, string? page = null) => this.chips.Tab(tab) is { } registration ? this.chips.PageOf(registration.ChipId, page) : null;

    /// <summary>The page of Settings a tab's gear opens: null for a tab whose chip has none.</summary>
    internal string? SettingsPageOf(string tab) => this.PageOf(tab)?.Id;

    /// <summary>A page of Settings is the tab's chip's, and can show in the tab's place in the panel.</summary>
    internal bool HasPanelSettings(string tab, string page) => this.PageOf(tab, page)?.ShowsInPanel == true;

    /// <summary>A page of a tab's settings, to show in its place in the panel: only one that <see cref="HasPanelSettings"/>.</summary>
    internal PanelSettings BuildSettings(string tab, string pageId, Page window, double scrolled, Action<double> rebuild, Action<string> showPage, Action back)
    {
        var page = this.PageOf(tab, pageId) ?? throw new InvalidOperationException($"{tab} has no {pageId} settings.");
        var shown = this.chips.SettingsPages().Where(p => p.IsShown).Select(p => p.Id).ToList();
        var permissions = this.chips.PermissionsOn(page.Id, shown).Where(p => p.IsSupported).ToList();
        var name = this.chips.AvailableTabs().FirstOrDefault(i => i.Id == tab)?.Name ?? page.Title;
        return new PanelSettings(page, name, permissions, window, scrolled, rebuild, showPage, this.services.GetRequiredService<INotches>().OpenSettings, back, this.services.GetRequiredService<PanelMenuLocalized>());
    }

    /// <summary>Everything that can be done from the menu: the Deck's catalogue, or without the Deck the chips' own.</summary>
    IReadOnlyList<DeckAction> Actions()
        => this.services.GetServices<IActionCatalog>().FirstOrDefault() is { } catalog
            ? catalog.Actions.ToList()
            : this.chips.DeckSources.OrderBy(s => s.Order).SelectMany(s => s.Actions).ToList();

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
                this.services.GetRequiredService<IPlatformShell>().ShowAlert(this.services.GetRequiredService<PanelMenuLocalized>().Failed, ex.Message);
            }
        });
    }

    /// <summary>How long the panel takes to be out of the way.</summary>
    static readonly TimeSpan FoldTime = TimeSpan.FromMilliseconds(300);

    /// <summary>A page of Settings: in the panel where it can be, else in the Settings window.</summary>
    void OpenPage(string page, TabHost host)
    {
        if (host.OpenPage is { } open)
            open(page);
        else
            this.services.GetRequiredService<INotches>().OpenSettings(page);
    }

    /// <summary>A tab's "Add ... in Settings": its settings in the panel where they can be, else Settings on its chip's page, or as last left for a chip without one.</summary>
    void OpenSettings(string chipId, TabHost host)
    {
        if (this.chips.SettingsPageOf(chipId) is { } page)
            this.OpenPage(page, host);
        else
            host.OpenSettings();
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

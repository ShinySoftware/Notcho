using Microsoft.Extensions.Logging;
using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services.Deck;

namespace Notcho.Chips;

/// <summary>A chip that didn't start, and why.</summary>
public sealed record ChipFailure(string ChipId, Exception Error);

/// <summary>
/// Every chip the head added, and the ones running in this run. A chip whose settings won't load or whose start
/// throws is left out of the running set: its tab, deck actions and settings page are gone until the next launch,
/// while its place in saved settings (the strip, hidden tabs, deck layouts) is kept, so it comes back where it was.
/// </summary>
/// <remarks>Registered as itself: Shiny's generator would otherwise register it only by its interfaces.</remarks>
[Singleton(AsSelf = true)]
public sealed class ChipRegistry : IChipHost
{
    /// <summary>The whole quit gets this long, every chip together.</summary>
    static readonly TimeSpan StopDeadline = TimeSpan.FromSeconds(2);

    readonly IServiceProvider services;
    readonly IReadOnlyList<ChipDescriptor> all;
    readonly ChipStorage storage;
    readonly IPlatformShell shell;
    readonly ILogger<ChipRegistry> logger;
    readonly ChipRegistryLocalized l;
    readonly List<ChipDescriptor> running = [];
    readonly List<ChipFailure> failures = [];
    bool started;

    public ChipRegistry(IServiceProvider services, IEnumerable<ChipDescriptor> chips, ChipStorage storage, IPlatformShell shell, ILogger<ChipRegistry> logger, Notcho.Chips.ChipRegistryLocalized l)
    {
        this.l = l;
        this.services = services;
        this.all = chips.OrderBy(c => c.Order).ToList();
        this.storage = storage;
        this.shell = shell;
        this.logger = logger;
    }

    /// <summary>Every chip added, in the order the head added them.</summary>
    public IReadOnlyList<ChipDescriptor> All => this.all;

    /// <summary>The chips running in this run.</summary>
    public IReadOnlyList<ChipDescriptor> Running => this.running;

    public IReadOnlyList<ChipFailure> Failures => this.failures;

    /// <summary>A deck source's keys changed: the deck redraws.</summary>
    public event EventHandler? DeckChanged;

    /// <summary>Every running chip's tabs, in chip order.</summary>
    public IEnumerable<TabRegistration> Tabs => this.running.SelectMany(c => c.Tabs);

    /// <summary>False for a tab whose chip was added but isn't running; true for anything that isn't a chip's.</summary>
    public bool IsShown(string tabId)
        => this.Tab(tabId) != null || !this.all.Any(c => c.Tabs.Any(t => t.Id == tabId));

    public TabRegistration? Tab(string id) => this.Tabs.FirstOrDefault(t => t.Id == id);

    /// <summary>
    /// The tabs this platform has, in strip order: every running chip's, where it can show here (a camera, a contacts
    /// store). Named in the language Notcho shows.
    /// </summary>
    /// <remarks>A part's <see cref="NotchTabInfo.PartOf"/> is its host only while that's here and not a part itself.</remarks>
    public IReadOnlyList<NotchTabInfo> AvailableTabs()
    {
        var available = this.Tabs.Where(t => t.Options.IsAvailable(this.services)).ToList();
        var hosts = available.Where(t => t.Options.PartOf == null).Select(t => t.Id).ToHashSet();
        return available
            .Select(t => new NotchTabInfo(t.Id, t.Options.Symbol, t.Options.Name(this.services), t.Options.Group, t.Options.GroupOrder, t.Options.AboveFavourites,
                t.Options.PartOf is { } host && hosts.Contains(host) ? host : null, t.Options.PartName?.Invoke(this.services)))
            .ToList();
    }

    /// <summary>A new install's strip: every tab that asks to be on it, in the places they ask for.</summary>
    public IReadOnlyList<string> DefaultStrip()
        => this.Tabs.Where(t => t.Options.StripByDefault != null).OrderBy(t => t.Options.StripByDefault).Select(t => t.Id).ToList();

    /// <summary>Every running chip's items for the closed notch and the plate.</summary>
    public IReadOnlyList<NotchItem> Items() => this.Resolve<NotchItem>(c => c.Items);

    /// <summary>Every running chip's places for files dragged over the notch, in order.</summary>
    public IReadOnlyList<IFileDropTarget> DropTargets() => this.Resolve<IFileDropTarget>(c => c.DropTargets).OrderBy(t => t.Order).ToList();

    /// <summary>Every running chip's page in Settings, made fresh, in order.</summary>
    public IReadOnlyList<ChipSettingsPage> SettingsPages() => this.Resolve<ChipSettingsPage>(c => c.SettingsPages).OrderBy(p => p.Order).ToList();

    /// <summary>A chip's own page in Settings, or null for one without a page: where its tab's "Add ... in Settings" goes.</summary>
    public string? SettingsPageOf(string chipId) => this.PageOf(chipId)?.Id;

    /// <summary>A chip's own page in Settings, made fresh, or null for one without a page showing.</summary>
    /// <param name="pageId">One of its pages, for a chip with several; null for its first.</param>
    public ChipSettingsPage? PageOf(string chipId, string? pageId = null)
        => this.PagesOf(chipId).FirstOrDefault(p => pageId == null || p.Id == pageId);

    /// <summary>A chip's pages of Settings that show, made fresh, in its order.</summary>
    public IEnumerable<ChipSettingsPage> PagesOf(string chipId)
        => this.running
            .Where(c => c.Id == chipId)
            .SelectMany(c => c.SettingsPages)
            .Select(t => (ChipSettingsPage)this.services.GetRequiredService(t))
            .Where(p => p.IsShown);

    /// <summary>Every running chip's presentation steps, in order.</summary>
    public IReadOnlyList<IPresentationStep> PresentationSteps() => this.Resolve<IPresentationStep>(c => c.PresentationSteps).OrderBy(p => p.Order).ToList();

    IReadOnlyList<IPresentationStep> IChipHost.PresentationSteps => this.PresentationSteps();

    /// <summary>Every running chip's phone page modules, in chip order.</summary>
    public IReadOnlyList<Notcho.Deck.Modules.IDeckPageModule> DeckPages => this.Resolve<Notcho.Deck.Modules.IDeckPageModule>(c => c.DeckPages);

    /// <summary>Every chip has started or failed: the running set is final.</summary>
    public event EventHandler? Started;

    /// <summary>Every running chip's permissions, in order.</summary>
    public IReadOnlyList<IChipPermission> Permissions() => this.Resolve<IChipPermission>(c => c.Permissions).OrderBy(p => p.Order).ToList();

    /// <summary>Every running chip's <see cref="IUpdateBlocker"/>s: what an automatic update waits for.</summary>
    public IReadOnlyList<IUpdateBlocker> UpdateBlockers() => this.Resolve<IUpdateBlocker>(c => c.UpdateBlockers);

    /// <summary>
    /// The permissions Settings shows on one page, in order: on its chip's own page (<paramref name="pageId"/>) those that
    /// ask for it (<see cref="IChipPermission.OnChipPage"/>), and on General (a null page) every other, along with any whose
    /// chip's page isn't among <paramref name="shownPages"/>, so none goes missing.
    /// </summary>
    public IReadOnlyList<IChipPermission> PermissionsOn(string? pageId, IReadOnlyCollection<string> shownPages)
        => this.running
            .SelectMany(c => c.Permissions.Select(t => (Permission: (IChipPermission)this.services.GetRequiredService(t), Chip: c)))
            .Where(p => this.PermissionPage(p.Permission, p.Chip, shownPages) == pageId)
            .Select(p => p.Permission)
            .OrderBy(p => p.Order)
            .ToList();

    /// <summary>The page a permission shows on: its chip's first page showing, when it asks for it; else null, for General.</summary>
    string? PermissionPage(IChipPermission permission, ChipDescriptor chip, IReadOnlyCollection<string> shownPages)
        => permission.OnChipPage
            ? chip.SettingsPages.Select(t => ((ChipSettingsPage)this.services.GetRequiredService(t)).Id).FirstOrDefault(shownPages.Contains)
            : null;

    /// <summary>A notch's behaviours from every running chip: made for it, to be disposed with it.</summary>
    public IReadOnlyList<NotchBehaviour> NotchBehaviours()
        => this.running.SelectMany(c => c.Notches).Select(make => make(this.services)).ToList();

    List<T> Resolve<T>(Func<ChipDescriptor, IReadOnlyList<Type>> types)
        => this.running.SelectMany(types).Select(t => (T)this.services.GetRequiredService(t)).ToList();

    public IEnumerable<IDeckActionSource> DeckSources => this.running
        .SelectMany(c => c.DeckSources)
        .Select(t => (IDeckActionSource)this.services.GetRequiredService(t));

    /// <summary>
    /// Loads and migrates every chip's documents, then starts them phase by phase (chips within a phase together).
    /// A chip that fails either step stays out of the running set and is named in one alert.
    /// </summary>
    public async Task StartAsync(CancellationToken ct = default)
    {
        if (this.started)
            return;
        this.started = true;

        var loaded = new List<ChipDescriptor>();
        foreach (var chip in this.all)
        {
            var error = await this.TryAsync(() => this.storage.LoadAsync(chip, ct));
            if (error == null)
                loaded.Add(chip);
            else
                this.failures.Add(new ChipFailure(chip.Id, error));
        }

        // Before anything touches the desktop: what presentation mode left changed when Notcho last quit too soon goes
        // back, for every chip whose documents loaded. One that can't is no reason to leave its chip out.
        foreach (var step in loaded.SelectMany(c => c.PresentationSteps).Select(t => (IPresentationStep)this.services.GetRequiredService(t)))
            await this.TryAsync(() => step.PutBackLeftoversAsync(ct));

        var started = new HashSet<string>(loaded.Where(c => c.Lifecycles.Count == 0).Select(c => c.Id));
        foreach (var phase in Enum.GetValues<StartPhase>())
        {
            var inPhase = loaded.Where(c => c.Lifecycles.Any(l => l.Phase == phase) && this.failures.All(f => f.ChipId != c.Id)).ToList();
            var results = await Task.WhenAll(inPhase.Select(async chip =>
            {
                var lifecycles = chip.Lifecycles.Where(l => l.Phase == phase).Select(l => (IChipLifecycle)this.services.GetRequiredService(l.Service));
                var error = await this.TryAsync(async () =>
                {
                    foreach (var lifecycle in lifecycles)
                        await lifecycle.StartAsync(ct);
                });
                return (chip, error);
            }));
            foreach (var (chip, error) in results)
            {
                if (error == null)
                    started.Add(chip.Id);
                else
                    this.failures.Add(new ChipFailure(chip.Id, error));
            }
        }

        // A chip whose requirement didn't start (or was never added) can't run either; repeated, for chains.
        var missing = this.all.Where(c => started.Contains(c.Id) && c.Requires.Any(r => !started.Contains(r))).ToList();
        while (missing.Count > 0)
        {
            foreach (var chip in missing)
            {
                started.Remove(chip.Id);
                this.failures.Add(new ChipFailure(chip.Id, new InvalidOperationException($"Needs {String.Join(", ", chip.Requires.Where(r => !started.Contains(r)))}, which didn't start.")));
            }
            missing = this.all.Where(c => started.Contains(c.Id) && c.Requires.Any(r => !started.Contains(r))).ToList();
        }

        // Keep the head's order, not the order the phases finished in.
        this.running.AddRange(this.all.Where(c => started.Contains(c.Id) && this.failures.All(f => f.ChipId != c.Id)));
        foreach (var source in this.DeckSources)
            source.Changed += (_, _) => this.DeckChanged?.Invoke(this, EventArgs.Empty);

        this.storage.Started = true;
        if (this.failures.Count > 0)
            this.shell.ShowAlert(this.l.ChipsFailedTitle, String.Join("\n", this.failures.Select(f => $"{f.ChipId}: {f.Error.Message}")));
        this.IsStarted = true;
        this.Started?.Invoke(this, EventArgs.Empty);
    }

    public bool IsStarted { get; private set; }

    readonly Dictionary<(string Chip, Type Service), DateTimeOffset> nextRefresh = [];

    /// <summary>A backup was restored: each chip whose settings it changed is told, so its background work can follow.</summary>
    public Task SettingsRestoredAsync(IReadOnlyCollection<string> chipIds) => this.SettingsChangedAsync(chipIds, SettingsChangeReason.Restored);

    /// <summary>Settings came from another computer (Settings sync): each chip whose settings they changed is told, as after a restore.</summary>
    public Task SettingsSyncedAsync(IReadOnlyCollection<string> chipIds) => this.SettingsChangedAsync(chipIds, SettingsChangeReason.Synced);

    async Task SettingsChangedAsync(IReadOnlyCollection<string> chipIds, SettingsChangeReason reason)
    {
        var lifecycles = this.running
            .Where(c => chipIds.Contains(c.Id))
            .SelectMany(c => c.Lifecycles)
            .Select(l => (IChipLifecycle)this.services.GetRequiredService(l.Service));
        foreach (var lifecycle in lifecycles)
            await this.TryAsync(() => lifecycle.OnSettingsChangedAsync(new SettingsChange(reason)));
    }

    /// <summary>
    /// What a running chip is called, for a list of chips (Settings sync's): its first tab's name, else its first page's
    /// title in Settings, else its id.
    /// </summary>
    public string NameOf(string chipId)
    {
        var chip = this.running.FirstOrDefault(c => c.Id == chipId);
        if (chip == null)
            return chipId;
        if (chip.Tabs.Count > 0)
            return chip.Tabs[0].Options.Name(this.services);
        var page = chip.SettingsPages.Select(t => (ChipSettingsPage)this.services.GetRequiredService(t)).FirstOrDefault();
        return page?.Title ?? chipId;
    }

    /// <summary>Asks each running chip's refreshes that are due; called once a minute by the shared clock.</summary>
    public void RefreshDue(DateTimeOffset now)
    {
        var due = this.running
            .SelectMany(c => c.Refreshes.Select(r => (Key: (c.Id, r.Service), r.Every)))
            .Where(r => !this.nextRefresh.TryGetValue(r.Key, out var next) || now >= next)
            .ToList();
        foreach (var (key, every) in due)
        {
            this.nextRefresh[key] = now + every;
            _ = ((IRefreshable)this.services.GetRequiredService(key.Service)).RefreshAsync(CancellationToken.None);
        }
    }

    /// <summary>Stops every running chip, within <see cref="StopDeadline"/> for all of them together.</summary>
    public async Task StopAsync()
    {
        using var deadline = new CancellationTokenSource(StopDeadline);
        var stops = this.running
            .SelectMany(c => c.Lifecycles)
            .Select(l => (IChipLifecycle)this.services.GetRequiredService(l.Service))
            .Select(l => this.TryAsync(() => l.StopAsync(deadline.Token)));
        await Task.WhenAny(Task.WhenAll(stops), Task.Delay(StopDeadline));
    }

    async Task<Exception?> TryAsync(Func<Task> work)
    {
        try
        {
            await work();
            return null;
        }
        catch (Exception ex)
        {
            this.logger.LogError(ex, "A chip failed to start");
            return ex;
        }
    }
}

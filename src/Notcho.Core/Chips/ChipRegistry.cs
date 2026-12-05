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
[Singleton]
public sealed class ChipRegistry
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
    }

    readonly Dictionary<(string Chip, Type Service), DateTimeOffset> nextRefresh = [];

    /// <summary>A backup was restored: each chip whose settings it changed is told, so its background work can follow.</summary>
    public async Task SettingsRestoredAsync(IReadOnlyCollection<string> chipIds)
    {
        var lifecycles = this.running
            .Where(c => chipIds.Contains(c.Id))
            .SelectMany(c => c.Lifecycles)
            .Select(l => (IChipLifecycle)this.services.GetRequiredService(l.Service));
        foreach (var lifecycle in lifecycles)
            await this.TryAsync(() => lifecycle.OnSettingsChangedAsync(new SettingsChange(SettingsChangeReason.Restored)));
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

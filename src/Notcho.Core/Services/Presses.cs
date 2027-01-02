using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Shiny;
using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services.Deck;

namespace Notcho.Services;

/// <summary>
/// The one thing that watches keys for actions: every key and shortcut binding in <see cref="AppSettings.Bindings"/>
/// watched through <see cref="IGlobalKey"/> as the owner <c>Press.&lt;binding id&gt;</c>, while it's on and its action is
/// available and pressable, each down and up handed to its <see cref="DeckPress"/>, so <see cref="PressRules"/> decides
/// what the action is given. Core knows no chip: actions are found by id in the Deck's catalogue, or the chips' own
/// sources without it. Esc goes to every bound action's <see cref="DeckAction.Escape"/> once. What a chip's keys were
/// before bindings is carried over once at start (<see cref="PressesMigration"/>).
/// </summary>
[Singleton(AsSelf = true)]
public sealed class Presses : IPressBindings, IChipLifecycle
{
    public const string OwnerPrefix = PressBinding.OwnerPrefix;

    readonly AppSettings settings;
    readonly IGlobalKey? key;
    readonly IServiceProvider services;
    readonly IChipHost chips;
    readonly ILogger logger;
    readonly TimeProvider time;
    readonly IReadOnlyList<IPressMigration> migrations;
    /// <summary>The owners watched now, with the key each is watched on.</summary>
    readonly Dictionary<string, string> watching = [];
    /// <summary>Each binding's presses, by id, with the binding they were made for (made again when it changes).</summary>
    readonly Dictionary<string, (string Made, DeckPress Press)> presses = [];
    IReadOnlyList<PressBinding>? all;
    bool started;

    public Presses(AppSettings settings, IEnumerable<IGlobalKey> keys, IServiceProvider services, IChipHost chips, ILogger<Presses> logger, IEnumerable<IPressMigration> migrations, TimeProvider? time = null)
    {
        this.settings = settings;
        this.key = keys.FirstOrDefault();
        this.services = services;
        this.chips = chips;
        this.logger = logger;
        this.migrations = migrations.ToList();
        this.time = time ?? TimeProvider.System;
        settings.Changed += (_, name) =>
        {
            if (name != nameof(AppSettings.Bindings))
                return;
            this.all = null;
            this.Follow();
            this.Changed?.Invoke(this, EventArgs.Empty);
        };
    }

    public static string OwnerOf(string id) => PressBinding.OwnerOf(id);

    public IReadOnlyList<PressBinding> All => this.all ??= this.settings.Bindings.Select(PressBinding.Parse).OfType<PressBinding>().ToList();

    public event EventHandler? Changed;

    public bool HasKeys => this.key != null;

    public bool HasShortcuts => this.key is { CanWatchShortcuts: true };

    public IReadOnlyList<string> KeysHere => this.key?.Bindings ?? [];

    public bool IsTrusted => this.key?.IsTrusted == true;

    public bool DesktopBindsKeys => this.key?.DesktopBindsKeys == true;

    public void RequestTrust() => this.key?.RequestTrust();

    public string? DesktopTrigger(string id) => this.key?.DesktopTrigger(OwnerOf(id));

    public bool IsWatching(string id) => this.key?.Watched.ContainsKey(OwnerOf(id)) == true;

    public PressBinding? Add(MovedBinding moved)
    {
        if (PressTriggers.IsKey(moved.Trigger) && this.TakenKeys().Contains(PressBindingLists.Normal(moved.Place)))
            return null;
        var binding = new PressBinding(NextId(this.All), moved.Trigger, PressTriggers.IsKey(moved.Trigger) ? PressBindingLists.Normal(moved.Place) : moved.Place,
            moved.ActionId, moved.Parameters ?? new Dictionary<string, string>(), moved.On);
        this.Save([.. this.All, binding]);
        return binding;
    }

    public void Remove(string id) => this.Save(this.All.Where(b => b.Id != id).ToList());

    /// <summary>
    /// Swaps a binding with the next one before it (<paramref name="by"/> -1) or after it (1) of the same trigger, among
    /// those <paramref name="among"/> takes: the order quick buttons are drawn in.
    /// </summary>
    public void Shift(string id, int by, Func<PressBinding, bool> among)
    {
        var all = this.All.ToList();
        var at = all.FindIndex(b => b.Id == id);
        if (at < 0)
            return;
        var trigger = all[at].Trigger;
        var others = Enumerable.Range(0, all.Count).Where(i => i != at && all[i].Trigger == trigger && among(all[i]));
        var next = by < 0 ? others.Where(i => i < at).DefaultIfEmpty(-1).Max() : others.Where(i => i > at).DefaultIfEmpty(-1).Min();
        if (next < 0)
            return;
        (all[at], all[next]) = (all[next], all[at]);
        this.Save(all);
    }

    public void Update(string id, Func<PressBinding, PressBinding> change)
        => this.Save(this.All.Select(b => b.Id == id ? change(b) with { Id = id } : b).ToList());

    public IReadOnlySet<string> TakenKeys(string? except = null)
    {
        var mine = this.All.Where(b => b.IsKey && b.Id != except).Select(b => PressBindingLists.Normal(b.Place));
        var others = (this.key?.Watched ?? new Dictionary<string, string>())
            .Where(w => !w.Key.StartsWith(OwnerPrefix, StringComparison.Ordinal))
            .Select(w => PressBindingLists.Normal(w.Value));
        return mine.Concat(others).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The lowest <c>b-&lt;n&gt;</c> no binding has.</summary>
    internal static string NextId(IReadOnlyList<PressBinding> bindings)
    {
        var ids = bindings.Select(b => b.Id).ToHashSet(StringComparer.Ordinal);
        return Enumerable.Range(1, bindings.Count + 1).Select(n => $"b-{n}").First(i => !ids.Contains(i));
    }

    void Save(IReadOnlyList<PressBinding> bindings) => this.settings.Bindings = bindings.Select(b => b.Format()).ToArray();

    public Task StartAsync(CancellationToken ct)
    {
        if (this.started)
            return Task.CompletedTask;
        this.started = true;
        this.Migrate();
        if (this.key != null)
            this.key.Changed += (_, e) => this.OnKey(e);
        // Actions come and go (a chip's list, a Draw tool turned off, Dictation turned on): watched as they are.
        this.chips.DeckChanged += (_, _) => this.Follow();
        this.Follow();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        foreach (var owner in this.watching.Keys.ToList())
            this.key?.Stop(owner);
        this.watching.Clear();
        return Task.CompletedTask;
    }

    /// <summary>Every chip's keys, then the quick tools picked, carried over to bindings, once each.</summary>
    void Migrate()
    {
        if (!this.settings.PressesMoved)
        {
            var moved = PressesMigration.Run(this.migrations, new PressKeysHere(this.KeysHere, this.HasShortcuts), this.All);
            this.Save(moved);
            this.settings.PressesMoved = true;
            this.logger.LogInformation("Presses: {Count} keys carried over to bindings", moved.Count);
        }
        if (!this.settings.ButtonsMoved)
        {
            var moved = PressesMigration.Buttons(this.migrations, this.settings.QuickToolsBar, this.settings.QuickToolsNotch, this.All);
            this.Save(moved);
            this.settings.ButtonsMoved = true;
            this.logger.LogInformation("Presses: quick tools carried over to buttons");
        }
    }

    /// <summary>Every action there is: the Deck's catalogue, or without the Deck the chips' own.</summary>
    public IReadOnlyList<DeckAction> Actions()
        => this.services.GetServices<IActionCatalog>().FirstOrDefault() is { } catalog
            ? catalog.Actions.ToList()
            : this.chips.DeckSources.OrderBy(s => s.Order).SelectMany(s => s.Actions).ToList();

    /// <summary>An action by its id; null where it isn't here (its chip left out, or not on this head).</summary>
    public DeckAction? Find(string id) => this.Actions().FirstOrDefault(a => a.Id == id);

    /// <summary>
    /// The key of each binding that can be pressed now watched as it says, and every other let go: on, a key or a shortcut
    /// this head takes, its action here, available and pressable, not caught by its own feature, and not a key another
    /// feature watches itself. Public so Settings can try again once Accessibility may have been allowed.
    /// </summary>
    public void Follow()
    {
        if (this.key == null || !this.started)
            return;
        var actions = this.Actions().GroupBy(a => a.Id).ToDictionary(g => g.Key, g => g.First());
        var others = this.key.Watched.Where(w => !w.Key.StartsWith(OwnerPrefix, StringComparison.Ordinal)).Select(w => PressBindingLists.Normal(w.Value)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var wanted = new Dictionary<string, (PressBinding Binding, DeckAction Action, string Place)>();
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var binding in this.All.Where(b => b.On && b.IsKey))
        {
            var place = this.Watchable(binding);
            var action = actions.GetValueOrDefault(binding.ActionId);
            var ok = place != null && action is { IsAvailable: true, CatchesOwnKeys: false } && action.Pressable(binding.Key) && !others.Contains(place) && used.Add(place);
            if (ok)
                wanted[OwnerOf(binding.Id)] = (binding, action!, place!);
        }
        foreach (var owner in this.watching.Keys.Where(o => !wanted.ContainsKey(o)).ToList())
        {
            this.key.Stop(owner);
            this.watching.Remove(owner);
        }
        foreach (var (owner, (binding, action, place)) in wanted)
        {
            // Made again only when the binding changes, never mid-press: an action's source may hand out new objects for
            // the same action each time it's asked (its state changing as a hold begins), and the up has to reach the
            // press that saw the down.
            var made = binding.Format();
            if (!this.presses.TryGetValue(binding.Id, out var press) || press.Made != made)
                this.presses[binding.Id] = (made, new DeckPress(action, binding.Key, this.time, this.logger));
            var already = this.watching.TryGetValue(owner, out var on) && on == place;
            if (!already)
                this.key.Describe(owner, DescriptionOf(action, binding));
            if (!already && this.key.Watch(owner, place))
                this.watching[owner] = place;
            else if (!already)
                this.logger.LogInformation("Presses: {Owner}'s key isn't allowed yet", owner);
        }
    }

    /// <summary>What a binding does, in the action's own words ("Draw: Arrow"), for a head that shows it.</summary>
    public static string DescriptionOf(DeckAction action, PressBinding binding)
    {
        var said = action.Describe(binding.Key);
        return String.IsNullOrWhiteSpace(said) || said == action.Name ? action.Name : $"{action.Name}: {said}";
    }

    /// <summary>The key a binding is watched on, written as the head takes it; null when this head can't watch it.</summary>
    string? Watchable(PressBinding binding)
    {
        if (binding.Trigger == PressTriggers.Shortcut)
            return this.HasShortcuts ? KeyShortcuts.Normalise(binding.Place) : null;
        return KeyBinding.Find(binding.Place) is { } found && this.KeysHere.Contains(found.Name) ? found.Name : null;
    }

    void OnKey(GlobalKeyEventArgs e)
    {
        if (!this.watching.ContainsKey(e.Owner))
            return;
        var id = e.Owner[OwnerPrefix.Length..];
        if (!this.presses.TryGetValue(id, out var made))
            return;
        var press = made.Press;
        switch (e.Event)
        {
            case GlobalKeyEvent.Down:
                Usage.Action("deck/" + press.Action.Id, ("from", "key"));
                _ = press.DownAsync();
                break;
            case GlobalKeyEvent.Up:
                _ = press.UpAsync();
                break;
            case GlobalKeyEvent.OtherKey:
                _ = press.OtherKeyAsync();
                break;
            // Esc goes to every owner: only the first of the bindings' does the actions' own Esc, once each.
            case GlobalKeyEvent.Escape:
                if (e.Owner == this.watching.Keys.First())
                    this.Escape();
                _ = press.CallOffAsync();
                break;
        }
    }

    /// <summary>Every action a watched key presses hears Esc once, whatever it does with it.</summary>
    void Escape()
    {
        var actions = this.watching.Keys
            .Select(o => this.presses.GetValueOrDefault(o[OwnerPrefix.Length..]).Press)
            .OfType<DeckPress>()
            .GroupBy(p => p.Action.Id)
            .Select(g => g.First());
        foreach (var press in actions)
        {
            if (press.Action.Escape is { } escape)
                _ = this.Safely(escape(press.Key), press.Action.Id);
        }
    }

    async Task Safely(Task task, string id)
    {
        try
        {
            await task.ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Esc to {Action}", id);
        }
    }
}

/// <summary>
/// Carrying people's keys over, once: every chip's <see cref="IPressMigration"/> in its order, each binding given an id, a
/// key two would now share kept by the first (the bindings already there first of all).
/// </summary>
public static class PressesMigration
{
    public static IReadOnlyList<PressBinding> Run(IEnumerable<IPressMigration> migrations, PressKeysHere here, IReadOnlyList<PressBinding> existing)
    {
        var bindings = existing.ToList();
        var used = existing.Where(b => b.IsKey).Select(b => PressBindingLists.Normal(b.Place)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var moved = migrations.OrderBy(m => m.Order).ThenBy(m => m.ChipId, StringComparer.Ordinal).SelectMany(m => m.Move(here));
        foreach (var binding in moved.Where(m => m.Place.Length > 0))
        {
            var place = PressTriggers.IsKey(binding.Trigger) ? PressBindingLists.Normal(binding.Place) : binding.Place;
            var free = !PressTriggers.IsKey(binding.Trigger) || used.Add(place);
            if (free)
                bindings.Add(new PressBinding(Presses.NextId(bindings), binding.Trigger, place, binding.ActionId, binding.Parameters ?? new Dictionary<string, string>(), binding.On));
        }
        return bindings;
    }

    /// <summary>
    /// The quick tools once picked (their ids, in <c>QuickToolsBar</c> and <c>QuickToolsNotch</c>) as buttons: each given to
    /// the first migration that knows it (<see cref="IPressMigration.Button"/>), else to the action of the same id, as
    /// every tool but a Draw tool shared its action's id. The settings are left as they were, as the keys' are.
    /// </summary>
    public static IReadOnlyList<PressBinding> Buttons(IEnumerable<IPressMigration> migrations, IReadOnlyList<string> bar, IReadOnlyList<string> notch, IReadOnlyList<PressBinding> existing)
    {
        var ordered = migrations.OrderBy(m => m.Order).ThenBy(m => m.ChipId, StringComparer.Ordinal).ToList();
        var bindings = existing.ToList();
        var picked = bar.Select(id => (Id: id, Trigger: PressTriggers.ButtonBar)).Concat(notch.Select(id => (Id: id, Trigger: PressTriggers.ButtonNotch)));
        foreach (var (id, trigger) in picked)
        {
            var moved = ordered.Select(m => m.Button(id, trigger)).FirstOrDefault(b => b != null) ?? MovedBinding.ForButton(trigger, id);
            bindings.Add(new PressBinding(Presses.NextId(bindings), moved.Trigger, moved.Place, moved.ActionId, moved.Parameters ?? new Dictionary<string, string>(), moved.On));
        }
        return bindings;
    }
}

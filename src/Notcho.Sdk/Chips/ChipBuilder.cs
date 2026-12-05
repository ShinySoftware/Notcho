using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization.Metadata;
using Notcho.Services.Deck;

namespace Notcho.Chips;

/// <summary>What a chip contributes, collected by <see cref="NotchoChip.Configure"/>.</summary>
public sealed class ChipBuilder
{
    readonly List<TabRegistration> tabs = [];
    readonly List<DocumentRegistration> documents = [];
    readonly List<Type> deckSources = [];
    readonly List<(Type Service, TimeSpan Every)> refreshes = [];
    readonly List<(Type Service, StartPhase Phase)> lifecycles = [];
    readonly List<string> requires = [];

    internal ChipBuilder(string chipId, IServiceCollection services)
    {
        this.ChipId = chipId;
        this.Services = services;
    }

    public string ChipId { get; }

    public IServiceCollection Services { get; }

    /// <summary>
    /// A tab, made by the container with a <see cref="ChipTabHost"/> each time it's shown or rebuilt. There may be
    /// several at once (one per display's notch, plus a desktop widget), so state lives in a service, never the view.
    /// A chip can have none (Dictation) or several (News and RSS).
    /// </summary>
    public ChipBuilder Tab<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TTab>(Action<TabOptions> configure) where TTab : View
    {
        var options = new TabOptions();
        configure(options);
        var id = options.Id ?? this.ChipId;
        // Only a tab that asks for the host is given one: ActivatorUtilities refuses an argument no constructor takes.
        var wantsHost = typeof(TTab).GetConstructors().Any(c => c.GetParameters().Any(p => p.ParameterType == typeof(ChipTabHost)));
        Func<IServiceProvider, ChipTabHost, View> build = wantsHost
            ? (sp, host) => ActivatorUtilities.CreateInstance<TTab>(sp, host)
            : (sp, _) => ActivatorUtilities.CreateInstance<TTab>(sp);
        this.tabs.Add(new TabRegistration(id, this.ChipId, options, build));
        return this;
    }

    /// <summary>The chip's settings: backed up, and migrated from <paramref name="version"/>'s predecessors on load and on restore.</summary>
    public ChipBuilder Settings<T>(JsonTypeInfo<T> json, int version, Action<MigrationBuilder>? migrations = null) where T : class, new()
        => this.Document(ChipScope.Settings, json, version, migrations);

    /// <summary>What only makes sense on this computer (folders, paired devices, positions): never backed up.</summary>
    public ChipBuilder Local<T>(JsonTypeInfo<T> json, int version, Action<MigrationBuilder>? migrations = null) where T : class, new()
        => this.Document(ChipScope.Local, json, version, migrations);

    /// <summary>Keys and dials for the deck.</summary>
    public ChipBuilder DeckActions<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>() where T : class, IDeckActionSource
    {
        this.Services.AddSingleton<T>();
        this.deckSources.Add(typeof(T));
        return this;
    }

    /// <summary>Asked to refresh on the shared clock, whether or not its tab shows.</summary>
    public ChipBuilder Refresh<T>(TimeSpan every) where T : class, IRefreshable
    {
        this.refreshes.Add((typeof(T), every));
        return this;
    }

    /// <summary>Started at launch (in <paramref name="phase"/>) and stopped at quit.</summary>
    public ChipBuilder Lifecycle<T>(StartPhase phase = StartPhase.Normal) where T : class, IChipLifecycle
    {
        this.lifecycles.Add((typeof(T), phase));
        return this;
    }

    /// <summary>
    /// Another chip this one can't run without, usually a shared library's (the tray's). When it isn't running, this
    /// chip is left out too, named in the same alert.
    /// </summary>
    public ChipBuilder Requires(string chipId)
    {
        this.requires.Add(chipId);
        return this;
    }

    ChipBuilder Document<T>(ChipScope scope, JsonTypeInfo<T> json, int version, Action<MigrationBuilder>? migrations) where T : class, new()
    {
        var migration = new MigrationBuilder();
        migrations?.Invoke(migration);
        var name = typeof(T).Name;
        var registration = new DocumentRegistration(this.ChipId, name, scope, version, typeof(T), migration, json);
        this.documents.Add(registration);
        this.Services.AddSingleton<IChipStore<T>>(sp => sp.GetRequiredService<IChipStoreFactory>().Create(registration, json));
        return this;
    }

    internal ChipDescriptor Build(int order) => new(this.ChipId, order, this.tabs, this.documents, this.deckSources, this.refreshes, this.lifecycles, this.requires);
}

public enum StartPhase { Early, Normal, Late }

public enum ChipScope { Settings, Local }

/// <summary>Everything one chip registered, in the order chips were added.</summary>
public sealed record ChipDescriptor(
    string Id,
    int Order,
    IReadOnlyList<TabRegistration> Tabs,
    IReadOnlyList<DocumentRegistration> Documents,
    IReadOnlyList<Type> DeckSources,
    IReadOnlyList<(Type Service, TimeSpan Every)> Refreshes,
    IReadOnlyList<(Type Service, StartPhase Phase)> Lifecycles,
    IReadOnlyList<string> Requires);

public sealed record TabRegistration(string Id, string ChipId, TabOptions Options, Func<IServiceProvider, ChipTabHost, View> Build);

public sealed record DocumentRegistration(string ChipId, string Name, ChipScope Scope, int Version, Type Type, MigrationBuilder Migrations, JsonTypeInfo Json)
{
    /// <summary>The document's id in the store.</summary>
    public string Key => $"{this.ChipId}/{this.Name}";
}

/// <summary>What a tab needs from wherever it's shown - the notch's panel, or a desktop widget.</summary>
/// <param name="OpenSettings">Opens Settings, from a tab's "Add ... in Settings".</param>
/// <param name="Rebuild">Builds the tab again.</param>
/// <param name="FoldAway">Folds the notch's panel away; nothing on the desktop.</param>
public sealed record ChipTabHost(Action OpenSettings, Action Rebuild, Action FoldAway);

/// <summary>Something with data to fetch, asked on a clock; it decides what's stale itself.</summary>
public interface IRefreshable
{
    Task RefreshAsync(CancellationToken ct);
}

/// <summary>Keys and dials for the deck: the deck's own <see cref="DeckAction"/> and <see cref="DeckDialAction"/>.</summary>
public interface IDeckActionSource
{
    IEnumerable<DeckAction> Actions { get; }

    IEnumerable<DeckDialAction> Dials => [];

    /// <summary>A key's state may have changed: the deck redraws its keys.</summary>
    event EventHandler? Changed;
}

/// <summary>Background work a chip starts at launch and stops at quit.</summary>
public interface IChipLifecycle
{
    /// <summary>
    /// At launch, after migrations and before the notches are built. Must cope with the last <see cref="StopAsync"/>
    /// never having run (a crash, a forced quit). Throwing keeps the chip out of this run: the user is told why.
    /// </summary>
    Task StartAsync(CancellationToken ct);

    /// <summary>Best effort at quit, within a couple of seconds for every chip together.</summary>
    Task StopAsync(CancellationToken ct) => Task.CompletedTask;

    /// <summary>The chip's settings changed: edited, restored from a backup, or migrated.</summary>
    Task OnSettingsChangedAsync(SettingsChange change) => Task.CompletedTask;
}

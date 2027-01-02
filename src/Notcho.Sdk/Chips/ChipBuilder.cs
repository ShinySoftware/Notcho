using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Notcho.Deck.Modules;
using Notcho.Services.Deck;

namespace Notcho.Chips;

/// <summary>What a chip contributes, collected by <see cref="NotchoChip.Configure"/>.</summary>
public sealed class ChipBuilder
{
    readonly List<TabRegistration> tabs = [];
    SettingsRegistration? settings;
    readonly List<Type> deckSources = [];
    readonly List<(Type Service, TimeSpan Every)> refreshes = [];
    readonly List<(Type Service, StartPhase Phase)> lifecycles = [];
    readonly List<string> requires = [];
    readonly List<Func<IServiceProvider, NotchBehaviour>> notches = [];
    readonly List<Type> items = [];
    readonly List<Type> settingsPages = [];
    readonly List<Type> dropTargets = [];
    readonly List<Type> presentationSteps = [];
    readonly List<Type> deckPages = [];
    readonly List<Type> permissions = [];
    readonly List<Type> updateBlockers = [];
    readonly List<TourDefinition> tours = [];
    readonly List<GuideStepDefinition> guideSteps = [];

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

    /// <summary>A tab made by <paramref name="build"/>: for a view made more than one way (News and RSS share one).</summary>
    public ChipBuilder Tab(Func<IServiceProvider, ChipTabHost, View> build, Action<TabOptions> configure)
    {
        var options = new TabOptions();
        configure(options);
        this.tabs.Add(new TabRegistration(options.Id ?? this.ChipId, this.ChipId, options, build));
        return this;
    }

    /// <summary>What the chip does on each notch beyond rebuilding its tab (see <see cref="NotchBehaviour"/>): one made per notch.</summary>
    public ChipBuilder Notch<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>() where T : NotchBehaviour
    {
        this.notches.Add(sp => ActivatorUtilities.CreateInstance<T>(sp));
        return this;
    }

    /// <summary>Something the closed notch and the plate can show (see <see cref="NotchItem"/>).</summary>
    public ChipBuilder Item<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>() where T : NotchItem
    {
        this.Services.AddSingleton<T>();
        this.items.Add(typeof(T));
        return this;
    }

    /// <summary>The chip's page in Settings (see <see cref="ChipSettingsPage"/>): made fresh each time Settings is built.</summary>
    public ChipBuilder SettingsPage<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>() where T : ChipSettingsPage
    {
        this.Services.AddTransient<T>();
        this.settingsPages.Add(typeof(T));
        return this;
    }

    /// <summary>Somewhere files dragged over the notch can go (see <see cref="IFileDropTarget"/>).</summary>
    public ChipBuilder DropTarget<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>() where T : class, IFileDropTarget
    {
        this.Services.AddSingleton<T>();
        this.dropTargets.Add(typeof(T));
        return this;
    }

    /// <summary>Something the chip changes while presenting (see <see cref="IPresentationStep"/>).</summary>
    public ChipBuilder PresentationStep<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>() where T : class, IPresentationStep
    {
        this.Services.AddSingleton<T>();
        this.presentationSteps.Add(typeof(T));
        return this;
    }

    /// <summary>
    /// A phone page's part of the Deck's server (see <see cref="IDeckPageModule"/>), at <c>/api/p/{id}</c>. The Deck chip
    /// serves the running chips' modules, so a chip that fails takes its module with it.
    /// </summary>
    public ChipBuilder DeckPage<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>() where T : class, IDeckPageModule
    {
        this.Services.TryAddSingleton<T>();
        this.deckPages.Add(typeof(T));
        return this;
    }

    /// <summary>Something the chip needs the system to allow (see <see cref="IChipPermission"/>).</summary>
    public ChipBuilder Permission<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>() where T : class, IChipPermission
    {
        this.Services.AddSingleton<T>();
        this.permissions.Add(typeof(T));
        return this;
    }

    /// <summary>
    /// Something going on in the chip that an automatic update has to wait for (see <see cref="IUpdateBlocker"/>):
    /// a phone connected, a timer running. Registered as a singleton here, unless the chip registered it already.
    /// </summary>
    public ChipBuilder UpdateBlocker<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>() where T : class, IUpdateBlocker
    {
        this.Services.TryAddSingleton<T>();
        this.updateBlockers.Add(typeof(T));
        return this;
    }

    /// <summary>
    /// The chip's settings, one class of properties (see <see cref="ChipSettings"/>), registered in the container. Read from
    /// today's settings the first time, by key; migrated from older versions with <paramref name="migrations"/>, on
    /// load and on restore.
    /// </summary>
    public ChipBuilder Settings<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] T>(int version = 1, Action<MigrationBuilder>? migrations = null)
        where T : ChipSettings, new()
    {
        var migration = new MigrationBuilder();
        migrations?.Invoke(migration);
        var registration = new SettingsRegistration(this.ChipId, version, migration, () => new T(), Sweep<T>);
        this.settings = registration;
        this.Services.AddSingleton(sp => (T)sp.GetRequiredService<IChipSettingsHost>().Bound(registration));
        return this;
    }

    /// <summary>Reads every public property once, so each setting's key and kind is noted.</summary>
    static void Sweep<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] T>(ChipSettings settings)
    {
        var properties = typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanRead && p.GetIndexParameters().Length == 0 && p.Name != nameof(ChipSettings.LocalKeys) && p.Name != nameof(ChipSettings.MachineKeys));
        foreach (var property in properties)
            property.GetValue(settings);
    }

    /// <summary>Keys and dials for the deck.</summary>
    public ChipBuilder DeckActions<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>() where T : class, IDeckActionSource
    {
        this.Services.AddSingleton<T>();
        this.deckSources.Add(typeof(T));
        return this;
    }

    /// <summary>
    /// The chip's part of carrying people's keys over to bindings, once (<see cref="Notcho.Services.Deck.IPressMigration"/>):
    /// every setting that held a key, read by name and emptied.
    /// </summary>
    public ChipBuilder PressMigration<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>() where T : class, Notcho.Services.Deck.IPressMigration
    {
        this.Services.AddSingleton<Notcho.Services.Deck.IPressMigration, T>();
        return this;
    }

    /// <summary>Asked to refresh on the shared clock, whether or not its tab shows.</summary>
    public ChipBuilder Refresh<T>(TimeSpan every) where T : class, IRefreshable
    {
        this.refreshes.Add((typeof(T), every));
        return this;
    }

    /// <summary>
    /// Started at launch (in <paramref name="phase"/>) and stopped at quit. Registered as a singleton here, unless the
    /// chip registered it already: one left unregistered failed its whole chip at start.
    /// </summary>
    public ChipBuilder Lifecycle<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>(StartPhase phase = StartPhase.Normal) where T : class, IChipLifecycle
    {
        this.Services.TryAddSingleton<T>();
        this.lifecycles.Add((typeof(T), phase));
        return this;
    }

    /// <summary>
    /// A step of the Get started tab, under one of <see cref="GuideGoals"/>: something to set up, or to try, with the
    /// button that takes the person there and what says it's done (see <see cref="GuideStepBuilder"/>, and
    /// <see cref="GuideMarks"/> for a step that's done when something happens).
    /// </summary>
    public ChipBuilder GuideStep(string id, string goalId, Action<GuideStepBuilder> configure)
    {
        var step = new GuideStepBuilder(id, this.ChipId, goalId);
        configure(step);
        this.guideSteps.Add(step.Build());
        return this;
    }

    /// <summary>
    /// A guided tour of what the chip adds (see <see cref="TourBuilder"/>): shown when its trigger says, and from
    /// Settings. Bump <paramref name="version"/> to show a changed tour again to everyone who has seen it.
    /// </summary>
    public ChipBuilder Tour(string id, int version, Action<TourBuilder> configure)
    {
        var tour = new TourBuilder();
        configure(tour);
        this.tours.Add(new TourDefinition(id, this.ChipId, version, tour.Trigger, tour.Title, tour.Steps));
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

    internal ChipDescriptor Build(int order) => new(this.ChipId, order, this.tabs, this.settings, this.deckSources, this.refreshes, this.lifecycles, this.requires)
    {
        Notches = this.notches, Items = this.items, SettingsPages = this.settingsPages, DropTargets = this.dropTargets, PresentationSteps = this.presentationSteps, DeckPages = this.deckPages, Permissions = this.permissions, UpdateBlockers = this.updateBlockers, Tours = this.tours, GuideSteps = this.guideSteps
    };
}

public enum StartPhase { Early, Normal, Late }

/// <summary>Everything one chip registered, in the order chips were added.</summary>
public sealed record ChipDescriptor(
    string Id,
    int Order,
    IReadOnlyList<TabRegistration> Tabs,
    SettingsRegistration? Settings,
    IReadOnlyList<Type> DeckSources,
    IReadOnlyList<(Type Service, TimeSpan Every)> Refreshes,
    IReadOnlyList<(Type Service, StartPhase Phase)> Lifecycles,
    IReadOnlyList<string> Requires)
{
    /// <summary>
    /// Makes each of the chip's notch behaviours for a notch. A factory rather than the type, so the constructor the
    /// generic <see cref="ChipBuilder.Notch{T}"/> keeps for the trimmer is the one called, with nothing found by reflection.
    /// </summary>
    public IReadOnlyList<Func<IServiceProvider, NotchBehaviour>> Notches { get; init; } = [];
    public IReadOnlyList<Type> Items { get; init; } = [];
    public IReadOnlyList<Type> SettingsPages { get; init; } = [];
    public IReadOnlyList<Type> DropTargets { get; init; } = [];
    public IReadOnlyList<Type> PresentationSteps { get; init; } = [];
    public IReadOnlyList<Type> DeckPages { get; init; } = [];
    public IReadOnlyList<Type> Permissions { get; init; } = [];
    public IReadOnlyList<Type> UpdateBlockers { get; init; } = [];
    public IReadOnlyList<TourDefinition> Tours { get; init; } = [];
    public IReadOnlyList<GuideStepDefinition> GuideSteps { get; init; } = [];
}

public sealed record TabRegistration(string Id, string ChipId, TabOptions Options, Func<IServiceProvider, ChipTabHost, View> Build);

/// <summary>A chip's settings class, as the host loads, migrates and backs it up.</summary>
/// <param name="Create">A new, unbound instance.</param>
/// <param name="Sweep">Reads every setting once, noting its key and kind.</param>
public sealed record SettingsRegistration(string ChipId, int Version, MigrationBuilder Migrations, Func<ChipSettings> Create, Action<ChipSettings> Sweep)
{
    /// <summary>The document's id in the store.</summary>
    public string Key => $"{this.ChipId}/settings";
}

/// <summary>The host's side of chip settings: an instance bound to its loaded document.</summary>
public interface IChipSettingsHost
{
    ChipSettings Bound(SettingsRegistration registration);
}

/// <summary>What a tab needs from wherever it's shown - the notch's panel, or a desktop widget.</summary>
/// <param name="OpenSettings">Opens the chip's own page of Settings, in the panel where it can be there (or Settings as last left, for a chip without one), from a tab's "Add ... in Settings".</param>
/// <param name="Rebuild">Builds the tab again.</param>
/// <param name="FoldAway">Folds the notch's panel away; nothing on the desktop.</param>
/// <param name="OpenTab">Opens another tab (the Capture tab, a new capture's place).</param>
public sealed record ChipTabHost(Action OpenSettings, Action Rebuild, Action FoldAway)
{
    public Action<string> OpenTab { get; init; } = _ => { };

    /// <summary>Opens a page of Settings by its id, in the panel where it can be there: another of the chip's, or another chip's.</summary>
    public Action<string> OpenPage { get; init; } = _ => { };

    /// <summary>
    /// The tab shows in the notch's panel, which has the room for its everyday settings under it (<c>TabSettings</c>), rather
    /// than on the desktop as a widget.
    /// </summary>
    public bool InPanel { get; init; }

    /// <summary>Files are being dragged over the notch: the targets offered for them. Only for the drop tab.</summary>
    public IReadOnlyList<IFileDropTarget>? DropTargets { get; init; }
}

/// <summary>Something with data to fetch, asked on a clock; it decides what's stale itself.</summary>
public interface IRefreshable
{
    Task RefreshAsync(CancellationToken ct);
}

/// <summary>Keys and dials for the deck: the deck's own <see cref="DeckAction"/> and <see cref="DeckDialAction"/>.</summary>
public interface IDeckActionSource
{
    /// <summary>
    /// Where its keys come in the picker, among the deck's own: Media 10, sound 20, the system's switches 25, Keep Awake 30, Timer 35, Teleprompter 40,
    /// voice notes 50, Dictation 60, AirPlay 70, opening a tab 80, Presentation 85, the slide keys and the rest 90.
    /// </summary>
    int Order => 100;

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

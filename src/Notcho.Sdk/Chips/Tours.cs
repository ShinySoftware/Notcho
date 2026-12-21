using Shiny.Maui.Controls;

namespace Notcho.Chips;

/// <summary>
/// Names a view for tours: a step asks for the name, and the view that has it then (in a notch, a tab, Settings)
/// is the one pointed at. Tabs are built again whenever their data changes, so a tour can't hold on to a view; it
/// finds it by name each time.
/// </summary>
public static class Tours
{
    public static readonly BindableProperty NameProperty = BindableProperty.CreateAttached(
        "Name", typeof(string), typeof(Tours), null);

    public static string? GetName(BindableObject view) => (string?)view.GetValue(NameProperty);

    public static void SetName(BindableObject view, string? value) => view.SetValue(NameProperty, value);

    /// <summary>Names the view for tours, and hands it back for building inline: <c>button.Tour("tray.send-to")</c>.</summary>
    public static T Tour<T>(this T view, string name) where T : BindableObject
    {
        SetName(view, name);
        return view;
    }
}


/// <summary>When a tour starts by itself. Every tour can also be started from Settings.</summary>
public abstract record TourTrigger
{
    /// <summary>Only from Settings (or code).</summary>
    public static readonly TourTrigger Manual = new ManualTrigger();

    /// <summary>The first time Notcho runs.</summary>
    public static readonly TourTrigger FirstRun = new FirstRunTrigger();

    /// <summary>
    /// After an update: the steps marked <see cref="TourStepBuilder.Since"/> a version newer than the last one toured,
    /// up to the running one, from every what's-new tour, shown together as one.
    /// </summary>
    public static readonly TourTrigger WhatsNew = new WhatsNewTrigger();

    /// <summary>The first time a tab opens.</summary>
    public static TourTrigger FirstTabOpen(string tabId) => new FirstTabOpenTrigger(tabId);

    public sealed record ManualTrigger : TourTrigger;

    public sealed record FirstRunTrigger : TourTrigger;

    public sealed record WhatsNewTrigger : TourTrigger;

    public sealed record FirstTabOpenTrigger(string TabId) : TourTrigger;
}


/// <summary>What a tour's step can do to get the app ready for it, and wait on.</summary>
public interface ITourContext
{
    IServiceProvider Services { get; }

    /// <summary>A panel is open on the notch the tour is on.</summary>
    bool IsPanelOpen { get; }

    /// <summary>Opens the panel on a tab, held open for the tour.</summary>
    Task OpenPanelAsync(string tab, CancellationToken cancellationToken);

    /// <summary>Folds the panel away, back to the closed notch.</summary>
    Task ClosePanelAsync(CancellationToken cancellationToken);

    /// <summary>Opens Settings on a page.</summary>
    Task OpenSettingsAsync(string page, CancellationToken cancellationToken);

    /// <summary>Completes once <paramref name="condition"/> is true, checking a few times a second.</summary>
    Task WaitForAsync(Func<bool> condition, CancellationToken cancellationToken);
}


/// <summary>One step of a tour, as a chip declared it.</summary>
/// <param name="Target">The <see cref="Tours"/> name of the view to point at; null for a centred card.</param>
/// <param name="Since">The release that brought what the step shows, for what's-new tours ("5.1").</param>
/// <param name="Otherwise">The view to point at while the target isn't there; null for a centred card.</param>
public sealed record TourStepDefinition(
    string? Target,
    Func<IServiceProvider, string?> Title,
    Func<IServiceProvider, string?> Text,
    TooltipPlacement Placement,
    WalkthroughHighlight? Highlight,
    bool AllowInteraction,
    Func<ITourContext, CancellationToken, Task>? Prepare,
    Func<ITourContext, CancellationToken, Task>? AdvanceWhen,
    string? Since,
    string? Otherwise = null
);


/// <summary>A tour, as a chip declared it with <see cref="ChipBuilder.Tour"/>.</summary>
public sealed record TourDefinition(
    string Id,
    string ChipId,
    int Version,
    TourTrigger Trigger,
    Func<IServiceProvider, string> Title,
    IReadOnlyList<TourStepDefinition> Steps
)
{
    /// <summary>What remembers it has been shown. A new version shows it again.</summary>
    public string RunKey => $"tour:{this.ChipId}:{this.Id}:v{this.Version}";
}


/// <summary>Builds a tour: its name in Settings, when it starts, and its steps in order.</summary>
public sealed class TourBuilder
{
    readonly List<TourStepDefinition> steps = [];

    /// <summary>When it starts by itself; <see cref="TourTrigger.Manual"/> unless set.</summary>
    public TourTrigger Trigger { get; set; } = TourTrigger.Manual;

    /// <summary>Its name in Settings.</summary>
    public Func<IServiceProvider, string> Title { get; set; } = _ => "";

    /// <summary>Its name in Settings, from the chip's strings.</summary>
    public TourBuilder Named<TStrings>(Func<TStrings, string> title) where TStrings : notnull
    {
        this.Title = sp => title(sp.GetRequiredService<TStrings>());
        return this;
    }

    /// <summary>A step pointing at the view named <paramref name="target"/> (see <see cref="Tours"/>), or a centred card for null.</summary>
    public TourBuilder Step(string? target, Action<TourStepBuilder> configure)
    {
        var step = new TourStepBuilder(target);
        configure(step);
        this.steps.Add(step.Build());
        return this;
    }

    internal IReadOnlyList<TourStepDefinition> Steps => this.steps;
}


/// <summary>Builds one step of a tour.</summary>
public sealed class TourStepBuilder
{
    readonly string? target;
    Func<IServiceProvider, string?> title = _ => null;
    Func<IServiceProvider, string?> text = _ => null;
    TooltipPlacement placement = TooltipPlacement.Auto;
    WalkthroughHighlight? highlight;
    bool allowInteraction;
    Func<ITourContext, CancellationToken, Task>? prepare;
    Func<ITourContext, CancellationToken, Task>? advanceWhen;
    string? since;
    string? otherwise;

    internal TourStepBuilder(string? target) => this.target = target;

    /// <summary>The card's heading, from the chip's strings.</summary>
    public TourStepBuilder Title<TStrings>(Func<TStrings, string> title) where TStrings : notnull
    {
        this.title = sp => title(sp.GetRequiredService<TStrings>());
        return this;
    }

    /// <summary>What the card says, from the chip's strings.</summary>
    public TourStepBuilder Text<TStrings>(Func<TStrings, string> text) where TStrings : notnull
    {
        this.text = sp => text(sp.GetRequiredService<TStrings>());
        return this;
    }

    /// <summary>Which side of its target the card goes; it flips if there's no room.</summary>
    public TourStepBuilder Placement(TooltipPlacement placement)
    {
        this.placement = placement;
        return this;
    }

    public TourStepBuilder Highlight(WalkthroughHighlight highlight)
    {
        this.highlight = highlight;
        return this;
    }

    /// <summary>Clicks reach the target through the spotlight, so the step can be tried out.</summary>
    public TourStepBuilder Interactive()
    {
        this.allowInteraction = true;
        return this;
    }

    /// <summary>Gets the app ready before the target is looked for: open a tab, open a Settings page. Runs again on Back.</summary>
    public TourStepBuilder Prepare(Func<ITourContext, CancellationToken, Task> prepare)
    {
        this.prepare = prepare;
        return this;
    }

    /// <summary>
    /// Opens the panel on a tab before the target is looked for. Every step that points into a tab says so, as a tour is
    /// started from anywhere (Settings, Get started) and Back returns to it from another tab or page.
    /// </summary>
    public TourStepBuilder OnTab(string tab) => this.Prepare((tour, ct) => tour.OpenPanelAsync(tab, ct));

    /// <summary>What to point at while the target isn't there (a button that shows only once there are files), rather than nothing.</summary>
    public TourStepBuilder Otherwise(string target)
    {
        this.otherwise = target;
        return this;
    }

    /// <summary>Moves on by itself once this completes (the user opened the panel, changed a setting).</summary>
    public TourStepBuilder AdvanceWhen(Func<ITourContext, CancellationToken, Task> when)
    {
        this.advanceWhen = when;
        return this;
    }

    /// <summary>The release that brought what this step shows, for a what's-new tour ("5.1").</summary>
    public TourStepBuilder Since(string version)
    {
        this.since = version;
        return this;
    }

    internal TourStepDefinition Build() => new(this.target, this.title, this.text, this.placement, this.highlight, this.allowInteraction, this.prepare, this.advanceWhen, this.since, this.otherwise);
}

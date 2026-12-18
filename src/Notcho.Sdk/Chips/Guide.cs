using Shiny;

namespace Notcho.Chips;

/// <summary>
/// What someone can want Notcho for, which the Get started tab lets them pick before it lists anything: the steps of a
/// goal are shown only once it's picked. Goals are fixed and named here, so steps from different chips can share one
/// (Present is Capture's, Draw's and Presentation's). Ids are stored with the person's choice: never renamed.
/// </summary>
public static class GuideGoals
{
    /// <summary>The notch itself: always shown, never picked.</summary>
    public const string Basics = "basics";
    public const string Files = "files";
    public const string Phone = "phone";
    public const string Dictation = "dictation";
    public const string Assistant = "assistant";
    public const string Present = "present";
    public const string Tidy = "tidy";
    /// <summary>The person's computers working together: one keyboard and mouse across them.</summary>
    public const string Computers = "computers";

    /// <summary>The goals that can be picked, in the order the picker shows them.</summary>
    public static readonly IReadOnlyList<string> Pickable = [Files, Assistant, Dictation, Present, Phone, Computers, Tidy];
}

/// <summary>What a step is: something to set up first (a permission, a key, a model), or something to try.</summary>
public enum GuideStepKind
{
    /// <summary>Needed before the goal's other steps can work; shown at the top until it's done, and again if it's undone.</summary>
    Setup,

    /// <summary>A thing to do once, to see what the feature is for. Done once it's been done, for good.</summary>
    Try
}

/// <summary>What a step's Do it can do: open where the step is done, or show its tour.</summary>
public interface IGuideContext
{
    IServiceProvider Services { get; }

    /// <summary>Opens the panel on a tab, held open.</summary>
    void OpenTab(string tab);

    /// <summary>Opens Settings on a page, by its id.</summary>
    void OpenSettings(string page);

    /// <summary>Shows one of the chip's tours (by its id), as Show me does.</summary>
    Task ShowTourAsync(string chipId, string tourId);
}

/// <summary>One step of the Get started tab, as a chip declared it with <see cref="ChipBuilder.GuideStep"/>.</summary>
/// <param name="Id">Unique across chips, prefixed with the chip (<c>tray.drop</c>); stored once done, so never renamed.</param>
/// <param name="IsDone">What says it's done from how things are now (a permission given, a phone paired); null for a
/// step only <see cref="GuideMarks"/> marks.</param>
/// <param name="DoIt">Takes the person to where it's done, or does the setting up; null for a step with nothing to open.</param>
/// <param name="TourId">The chip's tour that shows the step, for Show me.</param>
public sealed record GuideStepDefinition(
    string Id,
    string ChipId,
    string GoalId,
    GuideStepKind Kind,
    int Order,
    Func<IServiceProvider, string> Title,
    Func<IServiceProvider, string> Detail,
    string Symbol,
    Func<IServiceProvider, bool> IsAvailable,
    Func<IServiceProvider, bool>? IsDone,
    Func<IServiceProvider, string>? DoItLabel,
    Func<IGuideContext, Task>? DoIt,
    string? TourId,
    string? Since = null
);

/// <summary>Builds one step of the Get started tab.</summary>
public sealed class GuideStepBuilder
{
    readonly string id;
    readonly string chipId;
    readonly string goalId;
    GuideStepKind kind = GuideStepKind.Try;
    int order = 100;
    Func<IServiceProvider, string> title = _ => "";
    Func<IServiceProvider, string> detail = _ => "";
    string symbol = "circle";
    Func<IServiceProvider, bool> isAvailable = _ => true;
    string? since;
    Func<IServiceProvider, bool>? isDone;
    Func<IServiceProvider, string>? doItLabel;
    Func<IGuideContext, Task>? doIt;
    string? tourId;

    internal GuideStepBuilder(string id, string chipId, string goalId)
    {
        this.id = id;
        this.chipId = chipId;
        this.goalId = goalId;
    }

    /// <summary>Something to set up before the goal works (shown first while it isn't).</summary>
    public GuideStepBuilder Setup()
    {
        this.kind = GuideStepKind.Setup;
        return this;
    }

    /// <summary>Where it goes among the goal's steps, lowest first.</summary>
    public GuideStepBuilder Order(int order)
    {
        this.order = order;
        return this;
    }

    public GuideStepBuilder Symbol(string symbol)
    {
        this.symbol = symbol;
        return this;
    }

    /// <summary>What to do, as an instruction ("Drag a file onto the notch"), from the chip's strings.</summary>
    public GuideStepBuilder Title<TStrings>(Func<TStrings, string> title) where TStrings : notnull
    {
        this.title = sp => title(sp.GetRequiredService<TStrings>());
        return this;
    }

    /// <summary>What to do, reading the services too (the key someone chose).</summary>
    public GuideStepBuilder Title<TStrings>(Func<TStrings, IServiceProvider, string> title) where TStrings : notnull
    {
        this.title = sp => title(sp.GetRequiredService<TStrings>(), sp);
        return this;
    }

    /// <summary>Why, or how, in a sentence, from the chip's strings; may read the services (the key someone chose).</summary>
    public GuideStepBuilder Detail<TStrings>(Func<TStrings, IServiceProvider, string> detail) where TStrings : notnull
    {
        this.detail = sp => detail(sp.GetRequiredService<TStrings>(), sp);
        return this;
    }

    /// <summary>Why, or how, in a sentence, from the chip's strings.</summary>
    public GuideStepBuilder Detail<TStrings>(Func<TStrings, string> detail) where TStrings : notnull
    {
        this.detail = sp => detail(sp.GetRequiredService<TStrings>());
        return this;
    }

    /// <summary>Whether this computer can do it at all (the head has the platform service); left out where it can't.</summary>
    public GuideStepBuilder AvailableWhen(Func<IServiceProvider, bool> isAvailable)
    {
        this.isAvailable = isAvailable;
        return this;
    }

    /// <summary>Done when this is true now (a setup step undone later shows again; a try step stays done).</summary>
    public GuideStepBuilder DoneWhen(Func<IServiceProvider, bool> isDone)
    {
        this.isDone = isDone;
        return this;
    }

    /// <summary>The Do it button: its words, from the chip's strings, and what it does.</summary>
    public GuideStepBuilder DoIt<TStrings>(Func<TStrings, string> label, Func<IGuideContext, Task> doIt) where TStrings : notnull
    {
        this.doItLabel = sp => label(sp.GetRequiredService<TStrings>());
        this.doIt = doIt;
        return this;
    }

    /// <summary>The Do it button, opening a tab: the most common.</summary>
    public GuideStepBuilder DoItOpens<TStrings>(Func<TStrings, string> label, string tab) where TStrings : notnull
        => this.DoIt(label, ctx =>
        {
            ctx.OpenTab(tab);
            return Task.CompletedTask;
        });

    /// <summary>The Do it button, opening a Settings page.</summary>
    public GuideStepBuilder DoItSettings<TStrings>(Func<TStrings, string> label, string page) where TStrings : notnull
        => this.DoIt(label, ctx =>
        {
            ctx.OpenSettings(page);
            return Task.CompletedTask;
        });

    /// <summary>One of this chip's tours (see <see cref="ChipBuilder.Tour"/>), offered as Show me.</summary>
    /// <summary>
    /// The release that brought what the step is about ("7.0"): after an update to it, the setup window opens on the
    /// goals with steps this new, once, for people who'd want to set them up.
    /// </summary>
    public GuideStepBuilder New(string version)
    {
        this.since = version;
        return this;
    }

    public GuideStepBuilder ShowMe(string tourId)
    {
        this.tourId = tourId;
        return this;
    }

    internal GuideStepDefinition Build()
        => new(this.id, this.chipId, this.goalId, this.kind, this.order, this.title, this.detail, this.symbol, this.isAvailable, this.isDone, this.doItLabel, this.doIt, this.tourId, this.since);
}

/// <summary>
/// Where a feature says the person just did one of its Get started steps ("a file was dropped on the notch"), without
/// knowing about the tab: the Get started tab listens and keeps it. A step marked before the tab is listening still counts.
/// </summary>
[Singleton]
public sealed class GuideMarks
{
    readonly HashSet<string> marked = [];

    /// <summary>A step was done, by its id. Raised on the thread that marked it.</summary>
    public event EventHandler<string>? Marked;

    /// <summary>The steps marked since Notcho started.</summary>
    public IReadOnlyCollection<string> Since
    {
        get
        {
            lock (this.marked)
                return this.marked.ToList();
        }
    }

    /// <summary>The person did step <paramref name="stepId"/>. Cheap: call it every time, it's kept once.</summary>
    public void Mark(string stepId)
    {
        lock (this.marked)
        {
            if (!this.marked.Add(stepId))
                return;
        }
        this.Marked?.Invoke(this, stepId);
    }
}

using Microsoft.Extensions.Logging;
using Shiny;
using Notcho.Chips;

namespace Notcho.Services;

/// <summary>Where the setup window opens.</summary>
public enum SetupMode
{
    /// <summary>The first time: set up from scratch, or restore a backup.</summary>
    Welcome,

    /// <summary>Straight to picking goals (Change, from the Get started tab).</summary>
    Goals,

    /// <summary>After an update with new features: what's new, to set up.</summary>
    WhatsNew
}

/// <summary>A Get started step as the tab shows it: whether it's done now.</summary>
public sealed record GuideStepState(GuideStepDefinition Step, bool Done);

/// <summary>
/// The Get started tab's state: the goals the person picked, every running chip's steps for them (see
/// <see cref="ChipBuilder.GuideStep"/>), and which are done. A try step is done for good once a feature marks it
/// (<see cref="GuideMarks"/>) or its check is true; a setup step is done while its check is, so one undone later
/// (a permission taken back) shows again. On a new install the panel opens on the tab once Notcho has settled, and
/// once everything picked is done the tab offers to leave the strip.
/// </summary>
[Singleton(AsSelf = true)]
public sealed class GuideService : IGuideContext, IRefreshable
{
    /// <summary>The Get started tab's id: stored in people's strips, never renamed.</summary>
    public const string TabId = "Guide";

    /// <summary>Core's own steps, marked by the notch itself.</summary>
    public const string OpenStep = "core.open";
    public const string StripStep = "core.strip";
    /// <summary>Widening the notch into a plate across the top. Stored: never renamed.</summary>
    public const string TopPlateStep = "core.top-plate";

    /// <summary>The first-run setup's states (<see cref="AppSettings.GuideFirstSetup"/>): stored, never renamed.</summary>
    public const string FirstSetupPending = "pending";
    public const string FirstSetupDone = "done";

    static readonly TimeSpan SettleAfterLaunch = TimeSpan.FromSeconds(2.5);

    readonly TaskCompletionSource firstSetup = new(TaskCreationOptions.RunContinuationsAsynchronously);

    readonly IServiceProvider services;
    readonly ChipRegistry chips;
    readonly AppSettings settings;
    readonly GuideMarks marks;
    readonly IDispatcher dispatcher;
    readonly ILogger<GuideService> logger;
    string? shownState;
    bool changingStrip;
    bool started;

    public GuideService(IServiceProvider services, ChipRegistry chips, AppSettings settings, GuideMarks marks, IDispatcher dispatcher, ILogger<GuideService> logger)
    {
        this.services = services;
        this.chips = chips;
        this.settings = settings;
        this.marks = marks;
        this.dispatcher = dispatcher;
        this.logger = logger;
    }

    /// <summary>Opens the setup window where asked. Set by the app, which owns windows.</summary>
    public Action<SetupMode>? OpenSetup { get; set; }

    /// <summary>The version the setup window last ran for when Notcho started: what's new is newer than it.</summary>
    public string SetupSince { get; private set; } = "";

    /// <summary>
    /// Done once the first-run setup window has been finished or cancelled, or at once when there's none to run (someone
    /// updating, or setup done before): the update check waits for it, so nothing is offered over a first setup.
    /// </summary>
    public Task FirstSetupSettled => this.firstSetup.Task;

    /// <summary>Whether <see cref="Start"/> has run: if Core's chip failed to start, nothing should wait on the guide.</summary>
    public bool IsStarted => this.started;

    /// <summary>
    /// The setup window closed, however (finished, skipped, cancelled or its close button): a first-run setup is then
    /// settled for good, and what waited on it goes ahead.
    /// </summary>
    public void SetupClosed()
    {
        if (this.settings.GuideFirstSetup == FirstSetupPending)
        {
            this.settings.GuideFirstSetup = FirstSetupDone;
            this.logger.LogInformation("Get started: the first-run setup is settled");
        }
        this.firstSetup.TrySetResult();
    }

    /// <summary>The release running.</summary>
    public string Version => this.services.GetRequiredService<UpdateService>().CurrentVersion;

    /// <summary>Goals picked, a step done or undone. On the main thread.</summary>
    public event EventHandler? Changed;

    public IServiceProvider Services => this.services;

    Notches Notches => this.services.GetRequiredService<Notches>();

    /// <summary>The goals picked, or null before the person has picked (the tab asks).</summary>
    public IReadOnlyList<string>? Goals => this.settings.GuideGoals;

    /// <summary>Every step this computer can do, from the running chips, in goal and step order.</summary>
    public IReadOnlyList<GuideStepDefinition> AllSteps => this.chips.Running
        .SelectMany(c => c.GuideSteps)
        .Where(this.Available)
        .OrderBy(s => s.Order)
        .ToList();

    /// <summary>The goals that can be picked here: those with at least one step this computer can do.</summary>
    public IReadOnlyList<string> PickableGoals
    {
        get
        {
            var steps = this.AllSteps;
            return GuideGoals.Pickable.Where(g => steps.Any(s => s.GoalId == g)).ToList();
        }
    }

    /// <summary>The steps of the goals picked (the basics always), each with whether it's done now.</summary>
    public IReadOnlyList<GuideStepState> Steps
    {
        get
        {
            var kept = this.settings.GuideDone.ToHashSet();
            var steps = Arrange(this.AllSteps, this.Goals, kept, this.Check);
            // A try step whose check is true (set up before Notcho had a guide) counts, and is kept.
            var found = steps.Where(s => s.Done && s.Step.Kind == GuideStepKind.Try && !kept.Contains(s.Step.Id)).Select(s => s.Step.Id).ToList();
            if (found.Count > 0)
                this.dispatcher.Dispatch(() => found.ForEach(this.Keep));
            return steps;
        }
    }

    /// <summary>
    /// The rules, apart from the services so they can be tested: the basics' steps and then each picked goal's, in the
    /// picker's order and each goal's own; a setup step done while its check says so, a try step once kept or checked.
    /// </summary>
    public static IReadOnlyList<GuideStepState> Arrange(IEnumerable<GuideStepDefinition> steps, IReadOnlyList<string>? picked, IReadOnlySet<string> kept, Func<GuideStepDefinition, bool> check)
    {
        List<string> goals = [GuideGoals.Basics, .. GuideGoals.Pickable.Where(g => picked?.Contains(g) == true)];
        return steps
            .Where(s => goals.Contains(s.GoalId))
            .OrderBy(s => goals.IndexOf(s.GoalId))
            .ThenBy(s => s.Order)
            .Select(s => new GuideStepState(s, s.Kind == GuideStepKind.Setup ? check(s) : kept.Contains(s.Id) || check(s)))
            .ToList();
    }

    /// <summary>Every step picked is done.</summary>
    public bool AllDone => this.Goals != null && this.Steps.All(s => s.Done);

    /// <summary>The goals picked (the picker's Show me how), or none but the basics (Just the basics).</summary>
    public void Pick(IEnumerable<string> goals)
    {
        this.settings.GuideGoals = goals.Distinct().ToList();
        this.Raise();
    }

    /// <summary>Goals added to those picked (the what's-new page's Set them up).</summary>
    public void AddGoals(IEnumerable<string> goals) => this.Pick((this.Goals ?? []).Concat(goals));

    /// <summary>Opens the setup window.</summary>
    public void ShowSetup(SetupMode mode) => this.OpenSetup?.Invoke(mode);

    /// <summary>The goals with a step newer than <paramref name="since"/>, up to the release running, that can be set up here.</summary>
    public IReadOnlyList<string> NewGoals(string since)
    {
        var upTo = this.Version;
        var steps = this.AllSteps.Where(s => s.Since is { } v && ReleaseVersion.Compare(v, since) > 0 && ReleaseVersion.Compare(v, upTo) <= 0).ToList();
        return GuideGoals.Pickable.Where(g => steps.Any(s => s.GoalId == g)).ToList();
    }

    /// <summary>Back to the picker, keeping what's been done.</summary>
    public void PickAgain()
    {
        this.settings.GuideGoals = null;
        this.Raise();
    }

    /// <summary>Takes the tab off the strip (it stays in All tabs).</summary>
    public void LeaveStrip()
    {
        this.changingStrip = true;
        try
        {
            this.settings.StripTabs = this.settings.StripTabs.Where(t => t != TabId).ToList();
        }
        finally
        {
            this.changingStrip = false;
        }
    }

    public bool IsOnStrip => this.settings.StripTabs.Contains(TabId);

    /// <summary>A step's Do it, logged when it fails rather than lost.</summary>
    public async Task DoAsync(GuideStepDefinition step)
    {
        if (step.DoIt == null)
            return;
        try
        {
            await step.DoIt(this);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Get started: {Step}'s Do it", step.Id);
        }
        this.Recheck();
    }

    /// <summary>A step's Show me: its chip's tour.</summary>
    public Task ShowMeAsync(GuideStepDefinition step)
        => step.TourId is { } tour ? this.ShowTourAsync(step.ChipId, tour) : Task.CompletedTask;

    // IGuideContext

    public void OpenTab(string tab) => this.Notches.OpenPinned(tab);

    public void OpenSettings(string page) => ((INotches)this.Notches).OpenSettings(page);

    public async Task ShowTourAsync(string chipId, string tourId)
    {
        var tours = this.services.GetRequiredService<TourService>();
        var tour = this.chips.Running.SelectMany(c => c.Tours).FirstOrDefault(t => t.ChipId == chipId && t.Id == tourId);
        if (tour != null)
            await tours.RunAsync(tour);
    }

    // IRefreshable: while the tab shows, setup steps are checked again (a permission given in System Settings).

    public Task RefreshAsync(CancellationToken ct)
    {
        this.Recheck();
        return Task.CompletedTask;
    }

    /// <summary>Raises <see cref="Changed"/> if any step's done-ness changed since the tab last drew.</summary>
    public void Recheck()
    {
        if (this.Goals == null)
            return;
        var state = String.Join(",", this.Steps.Where(s => s.Done).Select(s => s.Step.Id));
        if (state != this.shownState)
            this.Raise();
    }

    /// <summary>
    /// Listens for marks (and keeps those made before it started), for the strip changed by the person, and on a new
    /// install opens the panel on the tab once Notcho has settled. A picked set that's all done takes the tab off the
    /// strip at the next start: the person saw "You're set" last time.
    /// </summary>
    public void Start()
    {
        if (this.started)
            return;
        this.started = true;
        foreach (var id in this.marks.Since)
            this.Keep(id);
        this.marks.Marked += (_, id) => this.dispatcher.Dispatch(() => this.Keep(id));
        this.settings.Changed += (_, key) =>
        {
            if (key == nameof(AppSettings.StripTabs) && !this.changingStrip)
                this.Keep(StripStep);
        };

        if (this.AllDone && this.IsOnStrip)
            this.LeaveStrip();
        else if (!this.settings.GuideOffered)
            this.Offer();
        this.settings.GuideOffered = true;

        // The setup window: the first time from the start, and after an update that brings something to set up, at
        // what's new (once per version, whatever they do with it). Someone from before it existed is asked about what's
        // new since the version they last toured.
        var newHere = this.Goals == null && !this.settings.HasOpenedATab() && this.settings.GuideSetupVersion.Length == 0;
        this.SetupSince = this.settings.GuideSetupVersion.Length > 0 ? this.settings.GuideSetupVersion
            : this.settings.ToursVersion.Length > 0 ? this.settings.ToursVersion : this.Version;
        var current = this.Version;
        var updated = ReleaseVersion.Compare(current, this.SetupSince) > 0;
        // A first-run setup stays pending, and opens at every start, until it's finished or cancelled.
        if (this.settings.GuideFirstSetup.Length == 0)
            this.settings.GuideFirstSetup = newHere ? FirstSetupPending : FirstSetupDone;
        var pending = this.settings.GuideFirstSetup == FirstSetupPending;
        if (pending)
            _ = this.OpenSoonAsync(SetupMode.Welcome);
        else
            this.firstSetup.TrySetResult();
        if (!pending && updated && this.NewGoals(this.SetupSince).Count > 0)
            _ = this.OpenSoonAsync(SetupMode.WhatsNew);
        this.settings.GuideSetupVersion = current;
    }

    /// <summary>Someone updating to a Notcho with a guide is given it once, first on their strip.</summary>
    void Offer()
    {
        if (this.IsOnStrip || this.Goals != null)
            return;
        this.changingStrip = true;
        try
        {
            this.settings.StripTabs = [TabId, .. this.settings.StripTabs];
        }
        finally
        {
            this.changingStrip = false;
        }
    }

    async Task OpenSoonAsync(SetupMode mode)
    {
        try
        {
            await Task.Delay(SettleAfterLaunch);
            this.dispatcher.Dispatch(() => this.ShowSetup(mode));
        }
        catch (Exception ex)
        {
            this.logger.LogDebug(ex, "Get started: opening the setup window at {Mode}", mode);
        }
    }

    /// <summary>A try step done: kept for good. Setup steps aren't kept; their check says.</summary>
    void Keep(string stepId)
    {
        var done = this.settings.GuideDone;
        if (done.Contains(stepId))
            return;
        this.settings.GuideDone = [.. done, stepId];
        this.logger.LogInformation("Get started: {Step} done", stepId);
        this.Raise();
    }

    bool Check(GuideStepDefinition step)
    {
        if (step.IsDone == null)
            return false;
        try
        {
            return step.IsDone(this.services);
        }
        catch (Exception ex)
        {
            this.logger.LogDebug(ex, "Get started: checking {Step}", step.Id);
            return false;
        }
    }

    bool Available(GuideStepDefinition step)
    {
        try
        {
            return step.IsAvailable(this.services);
        }
        catch (Exception ex)
        {
            this.logger.LogDebug(ex, "Get started: is {Step} available", step.Id);
            return false;
        }
    }

    void Raise() => this.dispatcher.Dispatch(() =>
    {
        this.shownState = this.Goals == null ? null : String.Join(",", this.Steps.Where(s => s.Done).Select(s => s.Step.Id));
        this.Changed?.Invoke(this, EventArgs.Empty);
    });
}

/// <summary>Starts the Get started tab's service with the chips.</summary>
sealed class GuideStart(GuideService guide) : IChipLifecycle
{
    public Task StartAsync(CancellationToken ct)
    {
        guide.Start();
        return Task.CompletedTask;
    }
}

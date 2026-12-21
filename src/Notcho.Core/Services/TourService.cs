using Microsoft.Extensions.Logging;
using Shiny;
using Shiny.Maui.Controls;
using Shiny.Maui.Controls.Desktop.Walkthrough;
using Notcho.Chips;
using Notcho.Views;

namespace Notcho.Services;

/// <summary>
/// Guided tours (see <see cref="ChipBuilder.Tour"/>), run with the controls' desktop walkthrough: the first-run tour on
/// a first launch, what's new after an update, a chip's tour the first time its tab opens, and any of them again from
/// Settings. One at a time; the panel is held open while one runs. Which have been shown is kept in the settings.
/// </summary>
[Singleton]
public sealed class TourService : ITourContext, IWalkthroughStore
{
    /// <summary>How long after launch the automatic tours wait, so the notch has settled first.</summary>
    static readonly TimeSpan SettleAfterLaunch = TimeSpan.FromSeconds(2);

    /// <summary>How long a step waits for its target to be drawn, and how long when it has another to point at.</summary>
    static readonly TimeSpan TargetWait = TimeSpan.FromSeconds(1.5);
    static readonly TimeSpan TargetWaitWithOther = TimeSpan.FromMilliseconds(400);

    readonly IServiceProvider services;
    readonly ChipRegistry chips;
    readonly AppSettings settings;
    readonly UpdateService updates;
    readonly IDispatcher dispatcher;
    readonly ILogger<TourService> logger;
    readonly TourServiceLocalized l;
    readonly SemaphoreSlim queue = new(1, 1);
    DesktopWalkthrough? current;
    bool openedPanel;
    bool started;

    public TourService(IServiceProvider services, ChipRegistry chips, AppSettings settings, UpdateService updates, IDispatcher dispatcher, ILogger<TourService> logger, Notcho.Services.TourServiceLocalized l)
    {
        this.services = services;
        this.chips = chips;
        this.settings = settings;
        this.updates = updates;
        this.dispatcher = dispatcher;
        this.logger = logger;
        this.l = l;
    }

    /// <summary>A tour started or ended. On the main thread.</summary>
    public event EventHandler? Changed;

    /// <summary>This platform can show tours (not under Wayland).</summary>
    public bool IsSupported => DesktopWalkthrough.IsSupported;

    public bool IsRunning => this.current != null;

    /// <summary>The tours Settings lists: every running chip's, but not the what's-new parts, which only make sense after an update.</summary>
    public IReadOnlyList<TourDefinition> All => this.chips.Running
        .SelectMany(c => c.Tours)
        .Where(t => t.Trigger is not TourTrigger.WhatsNewTrigger)
        .ToList();

    Notches Notches => this.services.GetRequiredService<Notches>();

    /// <summary>Whether tours start by themselves (what's new, a chip's first-open tour); Settings' switch.</summary>
    public bool Automatic
    {
        get => this.settings.ToursAutomatic;
        set => this.settings.ToursAutomatic = value;
    }

    /// <summary>A tour's name, in the app's language.</summary>
    public string TitleOf(TourDefinition tour) => tour.Title(this.services);


    // ---------------------------------------------------------------------------------------------
    // Starting by themselves
    // ---------------------------------------------------------------------------------------------

    /// <summary>Keeps the run flags in the settings, and shows the first-run or what's-new tour. Once, at startup.</summary>
    public void Start()
    {
        if (this.started)
            return;
        this.started = true;
        Shiny.Maui.Controls.Walkthrough.Store = this;
        if (this.IsSupported)
            _ = this.LaunchToursAsync();
    }

    async Task LaunchToursAsync()
    {
        try
        {
            await Task.Delay(SettleAfterLaunch);
            await this.WaitForAsync(() => Application.Current?.Windows.Count > 0, CancellationToken.None);

            var currentVersion = this.updates.CurrentVersion;
            var firstRun = this.All.Where(t => t.Trigger is TourTrigger.FirstRunTrigger).ToList();
            var newHere = !this.settings.HasOpenedATab() && this.settings.ToursVersion.Length == 0;

            if (newHere)
            {
                foreach (var tour in firstRun.Where(t => !this.HasRun(t.RunKey)))
                    await this.RunAsync(tour, replay: false, takeFocus: true);
            }
            else
            {
                // Someone who used Notcho before tours existed isn't shown the first-run tour now (it's in
                // Settings), only what's new since the version they last saw.
                var since = this.settings.ToursVersion.Length > 0 ? this.settings.ToursVersion : "0.0";
                if (this.settings.ToursAutomatic && this.WhatsNew(since, currentVersion) is { } whatsNew)
                    await this.RunAsync(whatsNew, replay: true, takeFocus: false);
                foreach (var tour in firstRun)
                    this.SetHasRun(tour.RunKey, true);
            }

            this.settings.ToursVersion = currentVersion;
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "The launch tours didn't run");
        }
    }

    /// <summary>
    /// One tour of every what's-new step from a version after <paramref name="since"/> up to <paramref name="upTo"/>,
    /// in chip order; null when there are none.
    /// </summary>
    public TourDefinition? WhatsNew(string since, string upTo)
    {
        var steps = WhatsNewSteps(this.chips.Running.SelectMany(c => c.Tours), since, upTo);
        if (steps.Count == 0)
            return null;

        var version = steps.Select(s => s.Since!).MaxBy(v => v, Comparer<string>.Create((a, b) => ReleaseVersion.Compare(a, b) ?? 0))!;
        return new TourDefinition("whats-new", CoreChip.ChipId, 1, TourTrigger.WhatsNew, _ => this.l.WhatsNewFormat(version), steps);
    }

    /// <summary>The what's-new tours' steps from a release after <paramref name="since"/> up to <paramref name="upTo"/>, in order.</summary>
    public static IReadOnlyList<TourStepDefinition> WhatsNewSteps(IEnumerable<TourDefinition> tours, string since, string upTo) => tours
        .Where(t => t.Trigger is TourTrigger.WhatsNewTrigger)
        .SelectMany(t => t.Steps)
        .Where(s => s.Since is { } v && ReleaseVersion.Compare(v, since) > 0 && ReleaseVersion.Compare(v, upTo) <= 0)
        .ToList();

    /// <summary>A tab opened: its chip's first-open tour, if it hasn't been shown.</summary>
    public void TabOpened(string tab)
    {
        if (!this.IsSupported || this.IsRunning || !this.settings.ToursAutomatic)
            return;

        var tour = this.All.FirstOrDefault(t => t.Trigger is TourTrigger.FirstTabOpenTrigger open && open.TabId == tab && !this.HasRun(t.RunKey));
        if (tour != null)
            _ = this.RunAsync(tour, replay: false, takeFocus: true);
    }


    // ---------------------------------------------------------------------------------------------
    // Running
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Runs a tour once the one before it (if any) has ended. Not a second time unless <paramref name="replay"/>
    /// (Settings' Show). <paramref name="takeFocus"/> brings Notcho forward for the keyboard; a tour that appears by
    /// itself doesn't, until its card is clicked.
    /// </summary>
    public async Task RunAsync(TourDefinition definition, bool replay = true, bool takeFocus = true)
    {
        if (!this.IsSupported || definition.Steps.Count == 0)
            return;

        await this.queue.WaitAsync();
        try
        {
            if (!replay && this.HasRun(definition.RunKey))
                return;

            var tour = this.Build(definition, takeFocus);
            this.current = tour;
            this.Raise();
            await tour.RunAsync();
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Tour {Tour} stopped", definition.RunKey);
        }
        finally
        {
            this.current = null;
            if (this.openedPanel)
            {
                this.openedPanel = false;
                this.Notches.FoldAway();
            }
            this.queue.Release();
            this.Raise();
        }
    }

    DesktopWalkthrough Build(TourDefinition definition, bool takeFocus)
    {
        var tour = new DesktopWalkthrough
        {
            RememberRunKey = definition.RunKey,
            NextText = this.l.Next,
            BackText = this.l.Back,
            SkipText = this.l.Skip,
            FinishText = this.l.Done,
            TakeFocus = takeFocus,
            OverlayOpacity = 0.55,
            RingColor = Ui.Blue,
            RingThickness = 2,
            HighlightPadding = 6,
            HighlightCornerRadius = 12
        };

        foreach (var step in definition.Steps)
        {
            var target = step.Target;
            tour.Steps.Add(new DesktopWalkthroughStep
            {
                Name = target,
                Title = step.Title(this.services),
                Text = step.Text(this.services),
                Placement = step.Placement,
                Highlight = step.Highlight,
                AllowTargetInteraction = step.AllowInteraction,
                TargetResolver = target is null ? null : () => Find(target) ?? (step.Otherwise is { } otherwise ? Find(otherwise) : null),
                PrepareAsync = step.Prepare is { } prepare ? ct => this.PrepareAsync(step, prepare, ct) : null,
                AdvanceWhen = step.AdvanceWhen is { } when ? ct => when(this, ct) : null
            });
        }
        return tour;
    }

    /// <summary>
    /// Gets the app ready for a step, then waits for what it points at to be drawn: the walkthrough itself gives up on a
    /// target that isn't there at once, and a tab that has just been opened isn't yet. Not for long, as it may never come.
    /// </summary>
    async Task PrepareAsync(TourStepDefinition step, Func<ITourContext, CancellationToken, Task> prepare, CancellationToken ct)
    {
        await prepare(this, ct);
        if (step.Target is not { } target)
            return;
        var until = DateTime.UtcNow + (step.Otherwise == null ? TargetWait : TargetWaitWithOther);
        while (Find(target) == null && DateTime.UtcNow < until)
            await Task.Delay(30, ct);
    }

    /// <summary>The view with this tour name in any of the app's windows, the first that's showing.</summary>
    public static VisualElement? Find(string name) => Named().FirstOrDefault(v => Tours.GetName(v) == name);

    /// <summary>Every view named for tours that's showing in any of the app's windows.</summary>
    public static IEnumerable<VisualElement> Named()
    {
        var windows = Application.Current?.Windows ?? [];
        return windows
            .Select(w => w.Page)
            .OfType<Page>()
            .SelectMany(Descendants)
            .OfType<VisualElement>()
            .Where(v => Tours.GetName(v) is not null && v.IsVisible && v.Width > 0)
            .ToList();
    }

    static IEnumerable<IVisualTreeElement> Descendants(IVisualTreeElement root)
    {
        yield return root;
        foreach (var child in root.GetVisualChildren().SelectMany(Descendants))
            yield return child;
    }

    /// <summary>The running tour's next step, as its button does (DevFlow).</summary>
    internal void Next() => this.current?.Next();

    /// <summary>Stops the tour that's running, if any.</summary>
    public void Stop() => this.current?.Stop();

    void Raise() => this.dispatcher.Dispatch(() => this.Changed?.Invoke(this, EventArgs.Empty));


    // ---------------------------------------------------------------------------------------------
    // ITourContext: what a step can do
    // ---------------------------------------------------------------------------------------------

    IServiceProvider ITourContext.Services => this.services;

    public bool IsPanelOpen => this.Notches.IsPanelOpen;

    public Task OpenPanelAsync(string tab, CancellationToken cancellationToken)
    {
        this.openedPanel = true;
        this.Notches.OpenPinned(tab);
        return Task.CompletedTask;
    }

    public Task ClosePanelAsync(CancellationToken cancellationToken)
    {
        this.Notches.FoldAway();
        return Task.CompletedTask;
    }

    public Task OpenSettingsAsync(string page, CancellationToken cancellationToken)
    {
        // Settings show in the panel, so it's folded away after as it is for a tab.
        this.openedPanel = true;
        ((INotches)this.Notches).OpenSettings(page);
        return Task.CompletedTask;
    }

    public async Task WaitForAsync(Func<bool> condition, CancellationToken cancellationToken)
    {
        while (!condition())
            await Task.Delay(150, cancellationToken);
    }


    // ---------------------------------------------------------------------------------------------
    // IWalkthroughStore: which tours have been shown, in the settings
    // ---------------------------------------------------------------------------------------------

    public bool HasRun(string key) => this.settings.ToursSeen.Contains(key);

    public void SetHasRun(string key, bool value)
    {
        var seen = this.settings.ToursSeen.Where(k => k != key);
        this.settings.ToursSeen = (value ? seen.Append(key) : seen).ToList();
    }
}


/// <summary>Holds every notch's panel open while a tour runs, so it doesn't close when the pointer leaves for the card.</summary>
sealed class TourNotch(TourService tours) : NotchBehaviour
{
    public override void Attach(INotch notch)
    {
    }

    public override bool HoldsOpen(INotch notch) => tours.IsRunning;
}


/// <summary>Tours from launch: the run flags in the settings, and the first-run or what's-new tour.</summary>
sealed class TourStart(TourService tours) : IChipLifecycle
{
    public Task StartAsync(CancellationToken ct)
    {
        tours.Start();
        return Task.CompletedTask;
    }
}

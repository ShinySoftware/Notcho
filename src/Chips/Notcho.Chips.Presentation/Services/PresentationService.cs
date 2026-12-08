using Microsoft.Extensions.Logging;
using Notcho.Chips;

namespace Notcho.Services;

/// <summary>
/// Presentation mode as a profile: one switch that runs every chip's step the profile includes (Remote, the monitors'
/// resolutions, the appearance, the desktop's icons and the Dock, Focus, keeping the screen on, the slide keys, phones'
/// mouse and keyboard) and puts every one of them back the way it was.
/// </summary>
/// <remarks>
/// <para>
/// <b>Only what Notcho changed is put back, and only to what it was.</b> Each step changes only what isn't already the way
/// a presentation wants it, and stopping puts back only what it changed, even if it was changed again during the talk.
/// </para>
/// <para>
/// <b>A quit doesn't strand the desktop.</b> Each step writes what's still changed to its settings before it changes it,
/// puts it back on the way out, and puts it back the next time Notcho starts if it didn't get the chance.
/// </para>
/// <para>
/// Every step starts at once, in order, without waiting for the one before: some take seconds (a Focus shortcut, reading
/// the monitors), and each says how it went on the report as it finishes.
/// </para>
/// </remarks>
/// <remarks>Registered as itself: Shiny's generator would otherwise register it only by its interfaces.</remarks>
[Singleton(AsSelf = true)]
public sealed class PresentationService : IPresentationMode
{
    /// <summary>The one profile there is for now. Steps keep their options under it, so more can come.</summary>
    public const string Profile = "default";

    readonly IChipHost chips;
    readonly IDispatcher dispatcher;
    readonly ILogger<PresentationService> logger;
    PresentationReport? report;
    /// <summary>
    /// Each step's last start or stop: the next waits for it, so a quick off-and-on never has a step starting while it's
    /// still putting back (or the other way round). Steps still run side by side.
    /// </summary>
    readonly Dictionary<string, Task> running = [];

    public PresentationService(IChipHost chips, IDispatcher dispatcher, ILogger<PresentationService> logger)
    {
        this.chips = chips;
        this.dispatcher = dispatcher;
        this.logger = logger;
        AppDomain.CurrentDomain.ProcessExit += (_, _) => this.PutBackNow();
    }

    /// <summary>The steps this computer can do, in order.</summary>
    public IReadOnlyList<IPresentationStep> Steps => this.chips.PresentationSteps.Where(s => s.CanDo).ToList();

    public bool IsOn => this.report != null;

    /// <summary>What the running mode changed, to show on the deck's card. Empty while it's off.</summary>
    public IReadOnlyList<string> Done => this.report?.Done ?? [];

    /// <summary>What the running mode couldn't do, and why.</summary>
    public IReadOnlyList<string> Problems => this.report?.Problems ?? [];

    /// <summary>A sentence saying what starting the mode does, for a tooltip where the profile isn't shown.</summary>
    public string Summary => PresentationPlan.Summary(this.Steps.Select(s => s.Describe(Profile)).OfType<string>().ToList());

    /// <summary>The mode, or what it changed, changed. On the main thread.</summary>
    public event EventHandler? Changed;

    public void Toggle()
    {
        if (this.IsOn)
            this.Stop();
        else
            this.Start();
    }

    /// <summary>Starts every step the profile includes.</summary>
    public void Start()
    {
        if (this.IsOn)
            return;
        var report = new PresentationReport(() => this.dispatcher.Dispatch(this.RaiseChanged));
        this.report = report;
        var included = this.Steps.Where(s => s.IsIncluded(Profile)).ToList();
        foreach (var step in included)
            this.Queue(step, s => s.StartAsync(Profile, report, CancellationToken.None), "start");
        this.RaiseChanged();
    }

    /// <summary>Puts back everything this run changed: every step is asked, and puts back only what it did.</summary>
    public void Stop()
    {
        if (this.report is not { } report)
            return;
        report.IsCurrent = false;
        this.report = null;
        var steps = this.Steps;
        foreach (var step in steps)
            this.Queue(step, s => s.StopAsync(CancellationToken.None), "stop");
        this.RaiseChanged();
    }

    /// <summary>On the way out, everything still changed goes back at once: there's no later to answer on.</summary>
    void PutBackNow()
    {
        var steps = this.Steps;
        foreach (var step in steps)
        {
            try
            {
                step.PutBackNow();
            }
            catch (Exception ex)
            {
                this.logger.LogWarning(ex, "Presentation step {Step} couldn't put back on the way out", step.Id);
            }
        }
    }

    void Queue(IPresentationStep step, Func<IPresentationStep, Task> run, string what)
    {
        var before = this.running.GetValueOrDefault(step.Id) ?? Task.CompletedTask;
        this.running[step.Id] = this.RunAsync(before, step, run, what);
    }

    async Task RunAsync(Task before, IPresentationStep step, Func<IPresentationStep, Task> run, string what)
    {
        try
        {
            // Never faults: each run catches its own.
            await before;
            await run(step);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Presentation step {Step} couldn't {What}", step.Id, what);
        }
    }

    void RaiseChanged() => this.Changed?.Invoke(this, EventArgs.Empty);
}

using Microsoft.Extensions.Logging;
using Notcho.Chips;

namespace Notcho.Services;

/// <summary>
/// Presentation mode as named modes ("Presentation", "Talk", "Video call"): one switch that runs every chip's step the
/// mode includes (Remote, the monitors' resolutions, the appearance, the desktop's icons and the Dock, Focus, the lights,
/// keeping the screen on, the slide keys, phones' mouse and keyboard) and puts every one of them back the way it was.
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
/// <para>
/// <b>One mode at a time.</b> The first mode ("default") is the settings presentation mode always had; each other keeps its
/// options with each step (see <see cref="IPresentationOption"/>), its name in <see cref="DesktopSettings.PresentProfiles"/>.
/// While one runs, another can't be picked or started: stopping puts everything back first.
/// </para>
/// </remarks>
/// <remarks>Registered as itself: Shiny's generator would otherwise register it only by its interfaces.</remarks>
[Singleton(AsSelf = true)]
public sealed class PresentationService : IPresentationMode
{
    readonly IChipHost chips;
    readonly IDispatcher dispatcher;
    readonly DesktopSettings settings;
    readonly PresentationServiceLocalized l;
    readonly ILogger<PresentationService> logger;
    PresentationReport? report;
    /// <summary>
    /// Each step's last start or stop: the next waits for it, so a quick off-and-on never has a step starting while it's
    /// still putting back (or the other way round). Steps still run side by side.
    /// </summary>
    readonly Dictionary<string, Task> running = [];

    /// <summary>Tells Get started when the person has done one of its steps.</summary>
    readonly GuideMarks? guide;

    public PresentationService(IChipHost chips, IDispatcher dispatcher, DesktopSettings settings, Notcho.Services.PresentationServiceLocalized l, ILogger<PresentationService> logger, GuideMarks? guide = null)
    {
        this.guide = guide;
        this.chips = chips;
        this.dispatcher = dispatcher;
        this.settings = settings;
        this.l = l;
        this.logger = logger;
        // Modes added, renamed or deleted on another computer (Settings sync) show here at once.
        settings.Changed += (_, key) =>
        {
            if (key == nameof(DesktopSettings.PresentProfiles) && !this.saving)
                this.dispatcher.Dispatch(this.RaiseChanged);
        };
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
    public string Summary => this.SummaryOf(this.Running ?? this.Selected);

    /// <summary>What starting a mode does, as a sentence.</summary>
    public string SummaryOf(string profileId) => PresentationPlan.Summary(this.Steps.Select(s => s.Describe(profileId)).OfType<string>().ToList());

    /// <summary>The mode or what it changed, or the modes themselves, changed. On the main thread.</summary>
    public event EventHandler? Changed;

    // ---------------------------------------------------------------------------------------------
    // Modes
    // ---------------------------------------------------------------------------------------------

    /// <summary>Every mode, the first ("default") first.</summary>
    public IReadOnlyList<PresentMode> Modes => PresentModes.Parse(this.settings.PresentProfiles, this.l.DefaultModeName);

    /// <summary>The mode the tab shows and its switch starts: the one picked, or the first when that's gone.</summary>
    public string Selected
    {
        get
        {
            var picked = this.settings.PresentProfile;
            return this.Modes.Any(m => m.Id == picked) ? picked : PresentationProfiles.Default;
        }
    }

    /// <summary>The mode that's running, or null.</summary>
    public string? Running { get; private set; }

    public string ModeName => this.NameOf(this.Running ?? this.Selected);

    /// <summary>A mode's name; the first mode's for one that's gone.</summary>
    public string NameOf(string? profileId)
    {
        var modes = this.Modes;
        return (modes.FirstOrDefault(m => m.Id == profileId) ?? modes[0]).Name;
    }

    /// <summary>
    /// Picks the mode the tab shows and its switch starts. Not while presenting: only one mode runs at a time, and the
    /// tab shows the one that is.
    /// </summary>
    public void Select(string profileId)
    {
        if (this.IsOn || this.Modes.All(m => m.Id != profileId))
            return;
        this.settings.PresentProfile = profileId == PresentationProfiles.Default ? "" : profileId;
        this.RaiseChanged();
    }

    /// <summary>A new mode with nothing turned on, picked. Its id.</summary>
    public string Add()
    {
        var modes = this.Modes;
        var id = PresentModes.NewId(modes);
        this.Save([.. modes, new PresentMode(id, this.l.NewModeNameFormat(id["mode-".Length..]))]);
        this.Select(id);
        return id;
    }

    /// <summary>The starters not added yet, in order.</summary>
    public IReadOnlyList<PresentStarter> StartersLeft
    {
        get
        {
            var modes = this.Modes;
            return PresentModes.Starters.Where(s => modes.All(m => m.Id != s.Id)).ToList();
        }
    }

    /// <summary>A starter's name, in the language Notcho is shown in.</summary>
    public string StarterName(PresentStarter starter) => starter.Id switch
    {
        PresentModes.Talk => this.l.StarterTalk,
        PresentModes.VideoCall => this.l.StarterVideoCall,
        _ => this.l.StarterRecording
    };

    /// <summary>
    /// Adds a starter, with the options it names turned on and every other off, and picks it. Nothing when it's there
    /// already (it keeps what it was changed to).
    /// </summary>
    public void AddStarter(string starterId)
    {
        var starter = PresentModes.Starters.FirstOrDefault(s => s.Id == starterId);
        var modes = this.Modes;
        if (starter == null || modes.Any(m => m.Id == starterId))
            return;
        var options = this.AllOptions();
        foreach (var option in options)
            option.Write(starter.Id, starter.Options.GetValueOrDefault(option.Name));
        this.Save([.. modes, new PresentMode(starter.Id, this.StarterName(starter))]);
        this.Select(starter.Id);
    }

    /// <summary>A copy of a mode, every option as it has it, picked. Its id.</summary>
    public string? Duplicate(string profileId)
    {
        var modes = this.Modes;
        if (modes.FirstOrDefault(m => m.Id == profileId) is not { } from)
            return null;
        var id = PresentModes.NewId(modes);
        var options = this.AllOptions();
        foreach (var option in options)
            option.Write(id, option.Read(profileId));
        this.Save([.. modes, new PresentMode(id, PresentModes.CleanName(this.l.CopyNameFormat(from.Name)))]);
        this.Select(id);
        return id;
    }

    /// <summary>Renames a mode; a name left empty keeps the one it had.</summary>
    /// <param name="announce">
    /// False from the name's own box, which saves as it's typed: a rebuild of the tab under it would take the box away
    /// mid-word. The pills show the name at the next rebuild.
    /// </param>
    public void Rename(string profileId, string name, bool announce = true)
    {
        var clean = PresentModes.CleanName(name);
        var modes = this.Modes;
        if (clean.Length == 0 || modes.All(m => m.Id != profileId))
            return;
        this.Save(modes.Select(m => m.Id == profileId ? m with { Name = clean } : m).ToList(), announce);
    }

    /// <summary>
    /// Deletes a mode and every option it kept. Never the first, and never the one that's running; the first is picked
    /// when it was the one picked.
    /// </summary>
    public void Delete(string profileId)
    {
        var modes = this.Modes;
        if (profileId == PresentationProfiles.Default || profileId == this.Running || modes.All(m => m.Id != profileId))
            return;
        var options = this.AllOptions();
        foreach (var option in options)
            option.Remove(profileId);
        if (this.settings.PresentProfile == profileId)
            this.settings.PresentProfile = "";
        this.Save(modes.Where(m => m.Id != profileId).ToList());
    }

    /// <summary>Every step's options, whether this computer can do the step or not: a mode keeps them all.</summary>
    IReadOnlyList<IPresentationOption> AllOptions() => this.chips.PresentationSteps.SelectMany(s => s.Options).DistinctBy(o => o.Name).ToList();

    void Save(IReadOnlyList<PresentMode> modes, bool announce = true)
    {
        this.saving = true;
        try
        {
            this.settings.PresentProfiles = PresentModes.Format(modes, this.l.DefaultModeName);
        }
        finally
        {
            this.saving = false;
        }
        if (announce)
            this.RaiseChanged();
    }

    /// <summary>Saving the modes here: the settings' own change isn't announced as well (it's for a change from elsewhere).</summary>
    bool saving;

    // ---------------------------------------------------------------------------------------------
    // Presenting
    // ---------------------------------------------------------------------------------------------

    /// <summary>Stops the mode that's running, or starts the one picked.</summary>
    public void Toggle() => this.Toggle(null);

    /// <summary>
    /// Stops the mode that's running, whichever it is, or starts <paramref name="profileId"/> (the one picked when null).
    /// A deck key for one mode pressed while another runs stops that one rather than switching: everything is put back
    /// first, and the next press starts the key's.
    /// </summary>
    public void Toggle(string? profileId)
    {
        if (this.IsOn)
            this.Stop();
        else
            this.Start(profileId);
    }

    /// <summary>Starts every step the mode includes: the one picked when none is given, the first for one that's gone.</summary>
    public void Start(string? profileId = null)
    {
        if (this.IsOn)
            return;
        var wanted = profileId ?? this.Selected;
        var mode = this.Modes.Any(m => m.Id == wanted) ? wanted : PresentationProfiles.Default;
        var report = new PresentationReport(() => this.dispatcher.Dispatch(this.RaiseChanged));
        this.report = report;
        this.Running = mode;
        this.guide?.Mark(PresentationGuide.Presented);
        var included = this.Steps.Where(s => s.IsIncluded(mode)).ToList();
        foreach (var step in included)
            this.Queue(step, s => s.StartAsync(mode, report, CancellationToken.None), "start");
        this.RaiseChanged();
    }

    /// <summary>Puts back everything this run changed: every step is asked, and puts back only what it did.</summary>
    public void Stop()
    {
        if (this.report is not { } report)
            return;
        report.IsCurrent = false;
        this.report = null;
        this.Running = null;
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

/// <summary>Presentation's Get started steps, by id (stored once done: never renamed).</summary>
public static class PresentationGuide
{
    /// <summary>Presentation mode was turned on.</summary>
    public const string Presented = "presentation.mode";
}

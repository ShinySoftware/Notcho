using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;

namespace Notcho.Chips;

/// <summary>
/// Presentation mode keeping the screen on: a session of its own, unless one is already running, which is left alone (and
/// keeps running afterwards). Someone stopping it by hand during the talk means there's nothing left to stop.
/// </summary>
sealed class AwakePresentationStep : IPresentationStep
{
    readonly KeepAwakeService awake;
    readonly AwakeSettings settings;
    readonly AwakePresentationStepLocalized l;
    bool started;

    public AwakePresentationStep(KeepAwakeService awake, AwakeSettings settings, AwakePresentationStepLocalized l)
    {
        this.awake = awake;
        this.settings = settings;
        this.l = l;
        awake.StateChanged += (_, _) =>
        {
            if (!awake.IsActive)
                this.started = false;
        };
    }

    public string Id => "awake.keep";
    public int Order => 60;
    public bool CanDo => true;

    public bool IsIncluded(string profileId) => this.settings.PresentKeepAwake;

    public string? Describe(string profileId) => this.IsIncluded(profileId) ? this.l.KeepsScreenOn : null;

    public void BuildSettings(PresentationSettings page)
        => page.WhenItStarts.Cells.Add(Switch(this.l.PresentKeepAwake, "cup.and.saucer.fill", Ui.Yellow, this.settings.PresentKeepAwake, on =>
        {
            this.settings.PresentKeepAwake = on;
            page.Rebuild();
        }));

    public Task StartAsync(string profileId, PresentationReport report, CancellationToken ct)
    {
        if (this.awake.IsActive)
            return Task.CompletedTask;
        this.awake.Start(null, keepDisplayOn: true);
        this.started = true;
        report.Did(this.l.KeptAwake);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        if (this.started && this.awake.IsActive)
            this.awake.Stop();
        this.started = false;
        return Task.CompletedTask;
    }

    /// <summary>A session ends with the app anyway.</summary>
    public void PutBackNow()
    {
    }

    public Task PutBackLeftoversAsync(CancellationToken ct) => Task.CompletedTask;
}

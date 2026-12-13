using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;

namespace Notcho.Chips;

/// <summary>
/// Presentation mode keeping the computer and the screen on: a hold of its own, apart from any session, so one started
/// or running during the talk carries on afterwards as it was. Someone stopping it by hand during the talk means there's
/// nothing left to stop.
/// </summary>
sealed class AwakePresentationStep : IPresentationStep
{
    readonly KeepAwakeService awake;
    readonly AwakeSettings settings;
    readonly AwakePresentationStepLocalized l;
    readonly PresentationOption<bool> keep;

    public AwakePresentationStep(KeepAwakeService awake, AwakeSettings settings, AwakePresentationStepLocalized l)
    {
        this.awake = awake;
        this.settings = settings;
        this.l = l;
        var store = new PresentationOptionStore(() => settings.AwakePresentProfiles, v => settings.AwakePresentProfiles = v);
        this.keep = store.Flag(nameof(AwakeSettings.PresentKeepAwake), () => settings.PresentKeepAwake, v => settings.PresentKeepAwake = v);
    }

    public string Id => "awake.keep";
    public int Order => 60;
    public bool CanDo => true;

    public IEnumerable<IPresentationOption> Options => [this.keep];

    public bool IsIncluded(string profileId) => this.keep[profileId];

    public string? Describe(string profileId) => this.IsIncluded(profileId) ? this.l.KeepsScreenOn : null;

    public void BuildSettings(PresentationSettings page)
        => page.WhenItStarts.Cells.Add(Switch(this.l.PresentKeepAwake, "cup.and.saucer.fill", Ui.Yellow, this.keep[page.ProfileId], on =>
        {
            this.keep.Set(page.ProfileId, on);
            page.Rebuild();
        }));

    public Task StartAsync(string profileId, PresentationReport report, CancellationToken ct)
    {
        var already = this.awake.IsActive;
        this.awake.HoldForPresentation();
        if (!already)
            report.Did(this.l.KeptAwake);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        this.awake.ReleasePresentation();
        return Task.CompletedTask;
    }

    /// <summary>A session ends with the app anyway.</summary>
    public void PutBackNow()
    {
    }

    public Task PutBackLeftoversAsync(CancellationToken ct) => Task.CompletedTask;
}

using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;

namespace Notcho.Chips;

/// <summary>
/// Presentation mode starting Notcho's slide show, when asked (off until turned on): the open deck, or the most recent
/// one. Ending presentation mode ends the show it started. Nothing to put back after a quit: the show goes with Notcho.
/// </summary>
sealed class SlideShowPresentationStep(PresenterShowService shows, DesktopSettings settings, SlideShowPresentationStepLocalized l) : IPresentationStep
{
    /// <summary>This run started the show.</summary>
    bool started;

    readonly PresentationOption<bool> include = settings.PresentOptions.Flag(nameof(DesktopSettings.PresentStartSlideShow), () => settings.PresentStartSlideShow, v => settings.PresentStartSlideShow = v);

    public string Id => "slides.show";

    /// <summary>Last: the desktop is ready (icons, Dock, Focus) before the slides cover a display.</summary>
    public int Order => 95;

    public bool CanDo => shows.CanPresent;

    public IEnumerable<IPresentationOption> Options => [this.include];

    public bool IsIncluded(string profileId) => this.include[profileId] && shows.CanPresent;

    public string? Describe(string profileId) => this.IsIncluded(profileId) ? l.StartsShow : null;

    public void BuildSettings(PresentationSettings page)
    {
        var include = Switch(l.StartSlideShow, "play.rectangle.on.rectangle", Ui.Green, this.include[page.ProfileId], on =>
        {
            this.include.Set(page.ProfileId, on);
            page.Rebuild();
        });
        include.Description = l.StartSlideShowNote;
        page.WhenItStarts.Cells.Add(include);
    }

    public async Task StartAsync(string profileId, PresentationReport report, CancellationToken ct)
    {
        var problem = await shows.StartForPresentationAsync();
        this.started = problem == null;
        if (problem == null)
            report.Did(l.Started);
        else
            report.Problem(problem);
    }

    public Task StopAsync(CancellationToken ct)
    {
        if (this.started)
            shows.End();
        this.started = false;
        return Task.CompletedTask;
    }

    public void PutBackNow()
    {
    }

    public Task PutBackLeftoversAsync(CancellationToken ct) => Task.CompletedTask;
}

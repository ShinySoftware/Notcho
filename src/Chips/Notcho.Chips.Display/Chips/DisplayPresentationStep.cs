using Microsoft.Extensions.Logging;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;

namespace Notcho.Chips;

/// <summary>
/// Presentation mode's resolutions: each saved monitor set to its mode at once (a profile is a deliberate choice, so no
/// keep-or-revert trial), and put back afterwards. One a monitor doesn't offer any more is skipped and said.
/// </summary>
/// <remarks>
/// A resolution on a Mac needs no record: it's set for Notcho only, and macOS puts it back itself. Elsewhere what each
/// monitor goes back to is written first, and put back the next time Notcho starts if it quit too soon.
/// </remarks>
sealed class DisplayPresentationStep(DisplayService displays, DisplaySettings settings, ILogger<DisplayPresentationStep> logger, DisplayPresentationStepLocalized l) : IPresentationStep
{
    /// <summary>This run's resolution work, which goes on after Start returns.</summary>
    Task running = Task.CompletedTask;
    IReadOnlyList<DisplayChange> changed = [];

    /// <summary>Whether a mode sets the resolutions; which resolutions is the same for every mode (they're this computer's monitors).</summary>
    readonly PresentationOption<bool> include = new PresentationOptionStore(() => settings.DisplayPresentProfiles, v => settings.DisplayPresentProfiles = v)
        .Flag(nameof(DisplaySettings.PresentDisplays), () => settings.PresentDisplays, v => settings.PresentDisplays = v);

    public string Id => "display.resolutions";
    public int Order => 20;
    public bool CanDo => displays.IsSupported;

    public IEnumerable<IPresentationOption> Options => [this.include];

    public bool IsIncluded(string profileId) => this.include[profileId] && settings.PresentDisplayModes.Count > 0;

    public string? Describe(string profileId)
    {
        if (!this.IsIncluded(profileId))
            return null;
        var count = settings.PresentDisplayModes.Count;
        return count == 1 ? l.SetsOneResolution : l.SetsResolutionsFormat(count);
    }

    public Task StartAsync(string profileId, PresentationReport report, CancellationToken ct)
    {
        this.changed = [];
        this.running = this.SetAsync(settings.PresentDisplayModes, report);
        return Task.CompletedTask;
    }

    /// <summary>Reads the monitors as they are, then sets each saved resolution that's connected and offered.</summary>
    async Task SetAsync(IReadOnlyList<SavedDisplayMode> saved, PresentationReport report)
    {
        // A Display tab trial waiting to be kept would go back over the profile's mode when its time ran out.
        if (displays.Pending != null)
            displays.RevertMode();
        var monitors = await displays.ReadNowAsync();
        if (!report.IsCurrent)
            return;

        var match = DisplayPlan.MatchDisplays(saved, Connected(monitors));
        foreach (var problem in match.Problems)
            report.Problem(l.DisplayProblemFormat(problem));
        foreach (var skipped in match.Skipped)
            report.Did(l.SkippedFormat(skipped));
        foreach (var change in match.Changes)
        {
            var applied = await displays.SetSessionModeAsync(change.MonitorId, change.Target);
            if (applied)
            {
                this.changed = [.. this.changed, change];
                if (!displays.SessionModesEndWithApp)
                    settings.PresentRestoreDisplays = DisplayPlan.DisplayRecords(this.changed);
            }
            if (applied)
                report.Did(l.MonitorAtFormat(change.MonitorName, DisplayModes.Describe(change.Target)));
            else
                report.Problem(l.MonitorNotSetFormat(change.MonitorName, DisplayModes.Describe(change.Target)));
        }
    }

    /// <summary>Once the run's resolutions are all set, puts each monitor back to the mode it had before.</summary>
    public async Task StopAsync(CancellationToken ct)
    {
        await this.running;
        var changes = this.changed;
        this.changed = [];
        if (changes.Count == 0)
            return;
        var monitors = await displays.ReadNowAsync();
        foreach (var (id, name, mode) in DisplayPlan.Restore(changes, Connected(monitors)))
        {
            var applied = await displays.SetSessionModeAsync(id, mode);
            if (!applied)
                logger.LogWarning("Couldn't put {Monitor} back to {Mode}", name, DisplayModes.Describe(mode));
        }
        settings.PresentRestoreDisplays = [];
    }

    public void PutBackNow()
    {
        var records = SavedDisplayMode.ParseAll(settings.PresentRestoreDisplays);
        if (records.Count == 0)
            return;
        var all = records.Select(r => displays.SetSessionModeNow(r.MonitorId, r.Mode)).ToList();
        if (all.All(ok => ok))
            settings.PresentRestoreDisplays = [];
    }

    public async Task PutBackLeftoversAsync(CancellationToken ct)
    {
        var records = settings.PresentRestoreDisplays;
        if (records.Length == 0)
            return;
        var monitors = await displays.ReadNowAsync();
        foreach (var (monitor, mode) in DisplayPlan.LeftoverDisplays(records, Connected(monitors)))
            await displays.SetSessionModeAsync(monitor.Id, mode);
        settings.PresentRestoreDisplays = [];
    }

    /// <summary>
    /// Each monitor's sizes laid out to pick from, as the Display tab shows them, with Leave for a monitor the talk
    /// shouldn't touch. The size it has now is marked, so picking it keeps things as they are. Always here, so the
    /// monitors are set up right in Settings: picking a size turns resolutions on.
    /// </summary>
    public void BuildSettings(PresentationSettings page)
    {
        displays.RefreshIfStale();
        var section = page.AddSection(l.PresentResolutions, l.PresentResolutionsFooter);
        // The switch sits with the monitors it's about.
        section.Cells.Add(Switch(l.PresentSetResolutions, "display", Ui.Teal, this.include[page.ProfileId], on =>
        {
            this.include.Set(page.ProfileId, on);
            page.Rebuild();
        }));
        var monitors = displays.Monitors.Where(m => m.Info.CanChangeResolution).ToList();
        if (monitors.Count == 0)
        {
            section.Cells.Add(new LabelCell { Title = displays.IsLoading ? l.PresentReadingMonitors : l.PresentNoMonitor, IsSelectable = false });
            return;
        }
        foreach (var monitor in monitors)
        {
            var mine = settings.PresentDisplayModes.FirstOrDefault(m => m.MonitorId == monitor.Info.Id);
            void Pick(DisplayMode? mode)
            {
                settings.PresentDisplayModes = DisplayPlan.WithMode(settings.PresentDisplayModes, monitor.Info.Id, monitor.Name, mode);
                // A size picked is a size wanted; every monitor left as it is means nothing to set.
                this.include.Set(page.ProfileId, settings.PresentDisplayModes.Count > 0);
                page.Rebuild();
            }
            var chips = new List<View> { Chip(l.PresentLeave, () => Pick(null), mine == null, Ui.Teal) };
            chips.AddRange(monitor.Modes.Select(mode => Chip(
                mode.IsCurrent ? l.PresentModeNowFormat(DisplayModes.Describe(mode)) : mode.IsDefault ? l.PresentModeDefaultFormat(DisplayModes.Describe(mode)) : DisplayModes.Describe(mode),
                () => Pick(mode),
                mine != null && mine.Mode.SameAs(mode),
                Ui.Teal)));
            var now = monitor.Current is { } current ? l.PresentNowSizeFormat(DisplayModes.Describe(current)) : null;
            section.Cells.Add(Captioned(monitor.Name, ChipRows(chips), now));
        }
    }

    static IReadOnlyList<ConnectedMonitor> Connected(IReadOnlyList<MonitorState> monitors)
        => monitors.Select(m => new ConnectedMonitor(m.Info.Id, m.Name, m.Info.Modes)).ToList();
}

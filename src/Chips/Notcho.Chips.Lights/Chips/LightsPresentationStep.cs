using Microsoft.Extensions.Logging;
using Notcho.Lighting;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;

namespace Notcho.Chips;

/// <summary>
/// Presentation mode turning on lights (a key light, a room, or every light) at a white and a brightness, and putting
/// each back as it was when it stops: off, or on at its brightness in its white or colour. What each light was doing is
/// read fresh and written down before anything changes, so a Notcho that quit mid-talk puts the lights back at the next
/// launch. A Litra can't be read back: one Notcho hadn't sent anything to is turned off again afterwards, since Notcho
/// turned it on.
/// </summary>
sealed class LightsPresentationStep(LightsService lights, LightsSettings settings, IServiceProvider services, ILogger<LightsPresentationStep> logger, LightsPresentationStepLocalized l) : IPresentationStep
{
    /// <summary>How long a quit waits for the lights to be put back before leaving it to the next launch.</summary>
    static readonly TimeSpan QuitWait = TimeSpan.FromSeconds(3);

    readonly PresentationOption<bool> include = Store(settings).Flag(nameof(LightsSettings.LightsPresent), () => settings.LightsPresent, v => settings.LightsPresent = v);
    readonly PresentationOption<string> target = Store(settings).Text(nameof(LightsSettings.LightsPresentTarget), () => settings.LightsPresentTarget, v => settings.LightsPresentTarget = v, LightsService.All);
    readonly PresentationOption<double> brightness = Store(settings).Number(nameof(LightsSettings.LightsPresentBrightness), () => settings.LightsPresentBrightness, v => settings.LightsPresentBrightness = v, LightsPresentPlan.DefaultBrightness);
    readonly PresentationOption<double> kelvin = Store(settings).Number(nameof(LightsSettings.LightsPresentKelvin), () => settings.LightsPresentKelvin, v => settings.LightsPresentKelvin = v, LightsPresentPlan.DefaultKelvin);

    /// <summary>This run's turning on, which goes on after Start returns: Stop waits for it.</summary>
    Task running = Task.CompletedTask;

    static PresentationOptionStore Store(LightsSettings settings) => new(() => settings.LightsPresentProfiles, v => settings.LightsPresentProfiles = v);

    public string Id => "lights.present";

    /// <summary>After the desktop and Focus, before keeping awake.</summary>
    public int Order => 55;

    /// <summary>Beside the edge light on the Presentation tab, before Focus's long note.</summary>
    public int SettingsOrder => 86;

    public bool CanDo => lights.HasSetup;

    public IEnumerable<IPresentationOption> Options => [this.include, this.target, this.brightness, this.kelvin];

    public bool IsIncluded(string profileId) => this.include[profileId];

    public string? Describe(string profileId)
    {
        if (!this.IsIncluded(profileId))
            return null;
        var chosen = this.target[profileId];
        return chosen == LightsService.All ? l.TurnsOnLights : l.TurnsOnFormat(lights.NameOf(chosen, l.AllLights) ?? l.TheLights);
    }

    /// <summary>
    /// A switch, then (when it's on) which lights, how bright and how warm. Without lights found, a way to Settings ▸ Lights
    /// to find them.
    /// </summary>
    public void BuildSettings(PresentationSettings page)
    {
        var profile = page.ProfileId;
        var on = this.include[profile];
        var cell = Switch(l.PresentLights, "lightbulb.fill", Ui.Orange, on, value =>
        {
            this.include.Set(profile, value);
            page.Rebuild();
        });
        cell.Description = l.PresentLightsNote;
        page.WhenItStarts.Cells.Add(cell);
        if (!on)
            return;

        var targets = lights.Targets(l.AllLights);
        if (lights.Lights.Count == 0)
        {
            page.WhenItStarts.Cells.Add(new LabelCell { Title = l.NoLightsYet, IsSelectable = false });
            page.WhenItStarts.Cells.Add(Button(l.FindLights, () => services.GetRequiredService<INotches>().OpenSettings("Lights")));
            return;
        }

        var chosen = this.target[profile];
        var chips = targets.Select(t => Chip(t.Name, () =>
        {
            this.target.Set(profile, t.Key);
            page.Rebuild();
        }, t.Key == chosen, Ui.Orange)).ToList();
        var gone = targets.All(t => t.Key != chosen) ? l.TargetGone : null;
        page.WhenItStarts.Cells.Add(Captioned(l.WhichLights, ChipRows(chips), gone));
        page.WhenItStarts.Cells.Add(StepperCell(l.Brightness, "sun.max.fill", Ui.Orange, Math.Round(this.brightness[profile] * 100), LightsPresentPlan.MinimumBrightness * 100, 100, 5, "%",
            v => this.brightness.Set(profile, v / 100)));
        page.WhenItStarts.Cells.Add(StepperCell(l.Warmth, "thermometer.medium", Ui.Orange, this.kelvin[profile], LightsPresentPlan.MinimumKelvin, LightsPresentPlan.MaximumKelvin, 100, "K",
            v => this.kelvin.Set(profile, v)));
    }

    public Task StartAsync(string profileId, PresentationReport report, CancellationToken ct)
    {
        this.running = this.TurnOnAsync(profileId, report);
        return Task.CompletedTask;
    }

    /// <summary>Reads the lights, writes down what each was doing, then turns them on.</summary>
    async Task TurnOnAsync(string profileId, PresentationReport report)
    {
        var chosen = this.target[profileId];
        await lights.ReadNowAsync();
        var those = lights.Resolve(chosen);
        if (those.Count == 0)
        {
            report.Problem(l.NoLightsToTurnOn);
            return;
        }

        // Written first: a quit between the change and the record would leave nothing to put them back by.
        var captured = those.Select(light => new LightPutBack(light.Key, lights.StateOf(light) is { Reachable: true } state ? state : null)).ToList();
        settings.LightsPresentRestore = LightsPresentPlan.Merge(settings.LightsPresentRestore, captured);
        try
        {
            await lights.SetAsync(chosen, LightsPresentPlan.Present(this.brightness[profileId], this.kelvin[profileId]));
            report.Did(chosen == LightsService.All ? l.LightsOn : l.LightOnFormat(lights.NameOf(chosen, l.AllLights) ?? l.TheLights));
        }
        catch (InvalidOperationException ex)
        {
            // None of them took it: there's nothing to put back.
            settings.LightsPresentRestore = [];
            report.Problem(l.CouldntTurnOnFormat(ex.Message));
        }
    }

    /// <summary>Once the lights are on (they may still be turning on when the talk stops), puts each back as it was.</summary>
    public async Task StopAsync(CancellationToken ct)
    {
        await this.running;
        await this.PutBackAsync(keepFailed: true);
    }

    public void PutBackNow()
    {
        if (settings.LightsPresentRestore.Length == 0)
            return;
        try
        {
            // Off the main thread: the lights answer on it otherwise, and it's waiting here.
            Task.Run(() => this.PutBackAsync(keepFailed: true)).Wait(QuitWait);
        }
        catch (AggregateException ex)
        {
            logger.LogWarning(ex, "Couldn't put the lights back on the way out");
        }
    }

    /// <summary>At launch, the last try: a light that still can't be reached is let go rather than tried at every launch.</summary>
    public Task PutBackLeftoversAsync(CancellationToken ct) => this.PutBackAsync(keepFailed: false);

    /// <summary>
    /// Every light in the record back as it was, all at once. What was put back leaves the record; a light that couldn't be
    /// reached stays in it, when <paramref name="keepFailed"/>, for the next launch to try again.
    /// </summary>
    async Task PutBackAsync(bool keepFailed)
    {
        var records = settings.LightsPresentRestore.Select(LightsPresentPlan.Parse).OfType<LightPutBack>().ToList();
        if (records.Count == 0)
            return;
        var results = await Task.WhenAll(records.Select(this.PutBackAsync));
        settings.LightsPresentRestore = keepFailed ? records.Where((_, i) => !results[i]).Select(LightsPresentPlan.Record).ToArray() : [];
    }

    /// <summary>One light back as it was; false when it couldn't be reached.</summary>
    async Task<bool> PutBackAsync(LightPutBack record)
    {
        try
        {
            await lights.SetAsync(record.Key, LightsPresentPlan.PutBack(record.Was));
            return true;
        }
        catch (InvalidOperationException ex)
        {
            logger.LogWarning(ex, "Couldn't put the light {Light} back", record.Key);
            return false;
        }
    }
}

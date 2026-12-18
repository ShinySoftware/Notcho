namespace Notcho.Services;

/// <summary>
/// Uptime's settings. All of them sync between the person's computers: a site to watch is the same site from any of them,
/// and nothing here names this computer's displays, devices or folders.
/// </summary>
public sealed class UptimeSettings : ChipSettings
{
    /// <summary>The watches, in the person's order, as <see cref="UptimeWatch.Format"/> writes them.</summary>
    public string[] UptimeWatches
    {
        get => this.List(nameof(this.UptimeWatches)) ?? [];
        set => this.Set(nameof(this.UptimeWatches), value);
    }

    /// <summary>The watches, read from <see cref="UptimeWatches"/>: one that can't be read is left out.</summary>
    public IReadOnlyList<UptimeWatch> Watches
    {
        get => this.UptimeWatches.Select(UptimeWatch.Parse).OfType<UptimeWatch>().DistinctBy(w => w.Id).ToList();
        set => this.UptimeWatches = [.. value.Select(w => w.Format())];
    }
}

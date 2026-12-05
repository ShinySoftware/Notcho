using System.Globalization;
using Notcho.Chips;

namespace Notcho.Services;

/// <summary>Stats's settings, under the names they always had.</summary>
public sealed class StatsSettings : ChipSettings
{
    /// <summary>Never backed up: what names things on this computer, what you've made rather than chosen, and bookkeeping.</summary>
    static readonly HashSet<string> NotBackedUp = [nameof(SpeedTestLast)];

    public override IReadOnlySet<string> LocalKeys => NotBackedUp;

    /// <summary>
    /// The last speed test's result (see <see cref="SpeedTestResult.Serialize"/>). A measurement of this
    /// computer's connection, so it isn't backed up.
    /// </summary>
    public string? SpeedTestLast
    {
        get => this.Text(nameof(this.SpeedTestLast));
        set => this.Set(nameof(this.SpeedTestLast), value ?? "", notify: false);
    }
}

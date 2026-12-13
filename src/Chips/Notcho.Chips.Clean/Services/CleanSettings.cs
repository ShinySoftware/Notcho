using Notcho.Chips;

namespace Notcho.Services;

/// <summary>Clean's settings.</summary>
public sealed class CleanSettings : ChipSettings
{
    /// <summary>How long a clean lasts, in seconds: one of the tab's choices, kept within the hard maximum when read.</summary>
    public double CleanSeconds
    {
        get => this.Double(nameof(this.CleanSeconds), CleanSession.DefaultDuration.TotalSeconds);
        set => this.Set(nameof(this.CleanSeconds), value);
    }
}

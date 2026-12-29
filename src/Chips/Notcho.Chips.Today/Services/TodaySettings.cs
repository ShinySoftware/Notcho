using Notcho.Chips;

namespace Notcho.Services;

/// <summary>Today's settings: when the end of the day's wrap-up is offered. The person's choice, so it syncs.</summary>
public sealed class TodaySettings : ChipSettings
{
    /// <summary>
    /// The hour of the day, on the computer's clock, from which Today offers to wrap the day up (17 is five in the
    /// afternoon); <see cref="DayWrapUp.Never"/> never offers it.
    /// </summary>
    public double TodayWrapUpHour
    {
        get => this.Double(nameof(this.TodayWrapUpHour), DayWrapUp.DefaultHour);
        set => this.Set(nameof(this.TodayWrapUpHour), value);
    }
}

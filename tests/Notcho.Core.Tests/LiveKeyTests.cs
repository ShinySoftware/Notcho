using Notcho.Chips;

namespace Notcho.Core.Tests;

/// <summary>The live keys' values, where they're worked out rather than read.</summary>
public class LiveKeyTests
{
    static readonly DateTime Start = new(2026, 12, 12, 14, 30, 0);

    [Fact]
    public void TheNextMeetingShowsMinutesWithinTheHourAndItsTimeAfter()
    {
        string Minutes(int m) => $"{m}m";

        Assert.Equal("12m", CalendarDeckActions.Until(TimeSpan.FromMinutes(11.2), Start, Minutes));
        // Under a minute still says one: nought would read as started.
        Assert.Equal("1m", CalendarDeckActions.Until(TimeSpan.FromSeconds(20), Start, Minutes));
        Assert.Equal(Start.ToString("t"), CalendarDeckActions.Until(TimeSpan.FromMinutes(90), Start, Minutes));
    }
}

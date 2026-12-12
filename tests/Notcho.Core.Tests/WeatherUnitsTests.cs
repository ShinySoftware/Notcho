using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>Both units at once: the fetched unit first, the other converted and rounded beside it, each marked.</summary>
public sealed class WeatherUnitsTests
{
    [Theory]
    [InlineData(21, false, "21°C · 70°F")]
    [InlineData(0, false, "0°C · 32°F")]
    [InlineData(-40, false, "-40°C · -40°F")]
    [InlineData(70, true, "70°F · 21°C")]
    [InlineData(32, true, "32°F · 0°C")]
    public void Both_units_show_the_fetched_one_first(double t, bool fahrenheit, string expected)
        => Assert.Equal(expected, WeatherService.BothUnits(t, fahrenheit));
}

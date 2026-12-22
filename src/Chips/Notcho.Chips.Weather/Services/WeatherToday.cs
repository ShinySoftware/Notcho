using System.Globalization;
using Notcho.Chips;
using Notcho.Views;
using Shiny;

namespace Notcho.Services;

/// <summary>
/// The weather for Today's top: now (with today's high and low, and when rain is likely) and tomorrow, for where you are,
/// else the first place added.
/// </summary>
/// <remarks>Registered by <c>chip.Today</c> alone: a <c>[Singleton]</c> as well would offer it twice.</remarks>
public sealed class WeatherToday(WeatherService weather, Notcho.Services.WeatherTodayLocalized l) : ITodaySource
{
    /// <summary>A chance of rain from which it's said to be likely.</summary>
    const int Likely = 50;

    public string Id => "weather";

    public int Order => 10;

    public event EventHandler? Changed
    {
        add => weather.Changed += value;
        remove => weather.Changed -= value;
    }

    public IEnumerable<TodayEntry> Entries(DateOnly today, DateTime now) => [];

    public IEnumerable<TodayGlance> Glances(DateTime now)
    {
        var place = weather.Places.FirstOrDefault();
        if (place == null || weather.ReportFor(place) is not { } report)
            yield break;

        var culture = CultureInfo.CurrentCulture;
        var rest = report.Hours.Where(h => h.Time >= now.AddHours(-1) && h.Time.Date == now.Date).ToList();
        var wet = rest.FirstOrDefault(h => h.PrecipitationChance >= Likely);
        var most = rest.Select(h => h.PrecipitationChance ?? 0).DefaultIfEmpty(0).Max();
        var rain = wet != null ? l.RainFromFormat(wet.Time.ToString(culture.DateTimeFormat.ShortTimePattern, culture))
            : most > 0 ? l.RainChanceFormat(most)
            : l.NoRain;
        yield return new TodayGlance("weather:now", WeatherService.Symbol(report.Code, report.IsDay), Ui.Blue, WeatherService.Degrees(report.Temperature), $"{WeatherService.Describe(report.Code)} · {place.Name}")
        {
            Detail = $"{l.HighLowFormat(WeatherService.Degrees(report.High), WeatherService.Degrees(report.Low))} · {rain}",
            Tab = "Weather"
        };

        var tomorrow = report.Days.FirstOrDefault(d => d.Date.Date == now.Date.AddDays(1));
        if (tomorrow != null)
        {
            yield return new TodayGlance("weather:tomorrow", WeatherService.Symbol(tomorrow.Code), Ui.Teal, WeatherService.Degrees(tomorrow.High), l.TomorrowFormat(WeatherService.Describe(tomorrow.Code)))
            {
                Detail = tomorrow.PrecipitationChance is { } chance && chance > 0
                    ? $"{l.LowFormat(WeatherService.Degrees(tomorrow.Low))} · {l.RainChanceFormat(chance)}"
                    : l.LowFormat(WeatherService.Degrees(tomorrow.Low)),
                Tab = "Weather"
            };
        }
    }

    public Task RefreshAsync(CancellationToken ct) => weather.RefreshAsync();
}

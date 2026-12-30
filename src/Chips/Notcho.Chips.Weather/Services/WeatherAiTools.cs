using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;
using Notcho.Chips;
using Notcho.Views;

namespace Notcho.Services;

/// <summary>
/// The Assistant's weather tool, which only reads: the conditions now and the forecast for the Weather tab's places
/// (where the person is, when allowed, and the places added in Settings ▸ Weather), fetched only when what the chip has
/// is stale, as the tab does. A place that isn't one of them isn't looked up.
/// </summary>
sealed class WeatherAiTools(WeatherService weather, IDispatcher dispatcher, WeatherAiToolsLocalized l) : IAiToolSource
{
    /// <summary>The hours ahead given for each place.</summary>
    internal const int Hours = 12;

    public string Id => "weather";
    public string Name => l.Name;
    public string Description => l.Description;
    public string Symbol => "cloud.sun.fill";
    public Color Tint => Ui.Blue;
    public bool IsAvailable => true;
    public bool HasWriteTools => false;

    public string? Instructions =>
        "weather_now gives the weather for the user's places only: where they are (if they allow it) and the places they " +
        "added in Settings ▸ Weather. Times are each place's local time. Use the temperature unit it gives.";

    /// <summary>Its tools as Settings ▸ Assistant ▸ Tools lists them, each with a choice of its own.</summary>
    public IReadOnlyList<AiToolInfo> Describe() =>
    [
        new("weather_now", l.WeatherNowTool, l.WeatherNowToolAbout, Writes: false)
    ];

    public IEnumerable<AITool> GetTools(bool write)
    {
        yield return new HandMadeTool("weather_now",
            "Gives the weather now and the forecast (the next hours and the next days) for the user's places, or one of them by name.",
            """{"type":"object","properties":{"place":{"type":"string","description":"One of the user's places, by name; all of them if not given"}}}""",
            (args, _) => dispatcher.DispatchAsync(() => this.NowAsync(ToolArgs.Text(args, "place"))));
    }

    async Task<string> NowAsync(string? place)
    {
        if (weather.Places.Count == 0)
            await weather.RefreshAsync().ConfigureAwait(true);
        var places = weather.Places;
        if (places.Count == 0)
            return "There are no places: the user can add one in Settings ▸ Weather, or let Notcho use their location.";

        var picked = Pick(places, place);
        if (picked.Count == 0)
            return new JsonObject
            {
                ["error"] = "That isn't one of the user's places.",
                ["places"] = new JsonArray(places.Select(p => (JsonNode)JsonValue.Create(p.Name)!).ToArray())
            }.ToJsonString();

        // Fetches only what's gone stale, every place at once, as the tab would.
        await weather.RefreshAsync().ConfigureAwait(true);
        return Answer(picked.Select(p => (p, weather.ReportFor(p))), weather.UsesFahrenheit);
    }

    /// <summary>The places asked for: every one without a name; else the one of that name, or those whose name has it in.</summary>
    internal static IReadOnlyList<WeatherPlace> Pick(IReadOnlyList<WeatherPlace> places, string? name)
    {
        if (name == null)
            return places;
        var wanted = name.Trim();
        var exact = places.Where(p => String.Equals(p.Name, wanted, StringComparison.CurrentCultureIgnoreCase)).ToList();
        return exact.Count > 0
            ? exact
            : places.Where(p => p.Name.Contains(wanted, StringComparison.CurrentCultureIgnoreCase) || wanted.Contains(p.Name.Split(',')[0].Trim(), StringComparison.CurrentCultureIgnoreCase)).ToList();
    }

    /// <summary>What the model is given: each place's weather now, its next hours and its days, in the unit fetched.</summary>
    internal static string Answer(IEnumerable<(WeatherPlace Place, WeatherReport? Report)> places, bool fahrenheit)
    {
        var ci = CultureInfo.InvariantCulture;
        var items = places.Select(entry =>
        {
            var item = new JsonObject { ["place"] = entry.Place.Name };
            if (entry.Place.IsCurrent)
                item["where_the_user_is"] = true;
            if (entry.Report is not { } report)
            {
                item["error"] = "No forecast yet";
                return (JsonNode)item;
            }
            item["now"] = new JsonObject
            {
                ["temperature"] = Math.Round(report.Temperature),
                ["conditions"] = WeatherService.Describe(report.Code),
                ["daytime"] = report.IsDay
            };
            item["today"] = new JsonObject { ["high"] = Math.Round(report.High), ["low"] = Math.Round(report.Low) };
            item["hours"] = new JsonArray(report.Hours.Take(Hours).Select(h =>
            {
                var hour = new JsonObject
                {
                    ["time"] = h.Time.ToString("yyyy-MM-dd HH:mm", ci),
                    ["temperature"] = Math.Round(h.Temperature),
                    ["conditions"] = WeatherService.Describe(h.Code)
                };
                if (h.PrecipitationChance is { } chance)
                    hour["precipitation_chance"] = chance;
                return (JsonNode)hour;
            }).ToArray());
            item["days"] = new JsonArray(report.Days.Select(d =>
            {
                var day = new JsonObject
                {
                    ["date"] = d.Date.ToString("yyyy-MM-dd", ci),
                    ["high"] = Math.Round(d.High),
                    ["low"] = Math.Round(d.Low),
                    ["conditions"] = WeatherService.Describe(d.Code)
                };
                if (d.PrecipitationChance is { } chance)
                    day["precipitation_chance"] = chance;
                return (JsonNode)day;
            }).ToArray());
            return item;
        }).ToArray();
        return new JsonObject
        {
            ["unit"] = fahrenheit ? "°F" : "°C",
            ["places"] = new JsonArray(items)
        }.ToJsonString();
    }
}

using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Notcho.Chips.Weather;

/// <summary>The weather's settings, backed up. Version 1.</summary>
public sealed record WeatherSettings
{
    /// <summary>"auto" (the region's units), "c" or "f".</summary>
    public string TemperatureUnit { get; init; } = "auto";

    public bool UseCurrentLocation { get; init; } = true;

    /// <summary>Places added in Settings.</summary>
    public IReadOnlyList<SavedPlace> Places { get; init; } = [];
}

public sealed record SavedPlace(string Name, double Latitude, double Longitude);

/// <summary>What only this computer's weather tab needs. Version 1.</summary>
public sealed record WeatherLocal
{
    /// <summary>The key of the place the tab shows.</summary>
    public string? Selected { get; init; }
}

[JsonSerializable(typeof(WeatherSettings))]
[JsonSerializable(typeof(WeatherLocal))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
partial class WeatherJson : JsonSerializerContext;

/// <summary>
/// The settings the weather read from Notcho's settings before chips, under the names it used. Only the type of
/// WeatherService's <c>settings</c> field changed in the move.
/// </summary>
[Singleton]
public sealed class WeatherSettingsAccess
{
    readonly IChipStore<WeatherSettings> settings;
    readonly IChipStore<WeatherLocal> local;

    public WeatherSettingsAccess(IChipStore<WeatherSettings> settings, IChipStore<WeatherLocal> local)
    {
        this.settings = settings;
        this.local = local;
    }

    public string TemperatureUnit
    {
        get => this.settings.Value.TemperatureUnit;
        set => _ = this.settings.UpdateAsync(s => s with { TemperatureUnit = value });
    }

    public bool WeatherUseCurrentLocation
    {
        get => this.settings.Value.UseCurrentLocation;
        set => _ = this.settings.UpdateAsync(s => s with { UseCurrentLocation = value });
    }

    public IReadOnlyList<WeatherPlace> WeatherPlaces
    {
        get => this.settings.Value.Places.Select(p => new WeatherPlace(p.Name, p.Latitude, p.Longitude)).ToList();
        set => _ = this.settings.UpdateAsync(s => s with { Places = value.Select(p => new SavedPlace(p.Name, p.Latitude, p.Longitude)).ToList() });
    }

    public string? WeatherSelected
    {
        get => this.local.Value.Selected;
        set => _ = this.local.UpdateAsync(s => s with { Selected = value });
    }

    /// <summary>Settings ▸ Weather changed something: the tab and the forecast follow.</summary>
    public event EventHandler<SettingsChange>? Changed
    {
        add => this.settings.Changed += value;
        remove => this.settings.Changed -= value;
    }

    /// <summary>Version 1 from the key/value settings before chips (places were "name|latitude|longitude" strings).</summary>
    internal static JsonObject FromLegacy(ILegacySettings old)
    {
        var places = new JsonArray();
        foreach (var parts in (old.List("WeatherPlaces") ?? []).Select(s => s.Split('|')).Where(p => p.Length == 3))
        {
            places.Add((JsonNode)new JsonObject
            {
                ["name"] = parts[0],
                ["latitude"] = Double.Parse(parts[1], CultureInfo.InvariantCulture),
                ["longitude"] = Double.Parse(parts[2], CultureInfo.InvariantCulture)
            });
        }
        return new JsonObject
        {
            ["temperatureUnit"] = old.Text("TemperatureUnit") ?? "auto",
            ["useCurrentLocation"] = old.Flag("WeatherUseCurrentLocation") ?? true,
            ["places"] = places
        };
    }
}

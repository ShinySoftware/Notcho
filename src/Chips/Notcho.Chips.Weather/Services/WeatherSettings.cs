using System.Globalization;

namespace Notcho.Services;

/// <summary>The weather's settings, under the names they always had.</summary>
public sealed class WeatherSettings : ChipSettings
{
    static readonly HashSet<string> NotBackedUp = [nameof(WeatherSelected)];

    public override IReadOnlySet<string> LocalKeys => NotBackedUp;

    /// <summary>"auto" (the region's units), "c", "f", or "both" (the region's first, the other beside it).</summary>
    public string TemperatureUnit
    {
        get => this.Text(nameof(this.TemperatureUnit)) ?? "auto";
        set => this.Set(nameof(this.TemperatureUnit), value);
    }

    public bool WeatherUseCurrentLocation
    {
        get => this.Bool(nameof(this.WeatherUseCurrentLocation), true);
        set => this.Set(nameof(this.WeatherUseCurrentLocation), value);
    }

    /// <summary>Places added in Settings. Stored as "name|latitude|longitude" strings.</summary>
    public IReadOnlyList<WeatherPlace> WeatherPlaces
    {
        get => (this.List(nameof(this.WeatherPlaces)) ?? [])
            .Select(s => s.Split('|'))
            .Where(p => p.Length == 3)
            .Select(p => new WeatherPlace(p[0], System.Double.Parse(p[1], CultureInfo.InvariantCulture), System.Double.Parse(p[2], CultureInfo.InvariantCulture)))
            .ToList();
        set => this.Set(
            nameof(this.WeatherPlaces),
            value.Select(p => String.Join('|', p.Name.Replace("|", " "), p.Latitude.ToString(CultureInfo.InvariantCulture), p.Longitude.ToString(CultureInfo.InvariantCulture))).ToArray()
        );
    }

    /// <summary>The key of the place the Weather tab shows.</summary>
    public string? WeatherSelected
    {
        get => this.Text(nameof(this.WeatherSelected));
        set => this.Set(nameof(this.WeatherSelected), value ?? "", notify: false);
    }
}

using System.Text.Json.Nodes;

namespace Notcho.Chips.Weather;

/// <summary>Forecasts for where you are and the places you add: the tab, its settings, a refresh every five minutes.</summary>
public sealed class WeatherChip : NotchoChip
{
    public override string Id => "weather";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddWeatherChipServices();
        chip.Services.AddStronglyTypedLocalizations();

        chip.Settings(WeatherJson.Default.WeatherSettings, version: 1, m => m.FromLegacy(WeatherSettingsAccess.FromLegacy));
        chip.Local(WeatherJson.Default.WeatherLocal, version: 1, m => m.FromLegacy(old => new JsonObject { ["selected"] = old.Text("WeatherSelected") }));

        chip.Tab<WeatherTab>(t =>
        {
            t.Symbol = "cloud.sun.fill";
            t.Name = sp => sp.GetRequiredService<WeatherTabLocalized>().Weather;
            t.Group = TabGroup.Now;
            t.OnStripByDefault = true;
            t.RebuildOn<WeatherService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
        });
        // The forecast refreshes itself when stale (20 minutes); asking every five is cheap.
        chip.Refresh<WeatherService>(TimeSpan.FromMinutes(5));
        chip.Lifecycle<WeatherService>();
    }
}

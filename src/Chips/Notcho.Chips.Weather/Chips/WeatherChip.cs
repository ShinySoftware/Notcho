using Shiny;
using Notcho.Services;
using Notcho.Pages;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>Forecasts for where you are and the places you add: the tab, its settings, a refresh every five minutes.</summary>
public sealed class WeatherChip : NotchoChip
{
    public override string Id => "weather";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddWeatherChipServices();
        // "Where I am": a fix from Shiny.Gps (where it has GPS for the platform), named by its geocoder.
        chip.Services.AddGps();
        chip.Services.AddGeocoding();
        chip.Services.AddStronglyTypedLocalizations();

        chip.Settings<WeatherSettings>();

        chip.Tab<WeatherTab>(t =>
        {
            t.Id = "Weather";
            t.Symbol = "cloud.sun.fill";
            t.Name = sp => sp.GetRequiredService<WeatherItemLocalized>().Weather;
            t.Keywords = sp => sp.GetRequiredService<WeatherItemLocalized>().WeatherKeywords;
            t.Group = TabGroup.Now;
            t.GroupOrder = 2;
            t.StripByDefault = 2;
            t.OnOpen = sp => _ = sp.GetRequiredService<WeatherService>().RefreshAsync();
            t.RebuildOn<WeatherService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
        });
        chip.SettingsPage<WeatherPage>();
        chip.Item<WeatherItem>();
        chip.DeckActions<WeatherDeckActions>();
        // The forecast refreshes itself when stale (20 minutes); asking every five is cheap.
        chip.Refresh<WeatherService>(TimeSpan.FromMinutes(5));
        chip.Lifecycle<WeatherService>();
    }
}

/// <summary>
/// The weather where you are, at the right end of the closed notch when nothing's more urgent (the way the iPhone's island
/// idles); on the plate with the next few hours from Medium up.
/// </summary>
sealed class WeatherItem : NotchItem
{
    readonly WeatherService weather;
    readonly TimeProvider time;
    readonly WeatherItemLocalized l;

    public WeatherItem(WeatherService weather, TimeProvider time, WeatherItemLocalized l)
    {
        this.weather = weather;
        this.time = time;
        this.l = l;
        weather.Changed += (_, _) => this.RaiseChanged();
    }

    public override string Id => "Weather";
    public override string Name => this.l.ItemWeather;
    public override string Symbol => "cloud.sun.fill";
    public override Color Color => Ui.Blue;
    public override string Tab => "Weather";
    public override int? PeekSettingsOrder => 1;
    public override int? RightEndPriority => 1;
    public override int? PlateSettingsOrder => 1;

    public override string Key
    {
        get
        {
            var w = this.weather.Selected;
            return $"{w?.Temperature:0}|{w?.Code}|{w?.High:0}|{w?.Low:0}|{w?.Hours.FirstOrDefault()?.Time.Hour}|{this.weather.ShowsBoth}";
        }
    }

    public override PeekPart? Peek(PeekKit kit)
        => this.weather.Selected is { } report
            ? PeekKit.RightEnd(WeatherService.Symbol(report.Code, report.IsDay), true, this.weather.Temperature(report.Temperature), Ui.Text, out _)
            : null;

    /// <summary>With the high and low after it when medium, and the next three hours after those when large.</summary>
    public override PeekPart? Widget(PeekKit kit, WidgetSize size)
    {
        if (size == WidgetSize.Small || this.weather.Selected is not { } report || this.Peek(kit) is not { } now)
            return base.Widget(kit, size);
        var part = PeekKit.More(now, this.l.HighLowFormat(WeatherService.Degrees(report.High), WeatherService.Degrees(report.Low)), out _);
        if (size == WidgetSize.Medium)
            return part;
        foreach (var hour in report.Hours.Where(h => h.Time > this.time.GetLocalNow().DateTime).Take(3))
        {
            var at = PeekKit.Text(hour.Time.ToString("%H"), PeekKit.MoreTextSize, Ui.Tertiary, PeekKit.TextWidth(hour.Time.ToString("%H"), PeekKit.MoreTextSize));
            at.VerticalOptions = LayoutOptions.Center;
            var then = PeekKit.RightEnd(WeatherService.Symbol(hour.Code, hour.IsDay), true, WeatherService.Degrees(hour.Temperature), Ui.Text, out _);
            part = PeekKit.Beside(part, PeekKit.Beside(new PeekPart(at, at.WidthRequest), then));
        }
        return part;
    }

    public override View? Plate(PlateKit kit)
    {
        if (this.weather.Selected is not { } report)
            return null;
        var now = kit.Symbol(WeatherService.Symbol(report.Code, report.IsDay), Ui.Text, multicolor: true);
        // Both units on the main line when asked for both; the high and low, and the hours, in the first only.
        var temperature = kit.Main(this.weather.Temperature(report.Temperature));
        var range = kit.Sub(this.l.HighLowFormat(WeatherService.Degrees(report.High), WeatherService.Degrees(report.Low)));
        var body = new HorizontalStackLayout { Spacing = kit.M.Spacing, VerticalOptions = LayoutOptions.Center, Children = { now, kit.Lines(temperature, range) } };

        // The next few hours, from Medium up: the hour, its symbol and temperature, each a small column.
        if (kit.M.TwoLines)
        {
            var hours = report.Hours.Where(h => h.Time > this.time.GetLocalNow().DateTime).Take(kit.M.Tile >= 60 ? 5 : 4);
            foreach (var hour in hours)
            {
                var column = new VerticalStackLayout
                {
                    Spacing = 0,
                    VerticalOptions = LayoutOptions.Center,
                    Children =
                    {
                        kit.Sub(hour.Time.ToString("%H")).Centered(),
                        PlateKit.Centre(Ui.Symbol(WeatherService.Symbol(hour.Code, hour.IsDay), kit.M.Sub + 1, multicolor: true)),
                        Ui.Label(WeatherService.Degrees(hour.Temperature), kit.M.Sub, bold: true).Centered()
                    }
                };
                body.Children.Add(column);
            }
        }
        return kit.Tile(this, body);
    }
}

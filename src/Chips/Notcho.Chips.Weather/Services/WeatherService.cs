using System.Globalization;
using System.Text.Json;
using Shiny;
using Shiny.Locations;
using Notcho.Platform;

namespace Notcho.Services;

public sealed record WeatherPlace(string Name, double Latitude, double Longitude, bool IsCurrent = false)
{
    /// <summary>Kept in settings, so the same in every language: French would write "48,857".</summary>
    public string Key => this.IsCurrent ? "current" : String.Create(CultureInfo.InvariantCulture, $"{this.Latitude:F3},{this.Longitude:F3}");
}

public sealed record HourForecast(DateTime Time, double Temperature, int Code, bool IsDay, int? PrecipitationChance);

public sealed record DayForecast(DateTime Date, double Low, double High, int Code, int? PrecipitationChance);

public sealed record WeatherReport(
    WeatherPlace Place,
    double Temperature,
    int Code,
    bool IsDay,
    double High,
    double Low,
    IReadOnlyList<HourForecast> Hours,
    IReadOnlyList<DayForecast> Days,
    DateTime FetchedUtc
);

/// <summary>How "Use my location" is getting on, so the tab can say: a press that shows nothing looks broken.</summary>
public enum LocationSearch
{
    /// <summary>Not asked for, or done: found, or turned down (<see cref="WeatherService.IsLocationDenied"/>).</summary>
    None,
    Looking,
    /// <summary>The system hasn't said yes or no. It may yet: Linux's location service can keep an app waiting for good.</summary>
    NoAnswer,
    /// <summary>Allowed, but the system didn't know where this is.</summary>
    NotFound
}

/// <summary>Why the weather can't show where you are, and what to do about it.</summary>
/// <param name="Text">What's wrong and how to put it right, for this system.</param>
/// <param name="CanRetry">Asking again could go differently, without starting Notcho again.</param>
/// <param name="Command">What to run in a terminal to put it right, when that's the way.</param>
/// <param name="Help">The user guide's page on it, when there's more to say.</param>
public record LocationProblem(string Text, bool CanRetry, string? Command = null, string? Help = null);

/// <summary>
/// Forecasts for where you are and any places you add, from Open-Meteo (free, no API key).
/// </summary>
/// <remarks>
/// "Where you are" comes from Shiny.Gps: a fix once per refresh, named with its reverse geocoder.
/// Temperatures follow the region's units: Fahrenheit where the region isn't metric.
/// </remarks>
/// <remarks>Registered as itself: Shiny's generator would otherwise register it only by its interfaces.</remarks>
[Singleton(AsSelf = true)]
public sealed class WeatherService : IRefreshable, IChipLifecycle
{
    static readonly WeatherServiceLocalized L = new(Strings.For<WeatherService>());
    static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(20);
    static readonly TimeSpan FixTimeout = TimeSpan.FromSeconds(10);
    const string LinuxHelp = "https://shinysoftware.github.io/Notcho/docs/weather.html#linux-location";
    /// <summary>
    /// GeoClue forgets the desktop it asks for permission when a second one for the same person closes (a remote or nested
    /// one), then keeps every app waiting. Started again, the desktop makes itself known to it again.
    /// </summary>
    const string LinuxRestart = "sudo systemctl restart geoclue";
    /// <summary>How long "Use my location" waits for the system's yes or no before it says there's been none.</summary>
    static readonly TimeSpan AnswerTimeout = TimeSpan.FromSeconds(12);

    readonly WeatherSettings settings;
    readonly TimeProvider time;
    HttpClient? http;
    readonly Dictionary<string, WeatherReport> reports = new();
    readonly IGeocoder geocoder;
    readonly IGpsManager? gps;
    WeatherPlace? current;
    bool refreshing;
    bool refreshQueued;
    bool queuedForce;
    int unitVersion;
    /// <summary>Asked for location access this session: a refresh doesn't ask again while the answer is pending.</summary>
    bool askedForLocation;
    /// <summary>The system being asked now: another ask waits for the same answer, rather than in line behind it.</summary>
    Task? asking;

    /// <param name="gps">Null where Shiny.Gps has no GPS for the platform: only places added by hand then.</param>
    public WeatherService(WeatherSettings settings, TimeProvider time, IGeocoder geocoder, IGpsManager? gps = null)
    {
        this.settings = settings;
        this.time = time;
        this.geocoder = geocoder;
        this.gps = gps;
    }

    /// <summary>Makes the handler forecasts are asked through: the system's here, a made-up one in the tests.</summary>
    internal Func<HttpMessageHandler> Handler { get; init; } = () => new HttpClientHandler();

    HttpClient Http => LazyInitializer.EnsureInitialized(ref this.http, () => new HttpClient(this.Handler()) { Timeout = TimeSpan.FromSeconds(15) });

    /// <summary>Read fresh each time, so a change made in system settings shows on the next look.</summary>
    AccessState LocationStatus => this.gps?.GetCurrentStatus(GpsRequest.Foreground) ?? AccessState.NotSupported;

    /// <summary>
    /// Fahrenheit when chosen in Settings, or on Automatic or Both where the region isn't metric: the unit forecasts are
    /// fetched in, and the one shown first.
    /// </summary>
    public bool UsesFahrenheit => this.settings.TemperatureUnit switch
    {
        "f" => true,
        "c" => false,
        _ => !RegionInfo.CurrentRegion.IsMetric
    };

    /// <summary>
    /// Switches units and refetches. Open-Meteo converts server-side, so the cached reports (in the old
    /// unit) are dropped rather than converted.
    /// </summary>
    public void SetUnit(string unit)
    {
        this.settings.TemperatureUnit = unit;
        this.unitVersion++;
        this.reports.Clear();
        this.Changed?.Invoke(this, EventArgs.Empty);
        _ = this.RefreshAsync(force: true);
    }

    /// <summary>Both units are shown: the region's first, the other beside it.</summary>
    public bool ShowsBoth => this.settings.TemperatureUnit == "both";

    /// <summary>
    /// Flips between °C and °F (from whichever is showing now). Nothing to flip while both are shown, so tapping the
    /// temperature then leaves it be.
    /// </summary>
    public void ToggleUnit()
    {
        if (!this.ShowsBoth)
            this.SetUnit(this.UsesFahrenheit ? "c" : "f");
    }

    /// <summary>A temperature as Settings has them shown: "21°", or with Both "21°C · 70°F".</summary>
    public string Temperature(double t) => this.ShowsBoth ? BothUnits(t, this.UsesFahrenheit) : Degrees(t);

    /// <summary>
    /// A temperature in its unit and the other, each marked with its unit so they're told apart: "21°C · 70°F" for 21 in
    /// Celsius, "70°F · 21°C" for 70 in Fahrenheit.
    /// </summary>
    public static string BothUnits(double t, bool fahrenheit)
    {
        var other = fahrenheit ? (t - 32) * 5 / 9 : t * 9 / 5 + 32;
        return fahrenheit
            ? $"{Degrees(t)}F · {Degrees(other)}C"
            : $"{Degrees(t)}C · {Degrees(other)}F";
    }

    /// <summary>The temperature in the unit that isn't fetched, marked with it ("70°F"): the second line under Both.</summary>
    public string OtherUnit(double t)
        => this.UsesFahrenheit ? $"{Degrees((t - 32) * 5 / 9)}C" : $"{Degrees(t * 9 / 5 + 32)}F";

    /// <summary>Restricted is reduced accuracy: still good to the city, which is all the weather needs.</summary>
    public bool IsLocationAuthorized => this.LocationStatus is AccessState.Available or AccessState.Restricted;

    public bool IsLocationDenied => this.LocationStatus is AccessState.Denied or AccessState.Disabled;

    /// <summary>The platform can't locate at all: no "where I am", only places added by hand.</summary>
    public bool IsLocationUnavailable => this.LocationStatus == AccessState.NotSupported;

    /// <summary>How the last <see cref="UseMyLocation"/> is getting on.</summary>
    public LocationSearch LocationSearch { get; private set; }

    /// <summary>Where you are (when allowed and turned on), then the places you added.</summary>
    public IReadOnlyList<WeatherPlace> Places
    {
        get
        {
            var places = new List<WeatherPlace>();
            if (this.settings.WeatherUseCurrentLocation && this.current != null)
                places.Add(this.current);
            places.AddRange(this.settings.WeatherPlaces);
            return places;
        }
    }

    public WeatherPlace? SelectedPlace
    {
        get
        {
            var places = this.Places;
            if (places.Count == 0)
                return null;
            return places.FirstOrDefault(p => p.Key == this.settings.WeatherSelected) ?? places[0];
        }
    }

    public WeatherReport? Selected => this.SelectedPlace is { } p ? this.ReportFor(p) : null;

    /// <summary>A place's forecast, once fetched: every place is kept up to date, not only the one showing.</summary>
    public WeatherReport? ReportFor(WeatherPlace place) => this.reports.TryGetValue(place.Key, out var r) ? r : null;

    /// <summary>Shows a place's forecast on the tab, from the list of every place.</summary>
    public void Select(WeatherPlace place)
    {
        if (place.Key == this.SelectedPlace?.Key)
            return;
        this.settings.WeatherSelected = place.Key;
        this.Changed?.Invoke(this, EventArgs.Empty);
        if (!this.reports.ContainsKey(place.Key))
            _ = this.RefreshAsync(force: true);
    }

    /// <summary>A report arrived or the selection moved.</summary>
    public event EventHandler? Changed;

    public void Select(int delta)
    {
        var places = this.Places;
        if (places.Count < 2 || this.SelectedPlace is not { } selected)
            return;

        var i = places.ToList().FindIndex(p => p.Key == selected.Key);
        var next = places[((i + delta) % places.Count + places.Count) % places.Count];
        this.settings.WeatherSelected = next.Key;
        this.Changed?.Invoke(this, EventArgs.Empty);
        if (!this.reports.ContainsKey(next.Key))
            _ = this.RefreshAsync(force: true);
    }

    public void RequestLocationAccess() => _ = this.RequestLocationAccessAsync();

    /// <summary>
    /// "Use my location": turned on if it was off, asked for, and <see cref="LocationSearch"/> kept up to date. Done once
    /// there's something to say; an answer that comes after that still counts.
    /// </summary>
    public async Task UseMyLocationAsync()
    {
        this.settings.WeatherUseCurrentLocation = true;
        this.ShowSearch(LocationSearch.Looking);
        var found = this.FindMeAsync();
        var first = await Task.WhenAny(found, Task.Delay(AnswerTimeout, this.time)).ConfigureAwait(true);
        // Allowed by now, it's the fix or the forecast that's taking its time.
        if (first != found && !this.IsLocationAuthorized)
            this.ShowSearch(LocationSearch.NoAnswer);
        else
            await found.ConfigureAwait(true);
    }

    async Task FindMeAsync()
    {
        await this.RequestLocationAccessAsync().ConfigureAwait(true);
        if (this.current != null || this.IsLocationDenied || this.IsLocationUnavailable)
            this.ShowSearch(LocationSearch.None);
        else
            this.ShowSearch(this.IsLocationAuthorized ? LocationSearch.NotFound : LocationSearch.NoAnswer);
    }

    /// <summary>What's keeping the weather from showing where you are, or null when nothing is (or it's still looking).</summary>
    public LocationProblem? LocationProblem => ProblemFor(this.LocationSearch, this.LocationStatus, OperatingSystem.IsLinux());

    /// <summary>
    /// Linux gets its own words and a way to try again: the desktop's location service is a separate program that can be
    /// missing or stuck, and its answer is only learned by asking. A Mac's and Windows' are read fresh from their settings.
    /// </summary>
    internal static LocationProblem? ProblemFor(LocationSearch search, AccessState status, bool linux) => (search, status) switch
    {
        (LocationSearch.Looking, _) => null,
        // Before what was learned last: asked again and met with silence, that's the trouble now.
        (LocationSearch.NoAnswer, _) => linux ? new(L.LinuxLocationNoAnswer, true, LinuxRestart, LinuxHelp) : new(L.LocationNoAnswer, true),
        (_, AccessState.NotSupported) => linux ? new(L.LinuxLocationMissing, true, Help: LinuxHelp) : new(L.LocationUnavailable, false),
        (_, AccessState.Denied or AccessState.Disabled) => linux ? new(L.LinuxLocationOff, true, Help: LinuxHelp) : new(L.LocationOff, false),
        (LocationSearch.NotFound, _) => linux ? new(L.LinuxLocationNotFound, true, Help: LinuxHelp) : new(L.LocationNotFound, true),
        _ => null
    };

    void ShowSearch(LocationSearch search)
    {
        if (search == this.LocationSearch)
            return;
        this.LocationSearch = search;
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Asks, then shows the answer: a refresh with where you are when it's yes.</summary>
    async Task RequestLocationAccessAsync()
    {
        if (this.asking is not { IsCompleted: false })
            this.asking = this.AskForLocationAsync();
        await this.asking.ConfigureAwait(true);
    }

    async Task AskForLocationAsync()
    {
        if (this.gps == null)
            return;

        try
        {
            await this.gps.RequestAccess(GpsRequest.Foreground).ConfigureAwait(true);
        }
        catch
        {
            // No location platform at all (a locked-down machine): the status says so from now on.
        }

        this.Changed?.Invoke(this, EventArgs.Empty);
        if (this.IsLocationAuthorized && this.settings.WeatherUseCurrentLocation)
            await this.RefreshAsync(force: true).ConfigureAwait(true);
    }

    public void Add(WeatherPlace place)
    {
        var places = this.settings.WeatherPlaces.ToList();
        if (places.Any(p => p.Key == place.Key))
            return;

        places.Add(place with { IsCurrent = false });
        this.settings.WeatherPlaces = places;
        this.settings.WeatherSelected = place.Key;
        _ = this.RefreshAsync(force: true);
    }

    public void Remove(WeatherPlace place)
    {
        this.settings.WeatherPlaces = this.settings.WeatherPlaces.Where(p => p.Key != place.Key).ToList();
        this.reports.Remove(place.Key);
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Cities matching <paramref name="query"/>, from Open-Meteo's geocoder.</summary>
    public async Task<IReadOnlyList<WeatherPlace>> SearchAsync(string query)
    {
        if (String.IsNullOrWhiteSpace(query))
            return [];

        var url = $"https://geocoding-api.open-meteo.com/v1/search?count=6&language=en&format=json&name={Uri.EscapeDataString(query.Trim())}";
        try
        {
            using var doc = JsonDocument.Parse(await this.Http.GetStringAsync(url).ConfigureAwait(true));
            if (!doc.RootElement.TryGetProperty("results", out var results))
                return [];

            return results.EnumerateArray()
                .Select(r =>
                {
                    var name = r.GetProperty("name").GetString() ?? "?";
                    var admin = r.TryGetProperty("admin1", out var a) ? a.GetString() : null;
                    var country = r.TryGetProperty("country", out var c) ? c.GetString() : null;
                    var label = String.Join(", ", new[] { name, admin, country }.Where(s => !String.IsNullOrWhiteSpace(s)).Distinct());
                    return new WeatherPlace(label, r.GetProperty("latitude").GetDouble(), r.GetProperty("longitude").GetDouble());
                })
                .ToList();
        }
        catch
        {
            return [];
        }
    }

    /// <summary>Refreshes the selected place (and finds where you are) when its report is stale.</summary>
    /// <remarks>
    /// One refresh at a time. Asking while one is running queues another for when it finishes (forced, if
    /// any of the asks was), so a new place, a new selection or a new unit is never just dropped.
    /// </remarks>
    public async Task RefreshAsync(bool force = false)
    {
        if (this.refreshing)
        {
            this.refreshQueued = true;
            this.queuedForce |= force;
            return;
        }

        this.refreshing = true;
        try
        {
            while (true)
            {
                await this.RefreshOnceAsync(force).ConfigureAwait(true);
                if (!this.refreshQueued)
                    break;

                force = this.queuedForce;
                this.refreshQueued = false;
                this.queuedForce = false;
            }
        }
        finally
        {
            this.refreshing = false;
        }
    }

    async Task RefreshOnceAsync(bool force)
    {
        if (this.settings.WeatherUseCurrentLocation)
        {
            // First run: ask, once a session. Once answered, a yes refreshes again.
            if (this.LocationStatus == AccessState.Unknown && !this.askedForLocation)
            {
                this.askedForLocation = true;
                this.RequestLocationAccess();
            }
            // A fix (and its name) only when where you are has no place yet, or is the one showing and due a refresh:
            // a GPS fix and a reverse geocode every look, for a forecast that's fresh, is wasted.
            else if (this.IsLocationAuthorized && (this.current == null || this.SelectedPlace is { IsCurrent: true } here && (force || !this.IsFresh(here.Key))))
                await this.UpdateCurrentPlaceAsync().ConfigureAwait(true);
        }

        // Every place, so the tab can list them all: the one showing first, so it's never kept waiting on the others.
        var selected = this.SelectedPlace;
        var due = this.Places
            .OrderBy(p => p.Key == selected?.Key ? 0 : 1)
            .Where(p => force || !this.IsFresh(p.Key))
            .ToList();
        foreach (var place in due)
            await this.FetchOneAsync(place).ConfigureAwait(true);
    }

    async Task FetchOneAsync(WeatherPlace place)
    {
        var unitVersion = this.unitVersion;
        if (await this.FetchAsync(place).ConfigureAwait(true) is not { } report)
            return;

        // While it was fetching, the unit may have switched (the report is in the old one) or the place been removed.
        if (unitVersion != this.unitVersion || this.Places.All(p => p.Key != place.Key))
            return;

        this.reports[place.Key] = report;
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    bool IsFresh(string key) => this.reports.TryGetValue(key, out var report) && this.time.GetUtcNow().UtcDateTime - report.FetchedUtc < StaleAfter;

    async Task UpdateCurrentPlaceAsync()
    {
        if (await this.GetFixAsync().ConfigureAwait(true) is not { } fix)
            return;

        // A fix that couldn't be named keeps the last name.
        var name = await this.NameAsync(fix).ConfigureAwait(true) ?? this.current?.Name ?? L.MyLocation;
        this.current = new WeatherPlace(name, fix.Latitude, fix.Longitude, IsCurrent: true);
    }

    /// <summary>One reading, or null on a timeout or failure.</summary>
    async Task<Position?> GetFixAsync()
    {
        if (this.gps == null)
            return null;

        // Waited on as well as passed in: starting to listen can hang before the token is looked at (Linux).
        using var timeout = new CancellationTokenSource(FixTimeout);
        try
        {
            var reading = await this.gps.GetCurrentPosition(timeout.Token).WaitAsync(timeout.Token).ConfigureAwait(true);
            return reading?.Position;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>The city (or the nearest thing to one) at <paramref name="fix"/>, or null if it can't be named.</summary>
    async Task<string?> NameAsync(Position fix)
    {
        if (!this.geocoder.IsSupported)
            return null;

        try
        {
            var marks = await this.geocoder.ReverseGeocode(fix).ConfigureAwait(true);
            return marks.Select(m => m.Locality ?? m.SubAdministrativeArea ?? m.AdministrativeArea).FirstOrDefault(n => !string.IsNullOrWhiteSpace(n));
        }
        catch
        {
            // Offline, or the geocoder had nothing.
            return null;
        }
    }

    async Task<WeatherReport?> FetchAsync(WeatherPlace place)
    {
        var ci = CultureInfo.InvariantCulture;
        var url = "https://api.open-meteo.com/v1/forecast" +
                  $"?latitude={place.Latitude.ToString(ci)}&longitude={place.Longitude.ToString(ci)}" +
                  "&current=temperature_2m,weather_code,is_day" +
                  "&hourly=temperature_2m,weather_code,is_day,precipitation_probability" +
                  "&daily=weather_code,temperature_2m_max,temperature_2m_min,precipitation_probability_max" +
                  "&timezone=auto&forecast_days=7" +
                  (this.UsesFahrenheit ? "&temperature_unit=fahrenheit" : "");
        try
        {
            using var doc = JsonDocument.Parse(await this.Http.GetStringAsync(url).ConfigureAwait(true));
            var root = doc.RootElement;
            var offset = TimeSpan.FromSeconds(root.GetProperty("utc_offset_seconds").GetInt32());
            var localNow = this.time.GetUtcNow().UtcDateTime + offset;

            var cur = root.GetProperty("current");
            var hourly = root.GetProperty("hourly");
            var daily = root.GetProperty("daily");

            var times = hourly.GetProperty("time").EnumerateArray().Select(t => DateTime.Parse(t.GetString()!, ci)).ToList();
            var hours = new List<HourForecast>();
            for (var i = 0; i < times.Count && hours.Count < 24; i++)
            {
                if (times[i] < localNow.AddMinutes(-59))
                    continue;
                hours.Add(new HourForecast(
                    times[i],
                    Number(hourly, "temperature_2m", i),
                    (int)Number(hourly, "weather_code", i),
                    Number(hourly, "is_day", i) > 0,
                    NullableInt(hourly, "precipitation_probability", i)
                ));
            }

            var dates = daily.GetProperty("time").EnumerateArray().Select(t => DateTime.Parse(t.GetString()!, ci)).ToList();
            var days = dates.Select((d, i) => new DayForecast(
                d,
                Number(daily, "temperature_2m_min", i),
                Number(daily, "temperature_2m_max", i),
                (int)Number(daily, "weather_code", i),
                NullableInt(daily, "precipitation_probability_max", i)
            )).ToList();

            return new WeatherReport(
                place,
                cur.GetProperty("temperature_2m").GetDouble(),
                cur.GetProperty("weather_code").GetInt32(),
                cur.GetProperty("is_day").GetInt32() > 0,
                days.Count > 0 ? days[0].High : 0,
                days.Count > 0 ? days[0].Low : 0,
                hours,
                days,
                this.time.GetUtcNow().UtcDateTime
            );
        }
        catch
        {
            return null;
        }
    }

    static double Number(JsonElement series, string name, int i)
        => series.GetProperty(name)[i] is { ValueKind: JsonValueKind.Number } n ? n.GetDouble() : 0;

    static int? NullableInt(JsonElement series, string name, int i)
        => series.TryGetProperty(name, out var s) && s[i] is { ValueKind: JsonValueKind.Number } n ? (int)Math.Round(n.GetDouble()) : null;

    // ---------------------------------------------------------------------------------------------
    // WMO weather codes
    // ---------------------------------------------------------------------------------------------

    /// <summary>The SF Symbol for a WMO code, drawn multicolour - the same set the iOS weather widget uses.</summary>
    public static string Symbol(int code, bool isDay = true) => code switch
    {
        0 => isDay ? "sun.max.fill" : "moon.stars.fill",
        1 => isDay ? "sun.max.fill" : "moon.fill",
        2 => isDay ? "cloud.sun.fill" : "cloud.moon.fill",
        3 => "cloud.fill",
        45 or 48 => "cloud.fog.fill",
        51 or 53 or 55 => "cloud.drizzle.fill",
        56 or 57 or 66 or 67 => "cloud.sleet.fill",
        61 or 63 or 80 or 81 => isDay ? "cloud.sun.rain.fill" : "cloud.moon.rain.fill",
        65 or 82 => "cloud.heavyrain.fill",
        71 or 73 or 75 or 77 or 85 or 86 => "cloud.snow.fill",
        95 => "cloud.bolt.rain.fill",
        96 or 99 => "cloud.hail.fill",
        _ => "thermometer.medium"
    };

    public static string Describe(int code) => code switch
    {
        0 => L.Clear,
        1 => L.MostlyClear,
        2 => L.PartlyCloudy,
        3 => L.Cloudy,
        45 or 48 => L.Fog,
        51 or 53 or 55 => L.Drizzle,
        56 or 57 => L.FreezingDrizzle,
        61 or 63 => L.Rain,
        65 => L.HeavyRain,
        66 or 67 => L.FreezingRain,
        71 or 73 => L.Snow,
        75 => L.HeavySnow,
        77 => L.SnowGrains,
        80 or 81 => L.Showers,
        82 => L.HeavyShowers,
        85 or 86 => L.SnowShowers,
        95 => L.Thunderstorms,
        96 or 99 => L.ThunderstormsHail,
        _ => "—"
    };

    /// <summary>A temperature in whole degrees; a little under nothing is "0°", never "-0°".</summary>
    public static string Degrees(double t) => Math.Round(t) is var whole && whole == 0 ? "0°" : $"{whole:0}°";

    Task IRefreshable.RefreshAsync(CancellationToken ct) => this.RefreshAsync();

    /// <summary>The first forecast at launch, as the notches used to ask for.</summary>
    Task IChipLifecycle.StartAsync(CancellationToken ct)
    {
        _ = this.RefreshAsync();
        return Task.CompletedTask;
    }

    /// <summary>Restored or edited elsewhere: what was fetched may be for places or a unit no longer chosen.</summary>
    Task IChipLifecycle.OnSettingsChangedAsync(SettingsChange change)
    {
        this.reports.Clear();
        this.Changed?.Invoke(this, EventArgs.Empty);
        return this.RefreshAsync(force: true);
    }
}

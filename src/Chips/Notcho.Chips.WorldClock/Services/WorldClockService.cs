namespace Notcho.Services;

/// <summary>A place's clock at one moment, as the tab and the plate show it.</summary>
/// <param name="Local">The place's own date and time.</param>
/// <param name="Days">Calendar days from here: 1 when it's already tomorrow there.</param>
/// <param name="Offset">How far its clock is from here's ("+9h"), empty when they read the same.</param>
/// <param name="SunUp">Whether the sun is up there; null for a place with no coordinates.</param>
/// <param name="NextSun">The next sunrise or sunset there, null when there's none for days (or no coordinates).</param>
sealed record PlaceTime(WorldClockPlace Place, DateTimeOffset Local, int Days, string Offset, bool? SunUp, DateTimeOffset? NextSun)
{
    public bool IsWorkingHours => WorldClockMath.IsWorkingHours(this.Local.TimeOfDay);
}

/// <summary>
/// The World Clock's state: the places (in settings), where here is, the converter's chosen time (kept here, not in the
/// view, so a rebuilt tab or a desktop widget shows the same), and a tick on the minute while anything listens.
/// </summary>
[Singleton]
public sealed class WorldClockService
{
    readonly WorldClockSettings settings;
    readonly TimeProvider time;
    readonly IDispatcher dispatcher;
    EventHandler? minute;
    ITimer? timer;

    public WorldClockService(WorldClockSettings settings, TimeProvider time, IDispatcher dispatcher)
    {
        this.settings = settings;
        this.time = time;
        this.dispatcher = dispatcher;
        settings.Changed += (_, key) =>
        {
            if (key is nameof(WorldClockSettings.WorldClockPlaces) or nameof(WorldClockSettings.WorldClockAnnounce))
                this.Changed?.Invoke(this, EventArgs.Empty);
        };
    }

    /// <summary>
    /// The places were added to, taken from or reordered, or another (or none) is announced: the tab and the plate tile
    /// are built again.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>
    /// A new minute started. The clock only runs while something listens (the tab or a widget on screen), and fires on the
    /// minute rather than a minute after whenever it was opened.
    /// </summary>
    public event EventHandler? Minute
    {
        add
        {
            this.minute += value;
            this.timer ??= this.time.CreateTimer(_ => this.dispatcher.Dispatch(this.Tick), null, this.UntilNextMinute, Timeout.InfiniteTimeSpan);
        }
        remove
        {
            this.minute -= value;
            if (this.minute == null)
                this.StopTimer();
        }
    }

    public IReadOnlyList<WorldClockPlace> Places => this.settings.WorldClockPlaces;

    /// <summary>
    /// The converter's time of day here, in minutes past midnight; null to show the time now. Not a setting: it's for the
    /// meeting being planned, and the tab starts at now the next time Notcho starts.
    /// </summary>
    public int? PlanMinutes { get; set; }

    /// <summary>This computer's time zone.</summary>
    public TimeZoneInfo Here => this.time.LocalTimeZone;

    /// <summary>Here's name: the city its time zone is named for ("Toronto" for America/Toronto).</summary>
    public string HereName => WorldCities.IanaId(this.Here) is { } id ? WorldCities.ZoneName(id) : this.Here.StandardName;

    /// <summary>
    /// Here as a place: the bundled city its zone is named for (or the zone's first city), for the sun; the zone alone
    /// when the table has none.
    /// </summary>
    public WorldClockPlace HerePlace
    {
        get
        {
            var id = WorldCities.IanaId(this.Here);
            var city = id == null ? null : WorldCities.All.FirstOrDefault(c => c.Zone == id && c.Name == WorldCities.ZoneName(id)) ?? WorldCities.ForZone(id);
            return city == null ? new WorldClockPlace(this.HereName, id ?? this.Here.Id, null, null) : WorldClockPlace.Of(city) with { Name = this.HereName };
        }
    }

    /// <summary>The moment the tab shows: now, or the converter's time today here.</summary>
    public DateTimeOffset Moment => this.PlanMinutes is { } minutes
        ? WorldClockMath.PlanInstant(this.time.GetUtcNow(), this.Here, minutes)
        : this.time.GetUtcNow();

    /// <summary>Here's time now, for the converter's starting point.</summary>
    public DateTimeOffset LocalNow => TimeZoneInfo.ConvertTime(this.time.GetUtcNow(), this.Here);

    /// <summary>A place's clock at <paramref name="moment"/>; null for a zone this system doesn't know.</summary>
    internal PlaceTime? At(WorldClockPlace place, DateTimeOffset moment) => At(place, moment, this.Here);

    /// <summary>A place's clock at <paramref name="moment"/>, against <paramref name="here"/>: pure, for the tests.</summary>
    internal static PlaceTime? At(WorldClockPlace place, DateTimeOffset moment, TimeZoneInfo here)
    {
        if (WorldCities.Zone(place.Zone) is not { } zone)
            return null;
        var local = TimeZoneInfo.ConvertTime(moment, zone);
        var hereLocal = TimeZoneInfo.ConvertTime(moment, here);
        var hasCoordinates = place is { Latitude: not null, Longitude: not null };
        bool? up = hasCoordinates ? Sun.IsUp(moment, place.Latitude!.Value, place.Longitude!.Value) : null;
        var next = hasCoordinates ? Sun.Next(moment, place.Latitude!.Value, place.Longitude!.Value) : null;
        return new PlaceTime(place, local, WorldClockMath.DayOffset(hereLocal, local), WorldClockMath.OffsetText(local.Offset - hereLocal.Offset), up, next);
    }

    public void Add(WorldClockPlace place) => this.settings.WorldClockPlaces = this.Places.Append(place).ToList();

    /// <summary>The place whose time is announced, while it's still on the list; null for none.</summary>
    public WorldClockPlace? Announced
    {
        get
        {
            var key = this.settings.WorldClockAnnounce;
            return key.Length == 0 ? null : this.Places.FirstOrDefault(p => WorldClockSettings.AnnounceKey(p) == key);
        }
    }

    /// <summary>Announces <paramref name="place"/>'s time from now on, in place of any other; null stops announcing.</summary>
    public void Announce(WorldClockPlace? place)
        => this.settings.WorldClockAnnounce = place == null ? "" : WorldClockSettings.AnnounceKey(place);

    /// <summary>Takes a place off the list; if it was the one announced, nothing is announced any more.</summary>
    public void Remove(int index)
    {
        var places = this.Places;
        if (index < 0 || index >= places.Count)
            return;
        if (WorldClockSettings.AnnounceKey(places[index]) == this.settings.WorldClockAnnounce)
            this.Announce(null);
        this.settings.WorldClockPlaces = places.Where((_, i) => i != index).ToList();
    }

    /// <summary>Moves the place at <paramref name="index"/> up the list (<paramref name="by"/> -1) or down (+1).</summary>
    public void Move(int index, int by)
    {
        var places = this.Places.ToList();
        var to = index + by;
        if (index < 0 || index >= places.Count || to < 0 || to >= places.Count)
            return;
        (places[index], places[to]) = (places[to], places[index]);
        this.settings.WorldClockPlaces = places;
    }

    TimeSpan UntilNextMinute => WorldClockMath.UntilNextMinute(this.time.GetUtcNow());

    void Tick()
    {
        this.minute?.Invoke(this, EventArgs.Empty);
        if (this.minute == null)
            this.StopTimer();
        else
            this.timer?.Change(this.UntilNextMinute, Timeout.InfiniteTimeSpan);
    }

    void StopTimer()
    {
        this.timer?.Dispose();
        this.timer = null;
    }
}

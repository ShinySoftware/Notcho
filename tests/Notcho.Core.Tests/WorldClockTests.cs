using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>
/// The World Clock's arithmetic: sunrise and sunset against published times, the day and offset from here, working hours,
/// the converter's moment across a clock change, the minute tick, the bundled cities and how places are stored.
/// </summary>
public sealed class WorldClockTests
{
    static readonly TimeSpan Close = TimeSpan.FromMinutes(5);

    static TimeZoneInfo Zone(string id) => TimeZoneInfo.FindSystemTimeZoneById(id);

    static void Near(DateTimeOffset expected, DateTimeOffset? actual)
    {
        Assert.NotNull(actual);
        Assert.True((actual.Value - expected).Duration() <= Close, $"Expected about {expected:u}, was {actual.Value:u}");
    }

    [Fact]
    public void LondonMidsummerSunriseAndSunset()
    {
        // 04:43 and 21:21 BST.
        var day = Sun.Day(new DateOnly(2024, 6, 21), 51.51, -0.13);
        Near(new DateTimeOffset(2024, 6, 21, 3, 43, 0, TimeSpan.Zero), day.Rise);
        Near(new DateTimeOffset(2024, 6, 21, 20, 21, 0, TimeSpan.Zero), day.Set);
    }

    [Fact]
    public void NewYorkMidwinterSunriseAndSunset()
    {
        // 07:17 and 16:32 EST.
        var day = Sun.Day(new DateOnly(2024, 12, 21), 40.71, -74.01);
        Near(new DateTimeOffset(2024, 12, 21, 12, 17, 0, TimeSpan.Zero), day.Rise);
        Near(new DateTimeOffset(2024, 12, 21, 21, 32, 0, TimeSpan.Zero), day.Set);
    }

    [Fact]
    public void SydneySunriseFallsOnTheUtcDayBefore()
    {
        // 05:41 and 20:05 AEDT on the 21st.
        var day = Sun.Day(new DateOnly(2024, 12, 21), -33.87, 151.21);
        Near(new DateTimeOffset(2024, 12, 20, 18, 41, 0, TimeSpan.Zero), day.Rise);
        Near(new DateTimeOffset(2024, 12, 21, 9, 5, 0, TimeSpan.Zero), day.Set);
    }

    [Fact]
    public void TromsoHasPolarNightAndMidnightSun()
    {
        var winter = Sun.Day(new DateOnly(2024, 12, 21), 69.65, 18.96);
        Assert.Null(winter.Rise);
        Assert.Null(winter.Set);
        Assert.False(Sun.IsUp(new DateTimeOffset(2024, 12, 21, 11, 0, 0, TimeSpan.Zero), 69.65, 18.96));
        Assert.Null(Sun.Next(new DateTimeOffset(2024, 12, 21, 11, 0, 0, TimeSpan.Zero), 69.65, 18.96));

        Assert.True(Sun.IsUp(new DateTimeOffset(2024, 6, 21, 23, 0, 0, TimeSpan.Zero), 69.65, 18.96));
    }

    [Fact]
    public void TheSunIsUpAtNoonAndDownAtMidnight()
    {
        // Tokyo: noon is 03:00 UTC, midnight 15:00 UTC.
        Assert.True(Sun.IsUp(new DateTimeOffset(2024, 3, 20, 3, 0, 0, TimeSpan.Zero), 35.68, 139.69));
        Assert.False(Sun.IsUp(new DateTimeOffset(2024, 3, 20, 15, 0, 0, TimeSpan.Zero), 35.68, 139.69));
    }

    [Fact]
    public void TheNextSunEventIsTheComingSunsetByDayAndSunriseByNight()
    {
        // London at noon BST: tonight's sunset; at 23:00 BST: tomorrow's sunrise.
        Near(new DateTimeOffset(2024, 6, 21, 20, 21, 0, TimeSpan.Zero), Sun.Next(new DateTimeOffset(2024, 6, 21, 11, 0, 0, TimeSpan.Zero), 51.51, -0.13));
        Near(new DateTimeOffset(2024, 6, 22, 3, 43, 0, TimeSpan.Zero), Sun.Next(new DateTimeOffset(2024, 6, 21, 22, 0, 0, TimeSpan.Zero), 51.51, -0.13));
    }

    [Theory]
    [InlineData(0, 0, "")]
    [InlineData(9, 0, "+9h")]
    [InlineData(-5, 0, "-5h")]
    [InlineData(5, 30, "+5h30")]
    [InlineData(-3, -30, "-3h30")]
    [InlineData(5, 45, "+5h45")]
    [InlineData(13, 0, "+13h")]
    public void OffsetsAreWrittenShort(int hours, int minutes, string expected)
        => Assert.Equal(expected, WorldClockMath.OffsetText(new TimeSpan(hours, minutes, 0)));

    [Theory]
    [InlineData(8, 59, false)]
    [InlineData(9, 0, true)]
    [InlineData(13, 30, true)]
    [InlineData(17, 59, true)]
    [InlineData(18, 0, false)]
    [InlineData(23, 0, false)]
    public void WorkingHoursAreNineToSix(int hours, int minutes, bool expected)
        => Assert.Equal(expected, WorldClockMath.IsWorkingHours(new TimeSpan(hours, minutes, 0)));

    [Fact]
    public void TokyoIsTomorrowAndAheadFromTorontoInTheEvening()
    {
        var toronto = Zone("America/Toronto");
        // 20:00 EST on 10 January is 10:00 the next morning in Tokyo, fourteen hours on.
        var moment = new DateTimeOffset(2025, 1, 10, 20, 0, 0, TimeSpan.FromHours(-5));
        var at = WorldClockService.At(new WorldClockPlace("Tokyo", "Asia/Tokyo", 35.68, 139.69), moment, toronto)!;

        Assert.Equal(1, at.Days);
        Assert.Equal("+14h", at.Offset);
        Assert.Equal(new DateTime(2025, 1, 11, 10, 0, 0), at.Local.DateTime);
        Assert.True(at.IsWorkingHours);
        Assert.True(at.SunUp);
    }

    [Fact]
    public void HonoluluIsYesterdayFromSydneyInTheMorning()
    {
        var sydney = Zone("Australia/Sydney");
        // 08:00 AEDT on 10 January is 11:00 the day before in Honolulu.
        var moment = new DateTimeOffset(2025, 1, 10, 8, 0, 0, TimeSpan.FromHours(11));
        var at = WorldClockService.At(new WorldClockPlace("Honolulu", "Pacific/Honolulu", 21.31, -157.86), moment, sydney)!;

        Assert.Equal(-1, at.Days);
        Assert.Equal("-21h", at.Offset);
    }

    [Fact]
    public void AZonePickedByNameHasNoSun()
    {
        var at = WorldClockService.At(new WorldClockPlace("UTC", "UTC", null, null), DateTimeOffset.UtcNow, Zone("Europe/Paris"))!;
        Assert.Null(at.SunUp);
        Assert.Null(at.NextSun);
    }

    [Fact]
    public void AnUnknownZoneHasNoClock()
        => Assert.Null(WorldClockService.At(new WorldClockPlace("Atlantis", "Atlantis/Lost", null, null), DateTimeOffset.UtcNow, TimeZoneInfo.Utc));

    [Fact]
    public void ThePlannedTimeIsTodayHere()
    {
        var paris = Zone("Europe/Paris");
        var now = new DateTimeOffset(2025, 6, 10, 22, 30, 0, TimeSpan.Zero); // 00:30 on the 11th in Paris.
        var planned = WorldClockMath.PlanInstant(now, paris, 14 * 60 + 30);
        Assert.Equal(new DateTimeOffset(2025, 6, 11, 14, 30, 0, TimeSpan.FromHours(2)), planned);
    }

    [Fact]
    public void APlannedTimeTheClocksSkipIsAnHourLater()
    {
        var newYork = Zone("America/New_York");
        // 10 March 2024: 02:00 to 03:00 doesn't happen in New York.
        var now = new DateTimeOffset(2024, 3, 10, 15, 0, 0, TimeSpan.Zero);
        var planned = WorldClockMath.PlanInstant(now, newYork, 2 * 60 + 30);
        Assert.Equal(new DateTimeOffset(2024, 3, 10, 3, 30, 0, TimeSpan.FromHours(-4)), planned);
    }

    [Fact]
    public void TheTickLandsJustPastTheNextMinute()
    {
        var wait = WorldClockMath.UntilNextMinute(new DateTimeOffset(2025, 1, 1, 9, 41, 45, TimeSpan.Zero));
        Assert.InRange(wait, TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(15.2));
        Assert.Equal(9 * 60 + 30, WorldClockMath.QuarterHour(new DateTimeOffset(2025, 1, 1, 9, 41, 45, TimeSpan.Zero)));
    }

    [Fact]
    public void EveryBundledCityHasAZoneThisSystemKnows()
    {
        var missing = WorldCities.All.Where(c => WorldCities.Zone(c.Zone) == null).Select(c => $"{c.Name}: {c.Zone}").ToList();
        Assert.Empty(missing);
        Assert.True(WorldCities.All.Count >= 300);
        Assert.Equal(WorldCities.All.Count, WorldCities.All.DistinctBy(c => (c.Name, c.Country)).Count());
        Assert.All(WorldCities.All, c =>
        {
            Assert.InRange(c.Latitude, -90, 90);
            Assert.InRange(c.Longitude, -180, 180);
        });
    }

    [Fact]
    public void APlaceSavedUnderARenamedZoneStillFindsIt()
    {
        // Kyiv was saved as "Europe/Kiev" before the cities took IANA's new name, which Linux's tzdata has alone.
        Assert.NotNull(WorldCities.Zone("Europe/Kiev"));
        Assert.NotNull(WorldCities.Zone("Europe/Kyiv"));
        Assert.Equal("Kyiv", WorldCities.ForZone("Europe/Kiev")?.Name);
    }

    [Fact]
    public void EachBundledCityIsInItsZonesHalfOfTheWorld()
    {
        // A city typed with the wrong zone (or a longitude's sign dropped) shows the sun at the wrong time: its standard
        // offset and its longitude should agree to within a few hours.
        var january = new DateTimeOffset(2025, 1, 15, 12, 0, 0, TimeSpan.Zero);
        var july = new DateTimeOffset(2025, 7, 15, 12, 0, 0, TimeSpan.Zero);
        var wrong = WorldCities.All
            .Where(c =>
            {
                var zone = WorldCities.Zone(c.Zone)!;
                var offset = Math.Min(zone.GetUtcOffset(january).TotalHours, zone.GetUtcOffset(july).TotalHours);
                var solar = c.Longitude / 15;
                var gap = Math.Abs(offset - solar);
                return Math.Min(gap, 24 - gap) > 3.5;
            })
            .Select(c => c.Name)
            .ToList();
        Assert.Empty(wrong);
    }

    [Theory]
    [InlineData("tok", "Tokyo")]
    [InlineData("sao paulo", "São Paulo")]
    [InlineData("TORONTO", "Toronto")]
    [InlineData("japan", "Tokyo")]
    [InlineData("Asia/Kolkata", "Kolkata")]
    public void SearchFindsCitiesByNameCountryAndZone(string query, string first)
        => Assert.Equal(first, WorldCities.Search(query, 8)[0].Name);

    [Fact]
    public void SearchFindsZonesTheTableDoesNotHave()
    {
        // Windows lists its own zones, each with one IANA name, so a zone that only shares another's clock isn't there.
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows lists only one IANA zone for each of its own.");
        var found = WorldCities.Search("Boise", 8);
        var boise = Assert.Single(found);
        Assert.Equal("America/Boise", boise.Zone);
        Assert.Null(boise.Latitude);
    }

    [Fact]
    public void SearchForNothingFindsNothing() => Assert.Empty(WorldCities.Search("  ", 8));

    [Fact]
    public void ZonesAreNamedForTheirCity()
    {
        Assert.Equal("Buenos Aires", WorldCities.ZoneName("America/Argentina/Buenos_Aires"));
        Assert.Equal("UTC", WorldCities.ZoneName("UTC"));
        Assert.Equal("Tokyo", WorldCities.ForZone("Asia/Tokyo")!.Name);
    }

    [Fact]
    public void PlacesAreStoredInOrderWithOrWithoutCoordinates()
    {
        var settings = new WorldClockSettings();
        settings.Bind(new DrawTests.MemorySettings());
        Assert.Equal(WorldClockSettings.Defaults, settings.WorldClockPlaces);

        WorldClockPlace[] places = [new("Tokyo", "Asia/Tokyo", 35.68, 139.69), new("Boise", "America/Boise", null, null), new("A|B", "UTC", null, null)];
        settings.WorldClockPlaces = places;

        Assert.Equal([places[0], places[1], places[2] with { Name = "A B" }], settings.WorldClockPlaces);
        Assert.Null(WorldClockSettings.Parse("broken"));

        settings.WorldClockPlaces = [];
        Assert.Empty(settings.WorldClockPlaces);
    }
}

using System.Globalization;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>
/// Announcing one city's time: when the next announcement falls on that city's own clock, the night's quiet hours here,
/// what is said, and how the one announced city is stored and let go of.
/// </summary>
public sealed class WorldClockAnnounceTests
{
    static TimeZoneInfo Zone(string id) => TimeZoneInfo.FindSystemTimeZoneById(id);

    static DateTimeOffset Utc(int hour, int minute, int second = 0) => new(2026, 12, 11, hour, minute, second, TimeSpan.Zero);

    [Theory]
    [InlineData(10, 20, 60, 11, 0)]
    [InlineData(10, 20, 30, 10, 30)]
    [InlineData(10, 20, 15, 10, 30)]
    [InlineData(10, 0, 60, 11, 0)]
    [InlineData(10, 59, 15, 11, 0)]
    public void The_next_announcement_is_the_next_whole_interval_on_that_clock(int hour, int minute, int every, int nextHour, int nextMinute)
        => Assert.Equal(Utc(nextHour, nextMinute), WorldClockMath.NextAnnouncement(Utc(hour, minute, 12), Zone("Europe/London"), every));

    [Fact]
    public void A_city_half_an_hour_off_is_announced_on_its_own_hour()
    {
        // India is UTC+5:30: its hour falls on the half hour UTC.
        var next = WorldClockMath.NextAnnouncement(Utc(10, 5), Zone("Asia/Kolkata"), 60);
        Assert.Equal(Utc(10, 30), next);
        Assert.Equal(0, TimeZoneInfo.ConvertTime(next, Zone("Asia/Kolkata")).Minute);
    }

    [Fact]
    public void A_city_three_quarters_off_is_announced_on_its_own_hour()
    {
        // Nepal is UTC+5:45.
        Assert.Equal(Utc(10, 15), WorldClockMath.NextAnnouncement(Utc(10, 5), Zone("Asia/Kathmandu"), 60));
    }

    [Fact]
    public void Exactly_on_the_hour_the_next_is_the_hour_after()
        => Assert.Equal(Utc(11, 0), WorldClockMath.NextAnnouncement(Utc(10, 0), Zone("UTC"), 60));

    [Theory]
    [InlineData(22, 0, true)]
    [InlineData(3, 0, true)]
    [InlineData(6, 59, true)]
    [InlineData(7, 0, false)]
    [InlineData(21, 59, false)]
    public void Night_is_ten_until_seven(int hour, int minute, bool quiet)
        => Assert.Equal(quiet, WorldClockMath.IsQuietHours(new TimeSpan(hour, minute, 0)));

    [Fact]
    public void The_time_is_said_as_the_language_writes_it()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            var local = new DateTimeOffset(2026, 12, 11, 21, 0, 0, TimeSpan.FromHours(9));
            var said = WorldClockAnnouncer.Sentence(local, "Tokyo", (time, place) => $"It's {time} in {place}.");
            // The place's own 9 PM, not here's; .NET writes a narrow space before PM, which voices read as a space.
            Assert.StartsWith("It's 9:00", said);
            Assert.EndsWith("PM in Tokyo.", said);
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public void One_city_is_announced_and_removing_it_stops_announcing()
    {
        var settings = new WorldClockSettings();
        settings.Bind(new DrawTests.MemorySettings());
        var clocks = new WorldClockService(settings, TimeProvider.System, new Inline());
        Assert.Null(clocks.Announced);

        var tokyo = WorldClockSettings.Defaults[2];
        clocks.Announce(tokyo);
        Assert.Equal(tokyo, clocks.Announced);

        clocks.Announce(WorldClockSettings.Defaults[0]);
        Assert.Equal(WorldClockSettings.Defaults[0], clocks.Announced);

        clocks.Remove(0);
        Assert.Null(clocks.Announced);
        Assert.Equal("", settings.WorldClockAnnounce);
    }

    [Fact]
    public void Removing_another_city_keeps_the_announced_one()
    {
        var settings = new WorldClockSettings();
        settings.Bind(new DrawTests.MemorySettings());
        var clocks = new WorldClockService(settings, TimeProvider.System, new Inline());
        clocks.Announce(WorldClockSettings.Defaults[2]);

        clocks.Remove(0);
        Assert.Equal(WorldClockSettings.Defaults[2], clocks.Announced);
    }

    [Fact]
    public void How_often_is_one_of_the_choices()
    {
        var settings = new WorldClockSettings();
        settings.Bind(new DrawTests.MemorySettings());
        Assert.Equal(60, settings.WorldClockAnnounceEvery);
        settings.WorldClockAnnounceEvery = 15;
        Assert.Equal(15, settings.WorldClockAnnounceEvery);
        settings.WorldClockAnnounceEvery = 7;
        Assert.Equal(60, settings.WorldClockAnnounceEvery);
        Assert.True(settings.WorldClockAnnounceQuiet);
    }

    sealed class Inline : IDispatcher
    {
        public bool IsDispatchRequired => false;
        public bool Dispatch(Action action)
        {
            action();
            return true;
        }
        public bool DispatchDelayed(TimeSpan delay, Action action)
        {
            action();
            return true;
        }
        public IDispatcherTimer CreateTimer() => throw new NotSupportedException();
    }
}

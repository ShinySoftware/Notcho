using System.Globalization;

namespace Notcho.Services;

/// <summary>
/// The arithmetic the World Clock tab is drawn from, kept apart from the views so it can be tested: how a city's day and
/// offset compare with here, what counts as working hours, the converter's moment, and when the next minute starts.
/// </summary>
static class WorldClockMath
{
    /// <summary>Working hours start at nine, local time: the converter marks a city green from then.</summary>
    public static readonly TimeSpan WorkStarts = TimeSpan.FromHours(9);

    /// <summary>Working hours end at six in the evening, local time: from then the converter marks a city orange.</summary>
    public static readonly TimeSpan WorkEnds = TimeSpan.FromHours(18);

    /// <summary>A little past the minute, so a timer that fires a hair early still lands in the new minute.</summary>
    static readonly TimeSpan Slack = TimeSpan.FromMilliseconds(50);

    /// <summary>The calendar days between here and the city: 1 when it's already tomorrow there, -1 when it's still yesterday.</summary>
    public static int DayOffset(DateTimeOffset here, DateTimeOffset city) => (city.Date - here.Date).Days;

    /// <summary>
    /// How far the city's clock is from here, as the tab writes it: "+9h", "-5h", "+5h30", "-3h30"; empty when the two
    /// clocks read the same, which the tab says in words.
    /// </summary>
    public static string OffsetText(TimeSpan difference)
    {
        if (difference == TimeSpan.Zero)
            return "";
        var sign = difference < TimeSpan.Zero ? "-" : "+";
        var size = difference.Duration();
        var hours = ((int)size.TotalHours).ToString(CultureInfo.InvariantCulture);
        return size.Minutes == 0 ? $"{sign}{hours}h" : $"{sign}{hours}h{size.Minutes:00}";
    }

    /// <summary>Whether a local time of day is within working hours, nine in the morning up to (not including) six.</summary>
    public static bool IsWorkingHours(TimeSpan timeOfDay) => timeOfDay >= WorkStarts && timeOfDay < WorkEnds;

    /// <summary>
    /// The moment the converter asks about: today here (the day <paramref name="now"/> falls on in <paramref name="here"/>)
    /// at <paramref name="minutes"/> past midnight. A time skipped by the clocks going forward is taken an hour later, as a
    /// clock on the wall reads it; a time that happens twice takes the first.
    /// </summary>
    public static DateTimeOffset PlanInstant(DateTimeOffset now, TimeZoneInfo here, int minutes)
    {
        var today = TimeZoneInfo.ConvertTime(now, here).Date;
        var local = DateTime.SpecifyKind(today.AddMinutes(Math.Clamp(minutes, 0, MinutesInDay - 1)), DateTimeKind.Unspecified);
        if (here.IsInvalidTime(local))
            local = local.AddHours(1);
        var offset = here.IsAmbiguousTime(local) ? here.GetAmbiguousTimeOffsets(local).Max() : here.GetUtcOffset(local);
        return new DateTimeOffset(local, offset);
    }

    /// <summary>Announcements keep quiet from ten at night, here.</summary>
    public static readonly TimeSpan QuietStarts = TimeSpan.FromHours(22);

    /// <summary>Announcements start again at seven in the morning, here.</summary>
    public static readonly TimeSpan QuietEnds = TimeSpan.FromHours(7);

    /// <summary>Whether a time of day here is in the night's quiet hours, ten at night up to (not including) seven.</summary>
    public static bool IsQuietHours(TimeSpan timeOfDay) => timeOfDay >= QuietStarts || timeOfDay < QuietEnds;

    /// <summary>
    /// The next moment after <paramref name="after"/> when the clock in <paramref name="zone"/> reads a whole multiple of
    /// <paramref name="every"/> minutes past the hour (on the hour for 60). Worked out on that place's own clock, so a city
    /// half an hour off here (India, Newfoundland) is announced on its hour, not on ours.
    /// </summary>
    public static DateTimeOffset NextAnnouncement(DateTimeOffset after, TimeZoneInfo zone, int every)
    {
        var local = TimeZoneInfo.ConvertTime(after, zone);
        var minute = new DateTimeOffset(local.Year, local.Month, local.Day, local.Hour, local.Minute, 0, local.Offset);
        var past = minute.Minute % every;
        var next = minute.AddMinutes(every - past);
        return next.ToUniversalTime();
    }

    /// <summary>The minutes in a day: the converter's slider runs from 0 up to one short of this.</summary>
    public const int MinutesInDay = 24 * 60;

    /// <summary>How long from <paramref name="now"/> until the next minute starts, so the tab ticks on the minute.</summary>
    public static TimeSpan UntilNextMinute(DateTimeOffset now)
    {
        var into = TimeSpan.FromTicks(now.Ticks % TimeSpan.TicksPerMinute);
        return TimeSpan.FromMinutes(1) - into + Slack;
    }

    /// <summary>The converter's starting point: the time of day now, down to the quarter hour its slider moves by.</summary>
    public static int QuarterHour(DateTimeOffset local) => (int)local.TimeOfDay.TotalMinutes / 15 * 15;
}

/// <summary>A day's sunrise and sunset, as instants; both null in a polar night or a midnight sun.</summary>
readonly record struct SunDay(DateTimeOffset? Rise, DateTimeOffset? Set);

/// <summary>
/// Where the sun is, roughly: NOAA's low-precision formulas (the year's fraction, the equation of time and the sun's
/// declination), good to a few minutes, which is all a sun or a moon beside a clock needs. No network, no tables.
/// </summary>
static class Sun
{
    /// <summary>The sun's centre this far below the horizon is sunrise or sunset: its radius and the air's refraction.</summary>
    const double Horizon = -0.833;

    /// <summary>Whether the sun is up at <paramref name="instant"/> where the city is.</summary>
    public static bool IsUp(DateTimeOffset instant, double latitude, double longitude) => Elevation(instant, latitude, longitude) > Horizon;

    /// <summary>The sun's height above the horizon, in degrees, at <paramref name="instant"/>.</summary>
    public static double Elevation(DateTimeOffset instant, double latitude, double longitude)
    {
        var utc = instant.UtcDateTime;
        var (declination, equation) = Position(utc.DayOfYear, utc.TimeOfDay.TotalHours);
        var solarMinutes = utc.TimeOfDay.TotalMinutes + equation + 4 * longitude;
        var hourAngle = Radians(solarMinutes / 4 - 180);
        var phi = Radians(latitude);
        var cosZenith = Math.Sin(phi) * Math.Sin(declination) + Math.Cos(phi) * Math.Cos(declination) * Math.Cos(hourAngle);
        return 90 - Degrees(Math.Acos(Math.Clamp(cosZenith, -1, 1)));
    }

    /// <summary>
    /// Sunrise and sunset on <paramref name="date"/>, the day around the city's solar noon. Either may fall on the UTC day
    /// before or after (Tokyo's sunrise is the evening before in UTC).
    /// </summary>
    public static SunDay Day(DateOnly date, double latitude, double longitude)
    {
        var noonHours = 12 - longitude / 15;
        var (declination, equation) = Position(date.DayOfYear, noonHours);
        var phi = Radians(latitude);
        var cosHourAngle = (Math.Sin(Radians(Horizon)) - Math.Sin(phi) * Math.Sin(declination)) / (Math.Cos(phi) * Math.Cos(declination));
        if (cosHourAngle is > 1 or < -1)
            return new SunDay(null, null);

        var hourAngle = Degrees(Math.Acos(cosHourAngle));
        var noon = 720 - 4 * longitude - equation;
        var midnight = new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        return new SunDay(midnight.AddMinutes(noon - 4 * hourAngle), midnight.AddMinutes(noon + 4 * hourAngle));
    }

    /// <summary>The next sunrise or sunset after <paramref name="instant"/>; null where the sun neither rises nor sets for days.</summary>
    public static DateTimeOffset? Next(DateTimeOffset instant, double latitude, double longitude)
    {
        var solarDay = DateOnly.FromDateTime(instant.UtcDateTime.AddHours(longitude / 15));
        return Enumerable.Range(-1, 3)
            .Select(d => Day(solarDay.AddDays(d), latitude, longitude))
            .SelectMany(d => new[] { d.Rise, d.Set })
            .Where(t => t > instant)
            .Min();
    }

    /// <summary>The sun's declination (radians) and the equation of time (minutes) on a day of the year, at an hour UTC.</summary>
    static (double Declination, double Equation) Position(int dayOfYear, double hours)
    {
        var gamma = 2 * Math.PI / 365 * (dayOfYear - 1 + (hours - 12) / 24);
        var equation = 229.18 * (0.000075 + 0.001868 * Math.Cos(gamma) - 0.032077 * Math.Sin(gamma) - 0.014615 * Math.Cos(2 * gamma) - 0.040849 * Math.Sin(2 * gamma));
        var declination = 0.006918 - 0.399912 * Math.Cos(gamma) + 0.070257 * Math.Sin(gamma) - 0.006758 * Math.Cos(2 * gamma)
            + 0.000907 * Math.Sin(2 * gamma) - 0.002697 * Math.Cos(3 * gamma) + 0.00148 * Math.Sin(3 * gamma);
        return (declination, equation);
    }

    static double Radians(double degrees) => degrees * Math.PI / 180;

    static double Degrees(double radians) => radians * 180 / Math.PI;
}

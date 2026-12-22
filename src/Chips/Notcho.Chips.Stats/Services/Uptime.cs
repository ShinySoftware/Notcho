namespace Notcho.Services;

/// <summary>How long the computer has been up, in the two biggest units worth saying: days and hours, hours and minutes, or minutes.</summary>
public readonly record struct Uptime(int Days, int Hours, int Minutes)
{
    /// <summary>The time since <paramref name="boot"/>, never less than nothing (a clock put back).</summary>
    public static Uptime Since(DateTimeOffset boot, DateTimeOffset now)
    {
        var up = now - boot;
        if (up < TimeSpan.Zero)
            up = TimeSpan.Zero;
        return new Uptime(up.Days, up.Hours, up.Minutes);
    }

    /// <summary>"3 d 4 h", "5 h 12 min" or "12 min", in the words given.</summary>
    public string Say(Func<int, int, string> daysHours, Func<int, int, string> hoursMinutes, Func<int, string> minutes)
        => this.Days > 0 ? daysHours(this.Days, this.Hours)
            : this.Hours > 0 ? hoursMinutes(this.Hours, this.Minutes)
            : minutes(this.Minutes);
}

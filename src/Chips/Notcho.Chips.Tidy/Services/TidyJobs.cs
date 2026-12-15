using System.Globalization;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>How often an automatic clean runs.</summary>
public enum TidyEvery { Day, Week, Month }

/// <summary>
/// An automatic clean, set up in Settings ▸ Tidy: which rows it cleans, how often, and when it last ran on this computer.
/// It runs once it's due and the computer is idle (<see cref="TidyIdle"/>), without asking: the rows are chosen here
/// instead, and the rules a clean from the tab keeps (projects built lately, folders ignored, what's been used this
/// week) still hold.
/// </summary>
/// <param name="Rows">The row ids it cleans, as the tab names them (<c>projects-dotnet</c>, <c>temp</c>).</param>
/// <param name="LastRun">When it last ran here, or null before it has.</param>
/// <param name="LastFreed">What it freed then, in bytes.</param>
public sealed record TidyJob(string Id, IReadOnlyList<string> Rows, TidyEvery Every, bool On, DateTimeOffset? LastRun = null, long LastFreed = 0)
{
    /// <summary>The time between runs.</summary>
    public TimeSpan Interval => this.Every switch
    {
        TidyEvery.Day => TimeSpan.FromDays(1),
        TidyEvery.Week => TimeSpan.FromDays(7),
        _ => TimeSpan.FromDays(30)
    };

    /// <summary>On, with something to clean, and never run or last run at least <see cref="Interval"/> ago.</summary>
    public bool IsDue(DateTimeOffset now) => this.On && this.Rows.Count > 0 && (this.LastRun is not { } last || now - last >= this.Interval);

    /// <summary>
    /// The job as one stored line: id, how often, on, its rows (comma separated), when it last ran (Unix seconds, empty
    /// before it has) and what it freed. A row id never holds a bar or a comma.
    /// </summary>
    public string ToLine() => String.Join('|',
        this.Id,
        this.Every.ToString(),
        this.On ? "1" : "0",
        String.Join(',', this.Rows),
        this.LastRun is { } last ? last.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture) : "",
        this.LastFreed.ToString(CultureInfo.InvariantCulture));

    /// <summary>A stored line back as a job, or null when it isn't one (an older or damaged line is dropped, not guessed at).</summary>
    public static TidyJob? Parse(string line)
    {
        var parts = line.Split('|');
        if (parts.Length < 4 || parts[0].Length == 0 || !Enum.TryParse<TidyEvery>(parts[1], out var every))
            return null;
        var rows = parts[3].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        DateTimeOffset? last = parts.Length > 4 && Int64.TryParse(parts[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds)
            ? DateTimeOffset.FromUnixTimeSeconds(seconds)
            : null;
        var freed = parts.Length > 5 && Int64.TryParse(parts[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out var bytes) ? bytes : 0;
        return new TidyJob(parts[0], rows, every, parts[2] == "1", last, freed);
    }
}

/// <summary>
/// When the computer counts as idle enough for an automatic clean, which reads and deletes a lot of files: nobody has
/// touched the keyboard or mouse for <see cref="InputQuiet"/>, the processor has been mostly quiet (under
/// <see cref="QuietCpu"/> percent), and it isn't running on its battery.
/// </summary>
public static class TidyIdle
{
    /// <summary>How long without a key, click or pointer move.</summary>
    public static readonly TimeSpan InputQuiet = TimeSpan.FromMinutes(10);

    /// <summary>The processor's busy share, across every core, under which it counts as quiet.</summary>
    public const double QuietCpu = 25;

    /// <summary>
    /// Idle by every measure that can be read. On a battery it never is. Where the time since input can't be read (a
    /// Linux desktop other than GNOME), the processor alone decides; with neither readable, it's never idle, as there's no
    /// telling.
    /// </summary>
    /// <param name="sinceInput">The time since the last input, or null when it can't be read.</param>
    /// <param name="cpuPercent">The processor's busy share over the last while, or null when it can't be read.</param>
    /// <param name="battery">The battery now, or null with none.</param>
    public static bool IsIdle(TimeSpan? sinceInput, double? cpuPercent, BatteryReading? battery)
    {
        if (battery is { OnPower: false })
            return false;
        if (sinceInput == null && cpuPercent == null)
            return false;
        var inputQuiet = sinceInput is not { } since || since >= InputQuiet;
        var cpuQuiet = cpuPercent is not { } cpu || cpu < QuietCpu;
        return inputQuiet && cpuQuiet;
    }
}

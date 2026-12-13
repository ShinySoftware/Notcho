using System.Globalization;

namespace Notcho.Chips;

/// <summary>
/// When a setting was last changed, as Settings sync compares it: a hybrid logical clock's reading (the wall clock in
/// milliseconds, a counter for changes within the same millisecond or behind another computer's clock) and the computer
/// that made it, which settles a tie. Later is greater; the same reading is the same change, wherever it's seen.
/// </summary>
public readonly record struct HlcStamp(long Time, int Counter, string Node) : IComparable<HlcStamp>
{
    /// <summary>What a setting had before Settings sync stamped anything: older than any change, ties settled by the computer.</summary>
    public static HlcStamp Baseline(string node) => new(0, 0, node);

    public int CompareTo(HlcStamp other)
    {
        var time = this.Time.CompareTo(other.Time);
        if (time != 0)
            return time;
        var counter = this.Counter.CompareTo(other.Counter);
        return counter != 0 ? counter : String.CompareOrdinal(this.Node, other.Node);
    }

    public static bool operator >(HlcStamp a, HlcStamp b) => a.CompareTo(b) > 0;
    public static bool operator <(HlcStamp a, HlcStamp b) => a.CompareTo(b) < 0;

    /// <summary>As stored and sent: "time.counter.node", which sorts as the stamps do for the same node length.</summary>
    public override string ToString() => $"{this.Time.ToString("D13", CultureInfo.InvariantCulture)}.{this.Counter.ToString("D5", CultureInfo.InvariantCulture)}.{this.Node}";

    /// <summary>A stamp <see cref="ToString"/> wrote, or null for anything else.</summary>
    public static HlcStamp? Parse(string? text)
    {
        var parts = (text ?? "").Split('.', 3);
        if (parts.Length != 3 || parts[2].Length == 0
            || !Int64.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var time)
            || !Int32.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var counter))
            return null;
        return new HlcStamp(time, counter, parts[2]);
    }
}

/// <summary>
/// This computer's hybrid logical clock: each reading later than the last, and later than any stamp seen from another
/// computer, so a change made here after one synced from elsewhere always wins over it, whatever the two wall clocks say.
/// </summary>
public sealed class HybridClock
{
    /// <summary>How far ahead of this computer's clock another's stamp may be before it's turned away rather than followed.</summary>
    public static readonly TimeSpan MaxAhead = TimeSpan.FromDays(1);

    readonly TimeProvider time;
    readonly Lock gate = new();
    long last;
    int counter;

    public HybridClock(string node, TimeProvider time)
    {
        this.Node = node;
        this.time = time;
    }

    /// <summary>This computer's part of each stamp: settles ties.</summary>
    public string Node { get; }

    /// <summary>A stamp for a change made now.</summary>
    public HlcStamp Now()
    {
        var wall = this.time.GetUtcNow().ToUnixTimeMilliseconds();
        lock (this.gate)
        {
            if (wall > this.last)
            {
                this.last = wall;
                this.counter = 0;
            }
            else
            {
                this.counter++;
            }
            return new HlcStamp(this.last, this.counter, this.Node);
        }
    }

    /// <summary>Whether a stamp from elsewhere is believable: not further ahead of this computer's clock than <see cref="MaxAhead"/>.</summary>
    public bool IsPlausible(HlcStamp stamp) => stamp.Time <= (this.time.GetUtcNow() + MaxAhead).ToUnixTimeMilliseconds();

    /// <summary>A stamp seen (stored, or from another computer): the next reading comes after it.</summary>
    public void Observe(HlcStamp stamp)
    {
        lock (this.gate)
        {
            if (stamp.Time > this.last || (stamp.Time == this.last && stamp.Counter > this.counter))
            {
                this.last = stamp.Time;
                this.counter = stamp.Counter;
            }
        }
    }
}

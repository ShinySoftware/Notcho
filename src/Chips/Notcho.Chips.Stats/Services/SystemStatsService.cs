using Shiny;
using Notcho.Platform;

namespace Notcho.Services;

public sealed record SystemStats(
    double CpuPercent,
    double? GpuPercent,
    ulong MemoryUsed,
    ulong MemoryTotal,
    double DiskReadPerSec,
    double DiskWritePerSec,
    double NetInPerSec,
    double NetOutPerSec
)
{
    public double MemoryPercent => this.MemoryTotal == 0 ? 0 : 100d * this.MemoryUsed / this.MemoryTotal;
}

/// <summary>
/// Turns the system counters into rates. It does nothing on its own: no timer, no sampling at startup. The
/// Stats tab calls <see cref="Begin"/> when it opens and <see cref="Sample"/> once a second while it is on
/// screen, and the closed notch does the same while it shows a reading. The two are never on screen
/// together, and nothing else reads the counters, so with neither showing the work stops entirely.
/// </summary>
[Singleton]
public sealed class SystemStatsService
{
    static readonly SystemStatsServiceLocalized L = new(Strings.For<SystemStatsService>());

    /// <summary>Showing the readings again within this long carries on, rather than starting them over.</summary>
    static readonly TimeSpan ResumeWindow = TimeSpan.FromSeconds(3);

    readonly TimeProvider time;
    readonly ISystemCounters counters;
    (ulong Busy, ulong Total) lastCpu;
    (ulong Read, ulong Written) lastDisk;
    (ulong In, ulong Out) lastNet;
    DateTimeOffset lastSample;

    public SystemStatsService(TimeProvider time, ISystemCounters counters, SpeedTestService speedTest)
    {
        this.time = time;
        this.counters = counters;
        this.SpeedTest = speedTest;
    }

    /// <summary>The System tab's speed test, which runs only when its button is pressed.</summary>
    public SpeedTestService SpeedTest { get; }

    /// <summary>When the computer last started, for the tab's uptime; null where the head can't say.</summary>
    public DateTimeOffset? BootTime() => this.counters.BootTime();

    // ---------------------------------------------------------------------------------------------
    // Drives
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// How long a reading of the drives' space is kept. Space changes slowly, and reading it can wait on a
    /// network drive, so it's read when the drives are first shown and then this often while they are.
    /// </summary>
    static readonly TimeSpan DrivesFor = TimeSpan.FromSeconds(30);

    DateTimeOffset drivesRead;
    volatile bool readingDrives;

    /// <summary>The drives and their space, as last read; null before the first reading finishes.</summary>
    public IReadOnlyList<VolumeReading>? Drives { get; private set; }

    /// <summary>
    /// Reads the drives again, off the main thread, when the last reading is older than
    /// <see cref="DrivesFor"/> (or always, when <paramref name="force"/>d). The new reading shows in
    /// <see cref="Drives"/> when it's done; the System tab picks it up on its next tick.
    /// </summary>
    public void RefreshDrives(bool force = false)
    {
        if (this.readingDrives)
            return;
        if (!force && this.Drives != null && this.time.GetUtcNow() - this.drivesRead < DrivesFor)
            return;

        this.readingDrives = true;
        _ = this.ReadDrivesAsync();
    }

    async Task ReadDrivesAsync()
    {
        try
        {
            this.Drives = await Task.Run(this.counters.Volumes).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            this.Drives ??= [];
        }
        finally
        {
            this.drivesRead = this.time.GetUtcNow();
            this.readingDrives = false;
        }
    }

    /// <summary>Recent CPU readings, newest last, for the sparkline.</summary>
    public Queue<double> CpuHistory { get; } = new();

    /// <summary>The last reading, or null before the first one since <see cref="Begin"/>.</summary>
    public SystemStats? Current { get; private set; }

    /// <summary>
    /// The Stats tab opened, or a closed notch with readings in it was built. Takes a baseline for the rates —
    /// unless readings were showing a moment ago (a rebuild, the closed notch opening onto the Stats tab), in
    /// which case the readings and the sparkline carry on.
    /// </summary>
    public void Begin()
    {
        if (this.Current != null && this.time.GetUtcNow() - this.lastSample < ResumeWindow)
            return;

        this.Current = null;
        this.CpuHistory.Clear();
        this.Prime();
    }

    void Prime()
    {
        this.lastCpu = this.counters.CpuTicks();
        this.lastDisk = this.counters.DiskBytes();
        this.lastNet = this.counters.NetworkBytes();
        this.lastSample = this.time.GetUtcNow();
    }

    /// <summary>
    /// A second reading within this long of the last returns that one. With the panel open, the peek above it
    /// and the Stats tab both tick on the same second; the second sample would see a few milliseconds of
    /// counters, which for disk and network is nothing, and show zero.
    /// </summary>
    static readonly TimeSpan ShareWindow = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// A reading for something asked often with no start of its own (a deck key, drawn whenever it might have changed):
    /// the first ask takes the baseline, and null is given until it's old enough to measure from. Asking again doesn't
    /// take it again, or there would never be a reading, and the counters would be read at every ask.
    /// </summary>
    public SystemStats? SampleOrBegin()
    {
        if (this.Current != null)
            return this.Sample();
        if (this.lastSample == default)
        {
            this.Begin();
            return null;
        }
        return this.time.GetUtcNow() - this.lastSample < ShareWindow ? null : this.Sample();
    }

    public SystemStats Sample()
    {
        var now = this.time.GetUtcNow();
        if (this.Current is { } shared && now - this.lastSample < ShareWindow)
            return shared;

        var seconds = Math.Max(0.2, (now - this.lastSample).TotalSeconds);

        var cpu = this.counters.CpuTicks();
        var busy = cpu.Busy - this.lastCpu.Busy;
        var total = cpu.Total - this.lastCpu.Total;
        var cpuPercent = total == 0 ? 0 : 100d * busy / total;

        var disk = this.counters.DiskBytes();
        var net = this.counters.NetworkBytes();
        var (used, memTotal) = this.counters.Memory();

        this.Current = new SystemStats(
            cpuPercent,
            this.counters.GpuUtilisation(),
            used,
            memTotal,
            Rate(disk.Read, this.lastDisk.Read, seconds),
            Rate(disk.Written, this.lastDisk.Written, seconds),
            Rate(net.In, this.lastNet.In, seconds),
            Rate(net.Out, this.lastNet.Out, seconds)
        );

        this.lastCpu = cpu;
        this.lastDisk = disk;
        this.lastNet = net;
        this.lastSample = now;

        this.CpuHistory.Enqueue(cpuPercent);
        while (this.CpuHistory.Count > 24)
            this.CpuHistory.Dequeue();

        return this.Current;
    }

    // The network counters are 32-bit and wrap; a sample that went backwards is dropped, not negative.
    static double Rate(ulong now, ulong before, double seconds)
        => now >= before ? (now - before) / seconds : 0;

    public static string Bytes(double bytes) => ByteText.Bytes(bytes);

    /// <summary>A rate in four characters at most, for the closed notch (see <see cref="ByteText.Compact"/>).</summary>
    public static string Compact(double bytes) => ByteText.Compact(bytes);

    /// <summary>The widest <see cref="Compact"/> can be, to measure by.</summary>
    public const string CompactWidest = ByteText.CompactWidest;
}

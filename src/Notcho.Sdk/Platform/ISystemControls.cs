namespace Notcho.Platform;

/// <summary>The default output device's volume and mute.</summary>
public interface IAudioControl
{
    /// <summary>0..1, or null when the output device has no volume control (HDMI, some interfaces).</summary>
    float? Volume { get; }

    bool IsMuted { get; }

    /// <summary>Sets the volume, unmuting when it is above zero.</summary>
    void SetVolume(float value);

    void SetMuted(bool muted);

    /// <summary>
    /// Calls <paramref name="onChange"/> when the default output device, its volume or its mute changes.
    /// Called once. It may arrive on any thread; the caller hops to the main thread before reading.
    /// </summary>
    void Observe(Action onChange);
}

/// <summary>The built-in (or main) display's brightness.</summary>
public interface IBrightnessControl
{
    /// <summary>0..1, or null when the display's brightness can't be read (most external monitors).</summary>
    float? Brightness { get; }

    void SetBrightness(float value);

    /// <summary>
    /// Calls <paramref name="onChange"/> whenever the brightness changes, on any thread. False when the
    /// system can't say, in which case the caller polls instead.
    /// </summary>
    bool Observe(Action onChange);
}

/// <summary>The raw, ever-growing counters behind the Stats tab. The service turns them into rates.</summary>
public interface ISystemCounters
{
    /// <summary>CPU time spent busy, and in all, across every core, in any consistent unit.</summary>
    (ulong Busy, ulong Total) CpuTicks();

    /// <summary>Memory in use and installed, in bytes.</summary>
    (ulong Used, ulong Total) Memory();

    /// <summary>GPU busy, 0..100, or null when it can't be read.</summary>
    double? GpuUtilisation();

    /// <summary>Bytes read from and written to disk since boot.</summary>
    (ulong Read, ulong Written) DiskBytes();

    /// <summary>Bytes received and sent over every interface but loopback since boot.</summary>
    (ulong In, ulong Out) NetworkBytes();

    /// <summary>
    /// The drives a person thinks of as drives, with their space: each head reads every mount the system
    /// reports and passes them through its filter in <see cref="Services.DriveFilter"/>. It can be slow (a
    /// network drive that has gone away), so it's called off the main thread and not every second.
    /// </summary>
    IReadOnlyList<VolumeReading> Volumes();

    /// <summary>When the computer last started, sleep included in the time since; null when it can't be read.</summary>
    DateTimeOffset? BootTime();
}

/// <summary>What kind of drive a volume is, for its icon and its order in the list.</summary>
public enum VolumeKind
{
    /// <summary>The startup disk, or another disk inside the computer.</summary>
    Internal,

    /// <summary>A USB disk, an SD card, a disk image: something plugged in or mounted that can be ejected.</summary>
    External,

    /// <summary>A share on another computer.</summary>
    Network,

    /// <summary>Anything else the system reports, such as a CD or a RAM disk. Left out of the list.</summary>
    Other
}

/// <summary>One mounted volume as the platform reports it, before or after the head's filter.</summary>
/// <param name="Mount">Where it's mounted: "/", "/Volumes/Backup", "C:\".</param>
/// <param name="Name">What the system calls it: its label, or the mount when it has none.</param>
/// <param name="Format">The file system: "apfs", "ext4", "NTFS", "squashfs".</param>
/// <param name="Device">What's mounted: "/dev/sda2", "server:/export". Empty where the platform doesn't say.</param>
/// <param name="Browsable">
/// The system shows it to people. macOS marks its own internal volumes (VM, Preboot, Recovery) as not
/// browsable; elsewhere it's always true.
/// </param>
/// <param name="Ready">It has media in it and can be read. A card reader with no card isn't ready.</param>
/// <param name="Total">Its size in bytes.</param>
/// <param name="Available">
/// Bytes free for the user's files. On macOS's startup disk this counts space the system frees on demand
/// (purgeable), as Finder's "Available" does.
/// </param>
public sealed record VolumeReading(
    string Mount,
    string Name,
    string Format,
    string Device,
    VolumeKind Kind,
    bool Browsable,
    bool Ready,
    ulong Total,
    ulong Available
)
{
    /// <summary>Bytes in use: everything that isn't available.</summary>
    public ulong Used => this.Total > this.Available ? this.Total - this.Available : 0;

    /// <summary>The share of it in use, 0..1.</summary>
    public double UsedFraction => this.Total == 0 ? 0 : (double)this.Used / this.Total;
}

/// <summary>One process's running totals, as the platform reads them. The service turns them into rates.</summary>
/// <param name="Started">When it started, in any unit, so a pid handed out again reads as a new process.</param>
/// <param name="Memory">Its footprint in bytes, the way the platform's own monitor counts it.</param>
public readonly record struct ProcessReading(int Pid, ulong Started, string Name, TimeSpan CpuTime, ulong Memory, ulong DiskRead, ulong DiskWritten);

/// <summary>The user's own processes behind the Processes tab: the ones it can read, and so force quit.</summary>
public interface IProcessCounters
{
    IReadOnlyList<ProcessReading> Processes();

    /// <summary>Whether <see cref="NetworkBytes"/> reports anything. Without it the tab leaves the column out.</summary>
    bool HasNetwork { get; }

    /// <summary>Bytes received and sent by pid, for processes with sockets open.</summary>
    IReadOnlyDictionary<int, (ulong In, ulong Out)> NetworkBytes();
}

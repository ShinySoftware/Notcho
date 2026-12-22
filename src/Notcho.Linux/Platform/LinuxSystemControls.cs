using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Shiny;
using Notcho.Platform;
using Notcho.Services;
using Tmds.DBus.Protocol;

namespace Notcho.Linux;

/// <summary>
/// The default sink through <c>pactl</c>, which PulseAudio and PipeWire (pipewire-pulse) both answer,
/// and <c>pactl subscribe</c> for word of changes.
/// </summary>
/// <remarks>
/// Every pactl call is a process, so none is made on the main thread once the sink is observed: the subscriber's
/// thread reads the volume and mute after each change and keeps them, and the getters hand back what it kept. A set
/// is taken at once and written by a worker that only ever writes the newest value, so a dragged slider doesn't
/// queue up a process for every step.
/// </remarks>
[Singleton]
sealed partial class LinuxAudioControl : IAudioControl, IDisposable
{
    const string Sink = "@DEFAULT_SINK@";

    readonly object gate = new();
    /// <summary>The running <c>pactl subscribe</c>, killed when the app goes so it doesn't outlive it.</summary>
    Process? subscriber;
    bool subscribed;
    volatile bool disposed;
    bool observing;
    float? volume;
    bool muted;
    float? pendingVolume;
    bool? pendingMute;
    bool writing;

    public float? Volume
    {
        get
        {
            lock (this.gate)
            {
                if (this.observing)
                    return this.volume;
            }
            return ReadVolume();
        }
    }

    public bool IsMuted
    {
        get
        {
            lock (this.gate)
            {
                if (this.observing)
                    return this.muted;
            }
            return ReadMuted();
        }
    }

    public void SetVolume(float value)
    {
        var level = Math.Clamp(value, 0f, 1f);
        lock (this.gate)
        {
            this.volume = level;
            this.pendingVolume = level;
            // Turned up after a mute asked for a moment ago: the volume unmutes, as it would had the mute gone first.
            if (level > 0 && this.pendingMute == true)
                this.pendingMute = false;
            if (level > 0)
                this.muted = false;
        }
        this.Write();
    }

    public void SetMuted(bool muted)
    {
        lock (this.gate)
        {
            this.muted = muted;
            this.pendingMute = muted;
        }
        this.Write();
    }

    /// <summary>Writes what's been set, only the newest of each, on the pool; one worker at a time.</summary>
    void Write()
    {
        lock (this.gate)
        {
            if (this.writing)
                return;
            this.writing = true;
        }

        _ = Task.Run(() =>
        {
            while (true)
            {
                float? level;
                bool? mute;
                lock (this.gate)
                {
                    level = this.pendingVolume;
                    mute = this.pendingMute;
                    this.pendingVolume = null;
                    this.pendingMute = null;
                    if (level == null && mute == null)
                    {
                        this.writing = false;
                        return;
                    }
                }

                if (level is { } l)
                {
                    var percent = (int)Math.Round(l * 100);
                    Command.Read("pactl", "set-sink-volume", Sink, $"{percent}%");
                    if (percent > 0 && mute == null && ReadMuted())
                        Command.Read("pactl", "set-sink-mute", Sink, "0");
                }
                if (mute is { } m)
                    Command.Read("pactl", "set-sink-mute", Sink, m ? "1" : "0");
            }
        });
    }

    /// <summary>The first channel's percentage; PulseAudio allows over 100%, which reads as full.</summary>
    static float? ReadVolume()
        => Command.Read("pactl", "get-sink-volume", Sink) is { } output && Percent().Match(output) is { Success: true } m
            ? Math.Clamp(Int32.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) / 100f, 0f, 1f)
            : null;

    static bool ReadMuted() => Command.Read("pactl", "get-sink-mute", Sink)?.Contains("yes", StringComparison.Ordinal) == true;

    /// <summary>Reads the sink on this thread and keeps it. True when either value moved.</summary>
    bool Remember()
    {
        var level = ReadVolume();
        var mute = ReadMuted();
        lock (this.gate)
        {
            var moved = !this.observing || level != this.volume || mute != this.muted;
            this.volume = level;
            this.muted = mute;
            this.observing = true;
            return moved;
        }
    }

    /// <summary>
    /// A long-running <c>pactl subscribe</c>, read on a thread of its own. Only sink and server events
    /// count: the server's is the default sink changing (headphones in), and sink-input events - every
    /// app's own stream - would fire constantly. Restarted if the sound server restarts.
    /// </summary>
    public void Observe(Action onChange)
    {
        lock (this.gate)
        {
            // Once is enough: a second would be a second pactl, and every change told twice.
            if (this.subscribed || this.disposed)
                return;
            this.subscribed = true;
        }
        // Disposal isn't certain at exit, so the process is also killed when the runtime shuts down.
        AppDomain.CurrentDomain.ProcessExit += (_, _) => this.Dispose();

        var thread = new Thread(() =>
        {
            while (!this.disposed)
            {
                try
                {
                    using var process = Process.Start(Command.Info("pactl", true, "subscribe"));
                    if (process == null)
                        return;
                    lock (this.gate)
                    {
                        this.subscriber = process;
                        // Disposed while it started: killed here, as Dispose had nothing to kill yet.
                        if (this.disposed)
                            Kill(process);
                    }

                    // Read once the subscriber is listening, so a change made in between isn't missed.
                    if (this.Remember())
                        onChange();
                    while (process.StandardOutput.ReadLine() is { } line)
                    {
                        if ((line.Contains(" on sink #", StringComparison.Ordinal) || line.Contains(" on server", StringComparison.Ordinal)) && this.Remember())
                            onChange();
                    }
                }
                catch
                {
                    // No pactl: nothing to observe, and nothing to show anyway.
                    lock (this.gate)
                        this.observing = false;
                    return;
                }
                // The sound server went away: read straight from pactl until the subscriber is back.
                lock (this.gate)
                {
                    this.observing = false;
                    this.subscriber = null;
                }
                if (!this.disposed)
                    Thread.Sleep(5000);
            }
        })
        {
            IsBackground = true,
            Name = "pactl subscribe"
        };
        thread.Start();
    }

    public void Dispose()
    {
        Process? process;
        lock (this.gate)
        {
            if (this.disposed)
                return;
            this.disposed = true;
            process = this.subscriber;
        }
        if (process != null)
            Kill(process);
    }

    static void Kill(Process process)
    {
        try
        {
            process.Kill();
        }
        catch
        {
            // Already gone.
        }
    }

    [GeneratedRegex(@"(\d+)%")]
    private static partial Regex Percent();
}

/// <summary>
/// The panel's backlight from <c>/sys/class/backlight</c>, set through logind - which lets the session's
/// own user change it without root or a udev rule. Not observable, so Core polls.
/// </summary>
[Singleton]
sealed class LinuxBrightnessControl : IBrightnessControl
{
    const string Root = "/sys/class/backlight";

    readonly string? device = FindDevice();

    public float? Brightness
    {
        get
        {
            if (this.device == null)
                return null;

            var value = ReadNumber(Path.Combine(Root, this.device, "brightness"));
            var max = ReadNumber(Path.Combine(Root, this.device, "max_brightness"));
            return value is { } v && max is > 0 and var m ? Math.Clamp((float)v / m, 0f, 1f) : null;
        }
    }

    public void SetBrightness(float value)
    {
        if (this.device == null || ReadNumber(Path.Combine(Root, this.device, "max_brightness")) is not { } max || max <= 0)
            return;

        // Never quite to 0: on most panels that is the backlight off, not dim.
        var raw = (uint)Math.Max(1, Math.Round(Math.Clamp(value, 0f, 1f) * max));
        try
        {
            var connection = DBusConnection.System;
            // Disposed to hand its pooled buffer back; the message made from it has its own.
            using var writer = connection.GetMessageWriter();
            writer.WriteMethodCallHeader(
                destination: "org.freedesktop.login1",
                path: "/org/freedesktop/login1/session/auto",
                @interface: "org.freedesktop.login1.Session",
                member: "SetBrightness",
                signature: "ssu"
            );
            writer.WriteString("backlight");
            writer.WriteString(this.device);
            writer.WriteUInt32(raw);

            // Waited on (briefly), so the reading that follows a set is the new value. The connection
            // completes on its own threads, so this can't deadlock the main loop.
            connection.CallMethodAsync(writer.CreateMessage()).Wait(TimeSpan.FromMilliseconds(500));
        }
        catch
        {
            // No logind (or not a local session): the slider just doesn't move the panel.
        }
    }

    public bool Observe(Action onChange) => false;

    /// <summary>The kernel's own preference: firmware, then platform, then a raw driver interface.</summary>
    static string? FindDevice()
    {
        try
        {
            return Directory.Exists(Root)
                ? Directory.GetDirectories(Root)
                    .Select(Path.GetFileName)
                    .OfType<string>()
                    .OrderBy(d => ReadText(Path.Combine(Root, d, "type")) switch
                    {
                        "firmware" => 0,
                        "platform" => 1,
                        _ => 2
                    })
                    .FirstOrDefault()
                : null;
        }
        catch
        {
            return null;
        }
    }

    static long? ReadNumber(string path)
        => Int64.TryParse(ReadText(path), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;

    static string? ReadText(string path)
    {
        try
        {
            return File.ReadAllText(path).Trim();
        }
        catch
        {
            return null;
        }
    }
}

/// <summary>The kernel's own counters under <c>/proc</c> and <c>/sys</c>.</summary>
[Singleton]
sealed class LinuxSystemCounters : ISystemCounters
{
    /// <summary>The <c>cpu</c> line of /proc/stat, in jiffies: busy is everything but idle and iowait.</summary>
    public (ulong Busy, ulong Total) CpuTicks()
    {
        var line = ReadLines("/proc/stat").FirstOrDefault(l => l.StartsWith("cpu ", StringComparison.Ordinal));
        if (line == null)
            return (0, 0);

        var fields = Numbers(line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1));
        // user nice system idle iowait irq softirq steal - guest time is already inside user and nice.
        var total = fields.Take(8).Aggregate(0UL, (a, b) => a + b);
        var idle = fields.ElementAtOrDefault(3) + fields.ElementAtOrDefault(4);
        return (total - idle, total);
    }

    /// <summary>In use is what isn't available: MemAvailable counts reclaimable cache as free, as the system monitor does.</summary>
    public (ulong Used, ulong Total) Memory()
    {
        ulong total = 0, available = 0;
        foreach (var line in ReadLines("/proc/meminfo"))
        {
            if (line.StartsWith("MemTotal:", StringComparison.Ordinal))
                total = Kilobytes(line);
            else if (line.StartsWith("MemAvailable:", StringComparison.Ordinal))
                available = Kilobytes(line);
        }
        return (total > available ? total - available : 0, total);
    }

    /// <summary>AMD (and some Intel Xe) drivers publish a busy percentage; NVIDIA's proprietary driver doesn't.</summary>
    public double? GpuUtilisation()
    {
        try
        {
            foreach (var card in Directory.GetDirectories("/sys/class/drm", "card*"))
            {
                var path = Path.Combine(card, "device", "gpu_busy_percent");
                if (File.Exists(path) && Double.TryParse(File.ReadAllText(path).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var busy))
                    return busy;
            }
        }
        catch
        {
            // No DRM sysfs: no reading.
        }
        return null;
    }

    /// <summary>
    /// Sectors read and written on whole disks, from /proc/diskstats. Partitions would count twice, and
    /// loop, RAM, compressed-swap and device-mapper devices are views onto disks already counted.
    /// </summary>
    public (ulong Read, ulong Written) DiskBytes()
    {
        ulong read = 0, written = 0;
        foreach (var line in ReadLines("/proc/diskstats"))
        {
            var fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 10 || !IsWholeDisk(fields[2]))
                continue;

            // Sectors are always 512 bytes here, whatever the device's own sector size.
            read += Number(fields[5]) * 512;
            written += Number(fields[9]) * 512;
        }
        return (read, written);
    }

    /// <summary>Every interface but loopback, from /proc/net/dev.</summary>
    public (ulong In, ulong Out) NetworkBytes()
    {
        ulong received = 0, sent = 0;
        foreach (var line in ReadLines("/proc/net/dev").Skip(2))
        {
            var colon = line.IndexOf(':');
            if (colon < 0 || line[..colon].Trim() == "lo")
                continue;

            var fields = line[(colon + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 9)
                continue;
            received += Number(fields[0]);
            sent += Number(fields[8]);
        }
        return (received, sent);
    }

    /// <summary>
    /// The mounts in /proc/self/mounts that could be drives (see <see cref="DriveFilter.IsLinuxCandidate"/>),
    /// with their space from statvfs through DriveInfo, and their names from /dev/disk/by-label. Kernel and
    /// memory file systems are passed over before their space is asked for.
    /// </summary>
    public IReadOnlyList<VolumeReading> Volumes()
    {
        var mounts = DriveFilter.ParseLinuxMounts(ReadText("/proc/self/mounts"))
            .Where(m => DriveFilter.IsLinuxCandidate(m.Device, m.Mount, m.Format))
            .ToList();
        var labels = DiskLabels();
        return DriveFilter.Linux(mounts.Select(m => ReadMount(m.Device, m.Mount, m.Format, labels)));
    }

    static readonly LinuxSystemCountersLocalized L = new(Strings.For<LinuxSystemCounters>());

    static VolumeReading ReadMount(string device, string mount, string format, IReadOnlyDictionary<string, string> labels)
    {
        var kind = DriveFilter.LinuxKind(mount, format);
        var name = labels.GetValueOrDefault(Canonical(device)) ?? (mount == "/" ? L.System : Path.GetFileName(mount));
        try
        {
            var drive = new DriveInfo(mount);
            return new VolumeReading(mount, name, format, device, kind, true, true, (ulong)drive.TotalSize, (ulong)drive.AvailableFreeSpace);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return new VolumeReading(mount, name, format, device, kind, true, false, 0, 0);
        }
    }

    /// <summary>Each labelled disk's label, by its device node with links followed ("/dev/nvme0n1p2").</summary>
    static Dictionary<string, string> DiskLabels()
    {
        var labels = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            foreach (var link in Directory.EnumerateFiles("/dev/disk/by-label"))
                labels.TryAdd(Canonical(link), Label(Path.GetFileName(link)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // No labels (a container, a minimal system): the drives are named by their mounts.
        }
        return labels;
    }

    /// <summary>udev writes a label's spaces and slashes as "\x20" and "\x2f" in the link's name.</summary>
    static string Label(string name)
    {
        try
        {
            return Regex.Unescape(name);
        }
        catch (ArgumentException)
        {
            return name;
        }
    }

    /// <summary>A device path with its links followed: /dev/mapper/root and /dev/disk/by-label/x both lead to /dev/dm-0.</summary>
    static string Canonical(string path)
    {
        try
        {
            return File.ResolveLinkTarget(path, returnFinalTarget: true)?.FullName ?? path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return path;
        }
    }

    static string ReadText(string path)
    {
        try
        {
            return File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    static bool IsWholeDisk(string name)
        => Directory.Exists(Path.Combine("/sys/block", name)) &&
           !name.StartsWith("loop", StringComparison.Ordinal) &&
           !name.StartsWith("ram", StringComparison.Ordinal) &&
           !name.StartsWith("zram", StringComparison.Ordinal) &&
           !name.StartsWith("dm-", StringComparison.Ordinal) &&
           !name.StartsWith("sr", StringComparison.Ordinal);

    static ulong Kilobytes(string line)
        => Number(line.Split(' ', StringSplitOptions.RemoveEmptyEntries).ElementAtOrDefault(1) ?? "0") * 1024;

    static List<ulong> Numbers(IEnumerable<string> fields) => fields.Select(Number).ToList();

    static ulong Number(string text) => UInt64.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;

    /// <summary>When it started: the <c>btime</c> line of /proc/stat, in seconds since 1970.</summary>
    public DateTimeOffset? BootTime()
    {
        var line = ReadLines("/proc/stat").FirstOrDefault(l => l.StartsWith("btime ", StringComparison.Ordinal));
        return line != null && Int64.TryParse(line[6..].Trim(), out var seconds) && seconds > 0 ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null;
    }

    static IEnumerable<string> ReadLines(string path)
    {
        try
        {
            return File.ReadAllLines(path);
        }
        catch
        {
            return [];
        }
    }
}

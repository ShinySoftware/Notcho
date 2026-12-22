using System.ComponentModel;
using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Shiny;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Windows;

/// <summary>
/// GetSystemTimes and GlobalMemoryStatusEx, the disks' own running byte totals (IOCTL_DISK_PERFORMANCE),
/// the network interfaces' statistics, and the "GPU Engine" counters for the GPU.
/// </summary>
[Singleton]
sealed partial class WindowsSystemCounters : ISystemCounters
{
    const uint IoctlDiskPerformance = 0x00070020;
    const int MaxDisks = 16;

    /// <summary>
    /// The 3D engines' last samples, by instance, to work out each one's share of the time since. Only touched by the
    /// reading in progress, of which there's one at a time.
    /// </summary>
    readonly Dictionary<string, CounterSample> gpuSamples = new(StringComparer.OrdinalIgnoreCase);
    readonly Lock gpuGate = new();
    Task? gpuReading;
    double gpuLast;
    volatile bool gpuUnavailable;

    public (ulong Busy, ulong Total) CpuTicks()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user))
            return (0, 0);

        // Kernel time includes idle time.
        var total = kernel + user;
        return (total - idle, total);
    }

    public (ulong Used, ulong Total) Memory()
    {
        var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        return GlobalMemoryStatusEx(ref status) ? (status.TotalPhys - status.AvailPhys, status.TotalPhys) : (0, 0);
    }

    /// <summary>
    /// Every process's 3D engines added up (capped at 100), as Task Manager shows it. Read off the main thread, as the
    /// category is hundreds of instances: what's handed back is the last finished reading, a tick behind, and 0 until
    /// the first. An engine's first sample has nothing to measure against, so counts as 0, which only matters for a
    /// process that just started.
    /// </summary>
    public double? GpuUtilisation()
    {
        if (this.gpuUnavailable)
            return null;

        lock (this.gpuGate)
        {
            if (this.gpuReading is not { IsCompleted: false })
                this.gpuReading = Task.Run(this.ReadGpu);
            return this.gpuLast;
        }
    }

    /// <summary>
    /// The whole "GPU Engine" category read once (rather than a PerformanceCounter per engine, each of which reads it
    /// all again), and each 3D engine's "Utilization Percentage" worked out from its raw samples.
    /// </summary>
    void ReadGpu()
    {
        try
        {
            var category = new PerformanceCounterCategory("GPU Engine");
            var engines = category.ReadCategory()["Utilization Percentage"]?.Values.Cast<InstanceData>()
                .Where(i => i.InstanceName.EndsWith("engtype_3D", StringComparison.OrdinalIgnoreCase))
                .ToList() ?? [];

            double total = 0;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var engine in engines.Where(e => seen.Add(e.InstanceName)))
            {
                var sample = engine.Sample;
                if (this.gpuSamples.TryGetValue(engine.InstanceName, out var last))
                    total += CounterSample.Calculate(last, sample);
                this.gpuSamples[engine.InstanceName] = sample;
            }
            // Engines of processes that have ended.
            foreach (var gone in this.gpuSamples.Keys.Where(k => !seen.Contains(k)).ToList())
                this.gpuSamples.Remove(gone);

            lock (this.gpuGate)
                this.gpuLast = Math.Clamp(total, 0, 100);
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException or Win32Exception)
        {
            // No GPU counters (an old driver, a VM): stop asking.
            this.gpuUnavailable = true;
        }
    }

    /// <summary>Every physical disk's running totals. Opening a disk with no access rights needs no elevation.</summary>
    public (ulong Read, ulong Written) DiskBytes()
    {
        ulong read = 0, written = 0;
        for (var i = 0; i < MaxDisks; i++)
        {
            using var disk = CreateFile($@"\\.\PhysicalDrive{i}", 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (disk.IsInvalid)
                continue;

            if (DeviceIoControl(disk, IoctlDiskPerformance, IntPtr.Zero, 0, out var performance, (uint)Marshal.SizeOf<DiskPerformance>(), out _, IntPtr.Zero))
            {
                read += (ulong)performance.BytesRead;
                written += (ulong)performance.BytesWritten;
            }
        }
        return (read, written);
    }

    public (ulong In, ulong Out) NetworkBytes()
    {
        ulong received = 0, sent = 0;
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback || nic.OperationalStatus != OperationalStatus.Up)
                continue;

            try
            {
                var stats = nic.GetIPStatistics();
                received += (ulong)stats.BytesReceived;
                sent += (ulong)stats.BytesSent;
            }
            catch (NetworkInformationException) { }
        }
        return (received, sent);
    }

    /// <summary>
    /// Every drive letter through DriveInfo, as Explorer's This PC lists them. Available is the space free
    /// to this user, which a disk quota can make less than the drive's free space.
    /// </summary>
    /// <summary>When Windows started: now less <c>GetTickCount64</c>, which counts sleep and hibernation, as Task Manager's Up time does.</summary>
    public DateTimeOffset? BootTime() => DateTimeOffset.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64);

    public IReadOnlyList<VolumeReading> Volumes()
        => DriveFilter.Windows(DriveInfo.GetDrives().Select(ReadDrive));

    static readonly WindowsSystemCountersLocalized L = new(Strings.For<WindowsSystemCounters>());

    static VolumeReading ReadDrive(DriveInfo drive)
    {
        var kind = drive.DriveType switch
        {
            DriveType.Fixed => VolumeKind.Internal,
            DriveType.Removable => VolumeKind.External,
            DriveType.Network => VolumeKind.Network,
            _ => VolumeKind.Other
        };
        var letter = drive.Name.TrimEnd('\\');
        try
        {
            // Asking a drive with no media (an empty card reader) for anything but its type and readiness throws.
            if (!drive.IsReady)
                return new VolumeReading(drive.Name, letter, "", "", kind, true, false, 0, 0);

            var label = String.IsNullOrWhiteSpace(drive.VolumeLabel) ? kind == VolumeKind.External ? L.UsbDrive : L.LocalDisk : drive.VolumeLabel;
            return new VolumeReading(drive.Name, $"{label} ({letter})", drive.DriveFormat, drive.Name, kind, true, true, (ulong)drive.TotalSize, (ulong)drive.AvailableFreeSpace);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new VolumeReading(drive.Name, letter, "", "", kind, true, false, 0, 0);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DiskPerformance
    {
        public long BytesRead;
        public long BytesWritten;
        public long ReadTime;
        public long WriteTime;
        public long IdleTime;
        public uint ReadCount;
        public uint WriteCount;
        public uint QueueDepth;
        public uint SplitCount;
        public long QueryTime;
        public uint StorageDeviceNumber;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 8)]
        public string StorageManagerName;
    }

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx status);

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool DeviceIoControl(SafeFileHandle device, uint code, IntPtr input, uint inputSize, out DiskPerformance output, uint outputSize, out uint returned, IntPtr overlapped);
}

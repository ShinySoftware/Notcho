using System.Management;
using System.Runtime.InteropServices;
using Shiny;
using Notcho.Platform;

namespace Notcho.Windows;

/// <summary>
/// Every monitor's resolution through <c>EnumDisplaySettingsEx</c> and <c>ChangeDisplaySettingsEx</c>, and
/// brightness and contrast over DDC/CI through the Monitor Configuration API in Dxva2. A laptop's own
/// panel has no DDC/CI; its brightness is the WMI control (see <see cref="WindowsBrightnessControl"/>), and it
/// is told apart by matching its device path to the WMI instance's.
/// </summary>
/// <remarks>
/// DDC/CI uses the low-level VCP calls (<c>GetVCPFeatureAndVCPFeatureReply</c>, <c>SetVCPFeature</c>) rather
/// than <c>GetMonitorBrightness</c> and friends: those first fetch and parse the monitor's capabilities
/// string, which takes seconds and is malformed on plenty of monitors that answer VCP requests fine.
/// A resolution is tried without saving it (it lasts until it's changed or the session ends) and kept by
/// writing it to the registry without setting it again, so keeping it doesn't flicker the screen.
/// </remarks>
[Singleton]
sealed unsafe partial class WindowsDisplayControls : IDisplayControls, IDisposable
{
    const uint MonitorInfoPrimary = 1;
    const uint GetDeviceInterfaceName = 1;
    const int CurrentSettings = -1;
    const uint FieldBitsPerPel = 0x00040000;
    const uint FieldPelsWidth = 0x00080000;
    const uint FieldPelsHeight = 0x00100000;
    const uint FieldDisplayFrequency = 0x00400000;
    const uint UpdateRegistry = 0x00000001;
    const uint NoReset = 0x10000000;
    const byte BrightnessCode = 0x10;
    const byte ContrastCode = 0x12;

    [StructLayout(LayoutKind.Sequential)]
    struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MonitorInfoEx
    {
        public uint Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
        public fixed char Device[32];
    }

    [StructLayout(LayoutKind.Sequential)]
    struct DisplayDevice
    {
        public uint Size;
        public fixed char DeviceName[32];
        public fixed char DeviceString[128];
        public uint StateFlags;
        public fixed char DeviceId[128];
        public fixed char DeviceKey[128];
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct PhysicalMonitor
    {
        public IntPtr Handle;
        public fixed char Description[128];
    }

    /// <summary>DEVMODEW, with the display half of its unions.</summary>
    [StructLayout(LayoutKind.Sequential)]
    struct DevMode
    {
        public fixed char DeviceName[32];
        public ushort SpecVersion;
        public ushort DriverVersion;
        public ushort Size;
        public ushort DriverExtra;
        public uint Fields;
        public int PositionX;
        public int PositionY;
        public uint DisplayOrientation;
        public uint DisplayFixedOutput;
        public short Color;
        public short Duplex;
        public short YResolution;
        public short TTOption;
        public short Collate;
        public fixed char FormName[32];
        public ushort LogPixels;
        public uint BitsPerPel;
        public uint PelsWidth;
        public uint PelsHeight;
        public uint DisplayFlags;
        public uint DisplayFrequency;
        public uint IcmMethod;
        public uint IcmIntent;
        public uint MediaType;
        public uint DitherType;
        public uint Reserved1;
        public uint Reserved2;
        public uint PanningWidth;
        public uint PanningHeight;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, delegate* unmanaged<IntPtr, IntPtr, IntPtr, IntPtr, int> callback, IntPtr data);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMonitorInfo(IntPtr monitor, ref MonitorInfoEx info);

    [LibraryImport("user32.dll", EntryPoint = "EnumDisplayDevicesW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumDisplayDevices(string? device, uint index, ref DisplayDevice displayDevice, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "EnumDisplaySettingsExW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumDisplaySettingsEx(string device, int modeNumber, ref DevMode mode, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "ChangeDisplaySettingsExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int ChangeDisplaySettingsEx(string device, ref DevMode mode, IntPtr hwnd, uint flags, IntPtr param);

    [LibraryImport("dxva2.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr monitor, out uint count);

    [LibraryImport("dxva2.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetPhysicalMonitorsFromHMONITOR(IntPtr monitor, uint count, PhysicalMonitor* monitors);

    [LibraryImport("dxva2.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyPhysicalMonitor(IntPtr monitor);

    [LibraryImport("dxva2.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetVCPFeatureAndVCPFeatureReply(IntPtr monitor, byte code, out uint type, out uint current, out uint maximum);

    [LibraryImport("dxva2.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetVCPFeature(IntPtr monitor, byte code, uint value);

    /// <summary>How a monitor found by the last <see cref="GetMonitors"/> is reached, by device name.</summary>
    sealed record Reach(IntPtr Physical, uint BrightnessMax, uint ContrastMax);

    readonly object sync = new();
    readonly Dictionary<string, Reach> reach = new();
    readonly List<IntPtr> physical = [];
    readonly WindowsDisplayControlsLocalized l;

    public WindowsDisplayControls(Notcho.Windows.WindowsDisplayControlsLocalized l) => this.l = l;

    public IReadOnlyList<MonitorInfo> GetMonitors()
    {
        lock (this.sync)
        {
            this.ReleasePhysical();
            this.reach.Clear();
            var panels = WmiPanels();
            return Monitors()
                .Select(m => this.Describe(m, panels))
                .OrderByDescending(m => m.IsPrimary)
                .ToList();
        }
    }

    MonitorInfo Describe((IntPtr Handle, string Device, bool Primary) monitor, IReadOnlyList<string> panels)
    {
        var modes = Modes(monitor.Device);
        var resolutionNote = modes.Count > 1 ? null : this.l.OneResolution;
        var interfaceName = InterfaceName(monitor.Device);
        var name = DeviceString(monitor.Device) ?? monitor.Device;

        // One of the virtual display driver's outputs: no panel to brighten, and its size is the Display tab's to change.
        if (WindowsVirtualDisplays.IsVirtual(monitor.Device))
        {
            this.reach[monitor.Device] = new Reach(IntPtr.Zero, 0, 0);
            return new MonitorInfo(monitor.Device, name, false, monitor.Primary, BrightnessVia.None, false, null, null,
                null, null, modes, resolutionNote, IsVirtual: true);
        }

        // The laptop's panel: WMI knows it by the same hardware and instance ids as its device path.
        var builtIn = interfaceName != null && panels.Any(p => SameDevice(interfaceName, p));
        if (builtIn)
        {
            this.reach[monitor.Device] = new Reach(IntPtr.Zero, 0, 0);
            return new MonitorInfo(monitor.Device, name, true, monitor.Primary, BrightnessVia.System, false, null, null,
                null, this.l.BuiltInNoContrast, modes, resolutionNote);
        }

        var handle = this.OpenPhysical(monitor.Handle);
        var brightness = handle == IntPtr.Zero ? null : Read(handle, BrightnessCode);
        var contrast = handle == IntPtr.Zero ? null : Read(handle, ContrastCode);
        this.reach[monitor.Device] = new Reach(handle, brightness?.Max ?? 0, contrast?.Max ?? 0);
        var silent = handle == IntPtr.Zero ? this.l.Unreachable : this.l.Silent;
        return new MonitorInfo(monitor.Device, name, false, monitor.Primary,
            brightness != null ? BrightnessVia.Monitor : BrightnessVia.None, contrast != null,
            brightness is { } b ? (float)b.Current / b.Max : null,
            contrast is { } c ? (float)c.Current / c.Max : null,
            brightness != null ? null : silent, contrast != null ? null : silent,
            modes, resolutionNote);
    }

    public bool SetBrightness(string id, float value)
    {
        lock (this.sync)
        {
            return this.reach.TryGetValue(id, out var target) && target.Physical != IntPtr.Zero && target.BrightnessMax > 0 &&
                SetVCPFeature(target.Physical, BrightnessCode, (uint)Math.Round(Math.Clamp(value, 0f, 1f) * target.BrightnessMax));
        }
    }

    public bool SetContrast(string id, float value)
    {
        lock (this.sync)
        {
            return this.reach.TryGetValue(id, out var target) && target.Physical != IntPtr.Zero && target.ContrastMax > 0 &&
                SetVCPFeature(target.Physical, ContrastCode, (uint)Math.Round(Math.Clamp(value, 0f, 1f) * target.ContrastMax));
        }
    }

    /// <summary>
    /// Finds the monitor's own mode of that size and rate (at the current colour depth where it has one) and
    /// sets it without saving; keeping it writes it to the registry without setting it again.
    /// </summary>
    public bool SetMode(string id, DisplayMode mode, bool keep)
    {
        var current = new DevMode { Size = (ushort)sizeof(DevMode) };
        var depth = EnumDisplaySettingsEx(id, CurrentSettings, ref current, 0) ? current.BitsPerPel : 32;
        var target = AllModes(id)
            .Where(m => m.PelsWidth == mode.PixelWidth && m.PelsHeight == mode.PixelHeight && Math.Abs(m.DisplayFrequency - mode.RefreshRate) < 0.5)
            .OrderByDescending(m => m.BitsPerPel == depth)
            .ThenByDescending(m => m.BitsPerPel)
            .Cast<DevMode?>()
            .FirstOrDefault();
        if (target is not { } chosen)
            return false;

        chosen.Fields = FieldPelsWidth | FieldPelsHeight | FieldDisplayFrequency | FieldBitsPerPel;
        return ChangeDisplaySettingsEx(id, ref chosen, IntPtr.Zero, keep ? UpdateRegistry | NoReset : 0, IntPtr.Zero) == 0;
    }

    // ---------------------------------------------------------------------------------------------
    // Monitors
    // ---------------------------------------------------------------------------------------------

    static List<(IntPtr Handle, string Device, bool Primary)> Monitors()
    {
        var handles = new List<IntPtr>();
        var pin = GCHandle.Alloc(handles);
        try
        {
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, &OnMonitor, GCHandle.ToIntPtr(pin));
        }
        finally
        {
            pin.Free();
        }

        return handles
            .Select(h => (Handle: h, Info: Info(h)))
            .Where(m => m.Info != null)
            .Select(m => (m.Handle, m.Info!.Value.Device, m.Info.Value.Primary))
            .ToList();
    }

    [UnmanagedCallersOnly]
    static int OnMonitor(IntPtr monitor, IntPtr hdc, IntPtr rect, IntPtr data)
    {
        if (GCHandle.FromIntPtr(data).Target is List<IntPtr> handles)
            handles.Add(monitor);
        return 1;
    }

    static (string Device, bool Primary)? Info(IntPtr monitor)
    {
        var info = new MonitorInfoEx { Size = (uint)sizeof(MonitorInfoEx) };
        if (!GetMonitorInfo(monitor, ref info))
            return null;
        return (new string(info.Device), (info.Flags & MonitorInfoPrimary) != 0);
    }

    /// <summary>The monitor attached to an adapter output, as a device interface path: <c>\\?\DISPLAY#BOE0812#4&amp;…&amp;UID…#{…}</c>.</summary>
    static string? InterfaceName(string device)
    {
        var display = new DisplayDevice { Size = (uint)sizeof(DisplayDevice) };
        return EnumDisplayDevices(device, 0, ref display, GetDeviceInterfaceName) ? new string(display.DeviceId) : null;
    }

    /// <summary>The monitor's own name as Windows lists it, which is often just "Generic PnP Monitor".</summary>
    static string? DeviceString(string device)
    {
        var display = new DisplayDevice { Size = (uint)sizeof(DisplayDevice) };
        var name = EnumDisplayDevices(device, 0, ref display, 0) ? new string(display.DeviceString) : null;
        return String.IsNullOrWhiteSpace(name) ? null : name;
    }

    /// <summary>The WMI instances that report a panel brightness: <c>DISPLAY\BOE0812\4&amp;…&amp;UID…_0</c>.</summary>
    static IReadOnlyList<string> WmiPanels()
    {
        var panels = new List<string>();
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\WMI", "SELECT InstanceName FROM WmiMonitorBrightness WHERE Active=True");
            // The collection is a COM enumerator of its own, let go of with its objects.
            using var results = searcher.Get();
            foreach (var monitor in results)
            {
                using (monitor)
                    panels.Add(monitor["InstanceName"]?.ToString() ?? "");
            }
        }
        catch (ManagementException) { }
        catch (UnauthorizedAccessException) { }
        return panels;
    }

    /// <summary>A device path and a WMI instance name are the same monitor: the same hardware id and instance.</summary>
    static bool SameDevice(string interfaceName, string wmiInstance)
    {
        var path = interfaceName.Split('#');
        var wmi = wmiInstance.Split('\\');
        return path.Length > 2 && wmi.Length > 2 &&
            String.Equals(path[1], wmi[1], StringComparison.OrdinalIgnoreCase) &&
            wmi[2].StartsWith(path[2], StringComparison.OrdinalIgnoreCase);
    }

    IntPtr OpenPhysical(IntPtr monitor)
    {
        try
        {
            if (!GetNumberOfPhysicalMonitorsFromHMONITOR(monitor, out var count) || count == 0)
                return IntPtr.Zero;

            var monitors = stackalloc PhysicalMonitor[(int)count];
            if (!GetPhysicalMonitorsFromHMONITOR(monitor, count, monitors))
                return IntPtr.Zero;

            // One HMONITOR is one physical monitor except when mirrored; the first speaks for it.
            for (var i = 0; i < count; i++)
                this.physical.Add(monitors[i].Handle);
            return monitors[0].Handle;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return IntPtr.Zero;
        }
    }

    static (uint Current, uint Max)? Read(IntPtr handle, byte code)
        => GetVCPFeatureAndVCPFeatureReply(handle, code, out _, out var current, out var max) && max > 0 ? (Math.Min(current, max), max) : null;

    void ReleasePhysical()
    {
        foreach (var handle in this.physical)
            DestroyPhysicalMonitor(handle);
        this.physical.Clear();
    }

    // ---------------------------------------------------------------------------------------------
    // Resolution
    // ---------------------------------------------------------------------------------------------

    static List<DevMode> AllModes(string device)
    {
        var modes = new List<DevMode>();
        var mode = new DevMode { Size = (ushort)sizeof(DevMode) };
        for (var i = 0; EnumDisplaySettingsEx(device, i, ref mode, 0); i++)
        {
            modes.Add(mode);
            mode = new DevMode { Size = (ushort)sizeof(DevMode) };
        }
        return modes;
    }

    /// <summary>
    /// Every size and rate, in pixels: Windows scales text separately, so there's no "looks like" here. The
    /// largest is taken as native, which is the monitor's preferred mode on all but a few.
    /// </summary>
    static List<DisplayMode> Modes(string device)
    {
        var current = new DevMode { Size = (ushort)sizeof(DevMode) };
        var hasCurrent = EnumDisplaySettingsEx(device, CurrentSettings, ref current, 0);
        var all = AllModes(device).Where(m => m.BitsPerPel >= 24 || m.BitsPerPel == current.BitsPerPel).ToList();
        var largest = all.OrderByDescending(m => (long)m.PelsWidth * m.PelsHeight).Select(m => (m.PelsWidth, m.PelsHeight)).FirstOrDefault();

        return all
            .Select(m => new DisplayMode(
                (int)m.PelsWidth,
                (int)m.PelsHeight,
                (int)m.PelsWidth,
                (int)m.PelsHeight,
                m.DisplayFrequency,
                hasCurrent && m.PelsWidth == current.PelsWidth && m.PelsHeight == current.PelsHeight && m.DisplayFrequency == current.DisplayFrequency,
                (m.PelsWidth, m.PelsHeight) == largest,
                false))
            .Distinct()
            .ToList();
    }

    public void Dispose()
    {
        lock (this.sync)
            this.ReleasePhysical();
    }
}

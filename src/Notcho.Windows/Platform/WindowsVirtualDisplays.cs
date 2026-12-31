using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Shiny;
using Notcho.Platform;

namespace Notcho.Windows;

/// <summary>
/// Virtual displays on Windows: outputs of the Virtual Display Driver (see <see cref="WindowsVirtualDisplayDriver"/>),
/// installed once from the Display tab, put on the desktop at a size and taken off it again through Windows' own
/// display settings (<c>ChangeDisplaySettingsEx</c>), as Settings ▸ Display's "Extend" and "Disconnect" do. A display's
/// serial is the driver output it's on (serial 1, the first), so its monitor id, <c>\\.\DISPLAYn</c>, is known before
/// it's read, and a crash's leftovers can be found again.
/// </summary>
/// <remarks>
/// The driver's outputs are always connected, so a display outlives Notcho, a crash included
/// (<see cref="OutlivesNotcho"/>): Windows keeps each output on the desktop or off it as it was last set. Resizing changes
/// that output's mode where it is, so its windows stay on it and no other display blinks. A display taken off the desktop
/// by someone else (Settings ▸ Display, the driver restarting) is reported through <see cref="Ended"/>.
/// </remarks>
[Singleton]
sealed partial class WindowsVirtualDisplays : IVirtualDisplays
{
    /// <summary>Windows 10 1903 brought the indirect display driver version the driver needs.</summary>
    const int FirstBuild = 18362;
    const uint AttachedToDesktop = 0x1;
    const int CurrentSettings = -1;
    const uint FieldPosition = 0x00000020;
    const uint FieldPelsWidth = 0x00080000;
    const uint FieldPelsHeight = 0x00100000;
    const uint FieldDisplayFrequency = 0x00400000;
    const uint UpdateRegistry = 0x00000001;
    const uint NoReset = 0x10000000;
    /// <summary>Windows tells everyone about a display change in a burst: looked at once it's settled.</summary>
    static readonly TimeSpan ChangeSettle = TimeSpan.FromSeconds(2);
    /// <summary>A new driver takes a moment to bring its outputs up after it's installed.</summary>
    static readonly TimeSpan DriverStart = TimeSpan.FromSeconds(20);

    readonly WindowsVirtualDisplaysLocalized l;
    readonly IDispatcher dispatcher;
    readonly object sync = new();
    /// <summary>The serials Notcho has on the desktop now, so one that leaves it without Notcho asking is reported.</summary>
    readonly HashSet<uint> made = [];
    /// <summary>Serials being changed by Notcho right now, never reported as ended in the middle of it.</summary>
    readonly HashSet<uint> changing = [];
    int checkQueued;

    public WindowsVirtualDisplays(IDispatcher dispatcher, Notcho.Windows.WindowsVirtualDisplaysLocalized l)
    {
        this.dispatcher = dispatcher;
        this.l = l;
        SystemEvents.DisplaySettingsChanged += (_, _) => this.CheckSoon();
    }

    public event EventHandler<uint>? Ended;

    public bool IsSupported { get; } = Environment.OSVersion.Version.Build >= FirstBuild;

    /// <summary>The Display tab's sizes up to 4K, as many as the driver has outputs; no HiDPI (Windows scales any display itself).</summary>
    public VirtualDisplayAbilities Abilities { get; } = new(3840, 2160, [], WindowsVirtualDisplayDriver.Outputs);

    public bool OutlivesNotcho => true;

    /// <summary>The driver, when it isn't installed or isn't set up for Notcho; nothing once it is.</summary>
    public VirtualDisplaySetup? SetupNeeded
    {
        get
        {
            var installed = Outputs().Count > 0;
            if (installed && WindowsVirtualDisplayDriver.IsSetUp())
                return null;
            if (WindowsVirtualDisplayDriver.Inf == null)
                return new VirtualDisplaySetup(this.l.DriverNotBundled, null);
            return installed
                ? new VirtualDisplaySetup(this.l.DriverNeedsSetup, this.l.SetUp)
                : new VirtualDisplaySetup(this.l.DriverMissing, this.l.Install);
        }
    }

    /// <summary>
    /// Installs and sets up the driver (one UAC prompt), waits for its outputs to come up, and takes them all off the
    /// desktop: Windows puts every new monitor on it, and none of them is a display anyone asked for yet.
    /// </summary>
    public async Task InstallAsync()
    {
        await WindowsVirtualDisplayDriver.InstallAsync(code => this.l.SetupFailedFormat(code),
            RuntimeInformation.OSArchitecture == Architecture.Arm64 ? this.l.UntrustedOnArm : this.l.Untrusted);
        var deadline = DateTime.UtcNow + DriverStart;
        while (Outputs().Count < WindowsVirtualDisplayDriver.Outputs && DateTime.UtcNow < deadline)
            await Task.Delay(500);
        if (Outputs().Count == 0)
            throw new InvalidOperationException(this.l.NotReady);
        await Task.Run(() =>
        {
            var attached = Outputs().Where(o => o.Attached).ToList();
            attached.ForEach(o => Stage(o.Device, Detached()));
            if (attached.Count > 0)
                Apply();
        });
    }

    /// <summary>The driver output the display is on, <c>\\.\DISPLAYn</c>; a name of its own until the driver has that output.</summary>
    public string MonitorId(VirtualDisplaySpec spec) => Output(spec.Serial)?.Device ?? $"notcho-virtual-{spec.Serial}";

    /// <summary>Puts the display's output on the desktop, to the right of the others, at its size; or sets its size when it's on already.</summary>
    public Task CreateAsync(VirtualDisplaySpec spec) => this.ChangeAsync(spec.Serial, () =>
    {
        var output = Output(spec.Serial) ?? throw new InvalidOperationException(this.l.NoOutput);
        var mode = Sized(spec);
        if (!output.Attached)
        {
            mode.Fields |= FieldPosition;
            mode.PositionX = RightEdge();
            mode.PositionY = 0;
        }
        this.Check(Stage(output.Device, mode));
        this.Check(Apply());
        lock (this.sync)
            this.made.Add(spec.Serial);
    });

    /// <summary>Its output's mode changed where it is: its windows stay on it.</summary>
    public async Task<bool> ResizeAsync(VirtualDisplaySpec spec)
    {
        if (Output(spec.Serial) is not { Attached: true })
            return false;
        await this.CreateAsync(spec);
        return true;
    }

    /// <summary>Takes the display's output off the desktop; the output stays, ready for the next one.</summary>
    public Task RemoveAsync(uint serial) => this.ChangeAsync(serial, () =>
    {
        lock (this.sync)
            this.made.Remove(serial);
        if (Output(serial) is not { Attached: true } output)
            return;
        this.Check(Stage(output.Device, Detached()));
        this.Check(Apply());
    });

    public IVirtualDisplayWindow OpenWindow(VirtualDisplaySpec spec) => new WindowsVirtualDisplayWindow(this.MonitorId(spec), spec, this.dispatcher, this.l);

    /// <summary>
    /// The adapter output is one of the driver's: <see cref="WindowsDisplayControls"/> marks its monitor virtual, with no
    /// brightness or contrast to offer.
    /// </summary>
    public static bool IsVirtual(string device) => Outputs().Any(o => String.Equals(o.Device, device, StringComparison.OrdinalIgnoreCase));

    /// <summary>A change on a thread of its own (Windows can take a second over one), with its serial kept from being reported as ended meanwhile.</summary>
    async Task ChangeAsync(uint serial, Action change)
    {
        lock (this.sync)
            this.changing.Add(serial);
        try
        {
            await Task.Run(change);
        }
        finally
        {
            lock (this.sync)
                this.changing.Remove(serial);
        }
    }

    void Check(int result)
    {
        if (result != 0)
            throw new InvalidOperationException(this.l.ChangeFailedFormat(result));
    }

    /// <summary>Looks, once the burst of changes has settled, for displays of Notcho's that left the desktop without Notcho.</summary>
    void CheckSoon()
    {
        if (Interlocked.Exchange(ref this.checkQueued, 1) == 1)
            return;
        _ = Task.Delay(ChangeSettle).ContinueWith(_ =>
        {
            Volatile.Write(ref this.checkQueued, 0);
            var outputs = Outputs();
            List<uint> gone;
            lock (this.sync)
            {
                gone = this.made
                    .Where(serial => !this.changing.Contains(serial))
                    .Where(serial => outputs.ElementAtOrDefault((int)serial - 1) is not { Attached: true })
                    .ToList();
                gone.ForEach(serial => this.made.Remove(serial));
            }
            gone.ForEach(serial => this.Ended?.Invoke(this, serial));
        }, TaskScheduler.Default);
    }

    /// <summary>One of the driver's outputs: its device name and whether it's on the desktop.</summary>
    sealed record DriverOutput(string Device, bool Attached);

    static DriverOutput? Output(uint serial) => serial == 0 ? null : Outputs().ElementAtOrDefault((int)serial - 1);

    /// <summary>The driver's outputs, in the order Windows numbers them: the first is serial 1's.</summary>
    static unsafe List<DriverOutput> Outputs()
    {
        var outputs = new List<(int Number, DriverOutput Output)>();
        var device = new DisplayDevice { Size = (uint)sizeof(DisplayDevice) };
        for (uint i = 0; EnumDisplayDevices(null, i, ref device, 0); i++)
        {
            var name = new string(device.DeviceName);
            var adapter = new string(device.DeviceString);
            var id = new string(device.DeviceId);
            var ours = String.Equals(adapter, WindowsVirtualDisplayDriver.AdapterName, StringComparison.OrdinalIgnoreCase)
                || id.Contains("MttVDD", StringComparison.OrdinalIgnoreCase);
            if (ours)
                outputs.Add((Number(name), new DriverOutput(name, (device.StateFlags & AttachedToDesktop) != 0)));
            device = new DisplayDevice { Size = (uint)sizeof(DisplayDevice) };
        }
        return outputs.OrderBy(o => o.Number).Select(o => o.Output).ToList();
    }

    /// <summary>The n of <c>\\.\DISPLAYn</c>, so outputs sort as Windows numbers them rather than as text.</summary>
    static int Number(string device)
    {
        var digits = new string(device.Reverse().TakeWhile(Char.IsAsciiDigit).Reverse().ToArray());
        return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : int.MaxValue;
    }

    /// <summary>Just past the right edge of the desktop, where a new display goes.</summary>
    static unsafe int RightEdge()
    {
        var right = 0;
        var device = new DisplayDevice { Size = (uint)sizeof(DisplayDevice) };
        for (uint i = 0; EnumDisplayDevices(null, i, ref device, 0); i++)
        {
            var mode = new DevMode { Size = (ushort)sizeof(DevMode) };
            var name = new string(device.DeviceName);
            var attached = (device.StateFlags & AttachedToDesktop) != 0;
            if (attached && EnumDisplaySettingsEx(name, CurrentSettings, ref mode, 0))
                right = Math.Max(right, mode.PositionX + (int)mode.PelsWidth);
            device = new DisplayDevice { Size = (uint)sizeof(DisplayDevice) };
        }
        return right;
    }

    static unsafe DevMode Sized(VirtualDisplaySpec spec) => new()
    {
        Size = (ushort)sizeof(DevMode),
        Fields = FieldPelsWidth | FieldPelsHeight | FieldDisplayFrequency,
        PelsWidth = (uint)spec.PixelWidth,
        PelsHeight = (uint)spec.PixelHeight,
        DisplayFrequency = WindowsVirtualDisplayDriver.RefreshRate
    };

    /// <summary>No size and no place: off the desktop.</summary>
    static unsafe DevMode Detached() => new()
    {
        Size = (ushort)sizeof(DevMode),
        Fields = FieldPosition | FieldPelsWidth | FieldPelsHeight
    };

    /// <summary>Writes an output's change to the registry without making it yet, so several are made together by <see cref="Apply"/>.</summary>
    static int Stage(string device, DevMode mode) => ChangeDisplaySettingsEx(device, ref mode, IntPtr.Zero, UpdateRegistry | NoReset, IntPtr.Zero);

    /// <summary>Makes the changes staged so far.</summary>
    static int Apply() => ChangeDisplaySettingsEx(null, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero);

    [StructLayout(LayoutKind.Sequential)]
    unsafe struct DisplayDevice
    {
        public uint Size;
        public fixed char DeviceName[32];
        public fixed char DeviceString[128];
        public uint StateFlags;
        public fixed char DeviceId[128];
        public fixed char DeviceKey[128];
    }

    /// <summary>DEVMODEW, with the display half of its unions.</summary>
    [StructLayout(LayoutKind.Sequential)]
    unsafe struct DevMode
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

    [LibraryImport("user32.dll", EntryPoint = "EnumDisplayDevicesW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumDisplayDevices(string? device, uint index, ref DisplayDevice displayDevice, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "EnumDisplaySettingsExW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumDisplaySettingsEx(string device, int mode, ref DevMode devMode, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "ChangeDisplaySettingsExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int ChangeDisplaySettingsEx(string device, ref DevMode mode, IntPtr hwnd, uint flags, IntPtr param);

    [LibraryImport("user32.dll", EntryPoint = "ChangeDisplaySettingsExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int ChangeDisplaySettingsEx(string? device, IntPtr mode, IntPtr hwnd, uint flags, IntPtr param);
}

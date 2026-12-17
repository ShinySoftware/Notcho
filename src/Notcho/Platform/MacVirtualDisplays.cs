using System.Runtime.InteropServices;
using CoreFoundation;
using CoreGraphics;
using ObjCRuntime;
using Shiny;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// Virtual displays through CoreGraphics' <c>CGVirtualDisplay</c>, the private classes DeskPad and BetterDisplay use:
/// a descriptor (name, maximum pixels, physical size, vendor, product and serial), settings with the modes it offers
/// (and HiDPI), and the display itself, which exists for as long as Notcho holds it. Releasing it takes it away;
/// macOS does the same when Notcho quits or crashes.
/// </summary>
/// <remarks>
/// The classes aren't in the SDK, so they're looked up at run time and messaged through <c>objc_msgSend</c>; where
/// they're missing, there are no virtual displays. A virtual display's mode can't be changed once it's made (every
/// way failed with error 1001 in the spike), so it's made at its size and made again to resize. HiDPI only starts
/// on a 4K-class display: a 1920 × 1080 HiDPI one is made at 3840 × 2160 offering both, and macOS starts it at the
/// HiDPI one.
/// <para>
/// macOS remembers each display's arrangement and mode by its vendor, product and serial, and a remembered mode wins
/// over the one asked for: a display made plain and then HiDPI at the same serial comes back plain. So the serial
/// macOS sees is the display's own number together with its size (see <see cref="SystemSerial"/>): each size of a
/// display keeps its own place and starts in its own mode.
/// </para>
/// </remarks>
[Singleton]
sealed class MacVirtualDisplays : IVirtualDisplays, IDisposable
{
    const string ObjCLib = "/usr/lib/libobjc.A.dylib";

    /// <summary>"NC": the vendor every Notcho virtual display has, so <see cref="MacDisplayControls"/> knows them.</summary>
    public const uint Vendor = 0x4E43;

    /// <summary>"VD".</summary>
    public const uint Product = 0x5644;

    /// <summary>A 27-inch 16:9 panel: macOS works out the density from it.</summary>
    static readonly CGSize Millimetres = new(600, 340);

    readonly Dictionary<uint, IntPtr> displays = [];
    readonly MacVirtualDisplaysLocalized l;
    /// <summary>Moves windows dropped on a display's window onto the display.</summary>
    readonly IWindowSnapper snapper;

    public MacVirtualDisplays(Notcho.MacOS.MacVirtualDisplaysLocalized l, IWindowSnapper snapper)
    {
        this.l = l;
        this.snapper = snapper;
    }

    [DllImport(ObjCLib, EntryPoint = "objc_msgSend")]
    static extern IntPtr Send(IntPtr receiver, IntPtr selector);

    [DllImport(ObjCLib, EntryPoint = "objc_msgSend")]
    static extern IntPtr Send(IntPtr receiver, IntPtr selector, IntPtr arg);

    [DllImport(ObjCLib, EntryPoint = "objc_msgSend")]
    static extern void SendUInt(IntPtr receiver, IntPtr selector, uint arg);

    [DllImport(ObjCLib, EntryPoint = "objc_msgSend")]
    static extern void SendSize(IntPtr receiver, IntPtr selector, CGSize arg);

    [DllImport(ObjCLib, EntryPoint = "objc_msgSend")]
    static extern IntPtr SendMode(IntPtr receiver, IntPtr selector, uint width, uint height, double rate);

    [DllImport(ObjCLib, EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.I1)]
    static extern bool SendBool(IntPtr receiver, IntPtr selector, IntPtr arg);

    [DllImport(ObjCLib, EntryPoint = "objc_msgSend")]
    static extern uint SendGetUInt(IntPtr receiver, IntPtr selector);

    static IntPtr Sel(string name) => Selector.GetHandle(name);

    static IntPtr Cls(string name) => Class.GetHandle(name);

    public bool IsSupported { get; } =
        Cls("CGVirtualDisplay") != IntPtr.Zero && Cls("CGVirtualDisplayDescriptor") != IntPtr.Zero &&
        Cls("CGVirtualDisplaySettings") != IntPtr.Zero && Cls("CGVirtualDisplayMode") != IntPtr.Zero;

    public VirtualDisplayAbilities Abilities { get; } = new(7680, 4320, [(1920, 1080)]);

    /// <summary>The id <see cref="MacDisplayControls"/> gives it: vendor, product and serial in hex.</summary>
    public string MonitorId(VirtualDisplaySpec spec) => $"{Vendor:x}-{Product:x}-{SystemSerial(spec):x}";

    /// <summary>
    /// The serial macOS sees: the display's number in the top byte, then its size in sixteenths and whether it's
    /// HiDPI, so a resize is a display macOS remembers apart.
    /// </summary>
    internal static uint SystemSerial(VirtualDisplaySpec spec)
        => ((spec.Serial & 0xFF) << 24) | (((uint)spec.Width / 16 & 0x3FF) << 14) | (((uint)spec.Height / 16 & 0x3FF) << 4) | (spec.HiDpi ? 1u : 0u);

    /// <summary>The CoreGraphics display id of one of ours, for the window's capture; 0 when there's none.</summary>
    public uint DisplayId(uint serial)
        => this.displays.TryGetValue(serial, out var display) ? SendGetUInt(display, Sel("displayID")) : 0;

    public void Create(VirtualDisplaySpec spec)
    {
        if (!this.IsSupported)
            throw new PlatformNotSupportedException();
        this.Remove(spec.Serial);

        var descriptor = New("CGVirtualDisplayDescriptor");
        var settings = New("CGVirtualDisplaySettings");
        var modes = new List<IntPtr>();
        try
        {
            Send(descriptor, Sel("setQueue:"), DispatchQueue.MainQueue.Handle);
            using var name = new Foundation.NSString($"Notcho {spec.Width} × {spec.Height}");
            Send(descriptor, Sel("setName:"), name.Handle);
            SendUInt(descriptor, Sel("setMaxPixelsWide:"), (uint)spec.PixelWidth);
            SendUInt(descriptor, Sel("setMaxPixelsHigh:"), (uint)spec.PixelHeight);
            SendSize(descriptor, Sel("setSizeInMillimeters:"), Millimetres);
            SendUInt(descriptor, Sel("setVendorID:"), Vendor);
            SendUInt(descriptor, Sel("setProductID:"), Product);
            SendUInt(descriptor, Sel("setSerialNum:"), SystemSerial(spec));

            var display = Send(Send(Cls("CGVirtualDisplay"), Sel("alloc")), Sel("initWithDescriptor:"), descriptor);
            if (display == IntPtr.Zero)
                throw new InvalidOperationException("macOS didn't make the display.");

            // The pixel size first: macOS starts in the first mode it can, and HiDPI's is the half-size one after it.
            modes.Add(Mode((uint)spec.PixelWidth, (uint)spec.PixelHeight));
            if (spec.HiDpi)
                modes.Add(Mode((uint)spec.Width, (uint)spec.Height));
            using var list = Foundation.NSArray.FromIntPtrs(modes.Select(m => (NativeHandle)m).ToArray());
            Send(settings, Sel("setModes:"), list.Handle);
            SendUInt(settings, Sel("setHiDPI:"), spec.HiDpi ? 1u : 0u);
            if (!SendBool(display, Sel("applySettings:"), settings))
            {
                Release(display);
                throw new InvalidOperationException("macOS didn't take the display's size.");
            }
            this.displays[spec.Serial] = display;
        }
        finally
        {
            Release(descriptor);
            Release(settings);
            foreach (var mode in modes)
                Release(mode);
        }
    }

    public void Remove(uint serial)
    {
        if (this.displays.Remove(serial, out var display))
            Release(display);
    }

    /// <summary>Made at once, on the main thread: nothing to wait for.</summary>
    public Task CreateAsync(VirtualDisplaySpec spec)
    {
        this.Create(spec);
        return Task.CompletedTask;
    }

    public Task RemoveAsync(uint serial)
    {
        this.Remove(serial);
        return Task.CompletedTask;
    }

    public IVirtualDisplayWindow OpenWindow(VirtualDisplaySpec spec)
        => new MacVirtualDisplayWindow(this.DisplayId(spec.Serial), spec, this.l, this.snapper);

    static IntPtr New(string className) => Send(Send(Cls(className), Sel("alloc")), Sel("init"));

    static IntPtr Mode(uint width, uint height) => SendMode(Send(Cls("CGVirtualDisplayMode"), Sel("alloc")), Sel("initWithWidth:height:refreshRate:"), width, height, 60);

    static void Release(IntPtr obj)
    {
        if (obj != IntPtr.Zero)
            Send(obj, Sel("release"));
    }

    public void Dispose()
    {
        foreach (var serial in this.displays.Keys.ToList())
            this.Remove(serial);
    }
}

using System.Runtime.InteropServices;
using Foundation;
using ObjCRuntime;
using Shiny;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// Every active display's resolution through CoreGraphics' public display-mode API, and brightness and
/// contrast three ways: the built-in panel through the brightness keys' own control (see
/// <see cref="MacBrightnessControl"/>), Apple's external displays (Studio Display, Pro Display XDR) through
/// DisplayServices, and everything else over DDC/CI.
/// </summary>
/// <remarks>
/// <para>
/// Modes are listed with HiDPI duplicates included, so a Retina display offers its "looks like" sizes the
/// way System Settings does. A new mode is tried with <c>kCGConfigureForAppOnly</c>, which macOS itself undoes
/// when the app quits (a crash included), and kept with <c>kCGConfigurePermanently</c>.
/// </para>
/// <para>
/// DDC/CI on Apple silicon goes through <c>IOAVService</c>, an IOKit API that is exported but not in the
/// public headers: the one MonitorControl and m1ddc use. Each external framebuffer's
/// <c>DCPAVServiceProxy</c> follows it in the IOService plane, which is how a service is matched to a
/// display (by the EDID vendor, product and serial the framebuffer publishes). Only brightness (VCP 0x10)
/// and contrast (0x12) are ever written, and only within the maximum the monitor itself reported. A monitor
/// that doesn't answer a read is left alone. Every call here blocks for tens of milliseconds at least, and
/// is made off the main thread (see <see cref="Services.DisplayService"/>).
/// </para>
/// </remarks>
[Singleton]
sealed unsafe class MacDisplayControls : IDisplayControls, IDisposable
{
    const string CoreGraphicsLib = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    const string CoreFoundationLib = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    const string IOKitLib = "/System/Library/Frameworks/IOKit.framework/IOKit";
    const string DisplayServicesLib = "/System/Library/PrivateFrameworks/DisplayServices.framework/DisplayServices";

    const uint NativeFlag = 0x02000000;
    const uint DefaultFlag = 0x00000004;
    const int ConfigureForAppOnly = 0;
    const int ConfigurePermanently = 2;

    // DDC/CI: the monitor's address on the bus, the host's, and the two controls this ever touches.
    const uint DdcChip = 0x37;
    const uint DdcHost = 0x51;
    const byte DestinationAddress = 0x6E;
    const byte ReplyAddress = 0x50;
    const byte BrightnessCode = 0x10;
    const byte ContrastCode = 0x12;
    const int ReadAttempts = 3;
    const int WriteCycles = 2;
    const uint IterateRecursively = 1;

    [DllImport(CoreGraphicsLib)]
    static extern int CGGetActiveDisplayList(uint maxDisplays, [Out] uint[] displays, out uint count);

    [DllImport(CoreGraphicsLib)]
    static extern int CGDisplayIsBuiltin(uint display);

    [DllImport(CoreGraphicsLib)]
    static extern uint CGMainDisplayID();

    [DllImport(CoreGraphicsLib)]
    static extern uint CGDisplayVendorNumber(uint display);

    [DllImport(CoreGraphicsLib)]
    static extern uint CGDisplayModelNumber(uint display);

    [DllImport(CoreGraphicsLib)]
    static extern uint CGDisplaySerialNumber(uint display);

    [DllImport(CoreGraphicsLib)]
    static extern IntPtr CGDisplayCopyAllDisplayModes(uint display, IntPtr options);

    [DllImport(CoreGraphicsLib)]
    static extern IntPtr CGDisplayCopyDisplayMode(uint display);

    [DllImport(CoreGraphicsLib)]
    static extern void CGDisplayModeRelease(IntPtr mode);

    [DllImport(CoreGraphicsLib)]
    static extern nuint CGDisplayModeGetWidth(IntPtr mode);

    [DllImport(CoreGraphicsLib)]
    static extern nuint CGDisplayModeGetHeight(IntPtr mode);

    [DllImport(CoreGraphicsLib)]
    static extern nuint CGDisplayModeGetPixelWidth(IntPtr mode);

    [DllImport(CoreGraphicsLib)]
    static extern nuint CGDisplayModeGetPixelHeight(IntPtr mode);

    [DllImport(CoreGraphicsLib)]
    static extern double CGDisplayModeGetRefreshRate(IntPtr mode);

    [DllImport(CoreGraphicsLib)]
    static extern uint CGDisplayModeGetIOFlags(IntPtr mode);

    [DllImport(CoreGraphicsLib)]
    static extern int CGDisplayModeGetIODisplayModeID(IntPtr mode);

    [DllImport(CoreGraphicsLib)]
    static extern byte CGDisplayModeIsUsableForDesktopGUI(IntPtr mode);

    [DllImport(CoreGraphicsLib)]
    static extern int CGBeginDisplayConfiguration(out IntPtr config);

    [DllImport(CoreGraphicsLib)]
    static extern int CGConfigureDisplayWithDisplayMode(IntPtr config, uint display, IntPtr mode, IntPtr options);

    [DllImport(CoreGraphicsLib)]
    static extern int CGCompleteDisplayConfiguration(IntPtr config, int option);

    [DllImport(CoreGraphicsLib)]
    static extern int CGCancelDisplayConfiguration(IntPtr config);

    [DllImport(CoreFoundationLib)]
    static extern nint CFArrayGetCount(IntPtr array);

    [DllImport(CoreFoundationLib)]
    static extern IntPtr CFArrayGetValueAtIndex(IntPtr array, nint index);

    [DllImport(CoreFoundationLib)]
    static extern void CFRelease(IntPtr cf);

    [DllImport(IOKitLib)]
    static extern uint IORegistryGetRootEntry(uint mainPort);

    [DllImport(IOKitLib)]
    static extern int IORegistryEntryCreateIterator(uint entry, string plane, uint options, out uint iterator);

    [DllImport(IOKitLib)]
    static extern uint IOIteratorNext(uint iterator);

    [DllImport(IOKitLib)]
    static extern int IORegistryEntryGetName(uint entry, byte* name);

    [DllImport(IOKitLib)]
    static extern IntPtr IORegistryEntryCreateCFProperty(uint entry, IntPtr key, IntPtr allocator, uint options);

    [DllImport(IOKitLib)]
    static extern int IOObjectRelease(uint obj);

    [DllImport(IOKitLib)]
    static extern IntPtr IOAVServiceCreateWithService(IntPtr allocator, uint service);

    [DllImport(IOKitLib)]
    static extern int IOAVServiceReadI2C(IntPtr service, uint chipAddress, uint offset, byte* buffer, uint size);

    [DllImport(IOKitLib)]
    static extern int IOAVServiceWriteI2C(IntPtr service, uint chipAddress, uint dataAddress, byte* buffer, uint size);

    [DllImport(DisplayServicesLib)]
    static extern int DisplayServicesGetBrightness(uint display, out float brightness);

    [DllImport(DisplayServicesLib)]
    static extern int DisplayServicesSetBrightness(uint display, float brightness);

    /// <summary>How a display found by the last <see cref="GetMonitors"/> is reached, by id.</summary>
    sealed record Reach(uint Display, IntPtr AvService, bool AppleNative, int BrightnessMax, int ContrastMax);

    /// <summary>An external framebuffer's EDID identity, and the DDC service that follows it in the registry.</summary>
    sealed record AvService(uint Vendor, uint Product, uint Serial, IntPtr Service);

    readonly object sync = new();
    readonly Dictionary<string, Reach> reach = new();
    readonly MacDisplayControlsLocalized l;

    public MacDisplayControls(Notcho.MacOS.MacDisplayControlsLocalized l) => this.l = l;
    readonly List<IntPtr> services = [];

    /// <summary><c>kCGConfigureForAppOnly</c>: macOS puts the display back when Notcho quits or crashes.</summary>
    public bool ModesEndWithApp => true;

    public IReadOnlyList<MonitorInfo> GetMonitors()
    {
        lock (this.sync)
        {
            this.ReleaseServices();
            this.reach.Clear();

            var displays = ActiveDisplays();
            var ids = DisplayIds(displays);
            var external = displays.Where(d => CGDisplayIsBuiltin(d) == 0).ToList();
            var matched = this.MatchServices(external);
            var main = CGMainDisplayID();

            var list = new List<MonitorInfo>();
            for (var i = 0; i < displays.Length; i++)
                list.Add(this.Describe(displays[i], ids[i], i, main, matched.GetValueOrDefault(displays[i])));
            return list;
        }
    }

    MonitorInfo Describe(uint display, string id, int index, uint main, IntPtr av)
    {
        var builtIn = CGDisplayIsBuiltin(display) != 0;
        var modes = Modes(display);
        var name = builtIn ? this.l.BuiltIn : this.l.DisplayFormat(index + 1);
        var resolutionNote = modes.Count > 1 ? null : this.l.OneResolution;

        if (builtIn)
        {
            var system = Native.Brightness.Get() != null;
            this.reach[id] = new Reach(display, IntPtr.Zero, false, 0, 0);
            return new MonitorInfo(id, name, true, display == main,
                system ? BrightnessVia.System : BrightnessVia.None, false, null, null,
                system ? null : this.l.BrightnessUnreadable, this.l.BuiltInNoContrast,
                modes, resolutionNote);
        }

        // One of Notcho's own virtual displays: no panel to brighten, and its size changes by making it again.
        if (CGDisplayVendorNumber(display) == MacVirtualDisplays.Vendor && CGDisplayModelNumber(display) == MacVirtualDisplays.Product)
        {
            this.reach[id] = new Reach(display, IntPtr.Zero, false, 0, 0);
            return new MonitorInfo(id, name, false, display == main, BrightnessVia.None, false, null, null, null, null, modes, resolutionNote, IsVirtual: true);
        }

        // Apple's own displays answer to DisplayServices, as the built-in panel does, and not to DDC/CI.
        var apple = AppleBrightness(display);
        if (apple is { } appleValue)
        {
            this.reach[id] = new Reach(display, IntPtr.Zero, true, 0, 0);
            return new MonitorInfo(id, name, false, display == main, BrightnessVia.Monitor, false, appleValue, null,
                null, this.l.NoContrast, modes, resolutionNote);
        }

        if (av == IntPtr.Zero)
        {
            this.reach[id] = new Reach(display, IntPtr.Zero, false, 0, 0);
            var unreachable = this.l.Unreachable;
            return new MonitorInfo(id, name, false, display == main, BrightnessVia.None, false, null, null,
                unreachable, unreachable, modes, resolutionNote);
        }

        var brightness = Read(av, BrightnessCode);
        var contrast = Read(av, ContrastCode);
        this.reach[id] = new Reach(display, av, false, brightness?.Max ?? 0, contrast?.Max ?? 0);
        var silent = this.l.Silent;
        return new MonitorInfo(id, name, false, display == main,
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
            if (!this.reach.TryGetValue(id, out var target))
                return false;
            if (target.AppleNative)
                return SetAppleBrightness(target.Display, value);
            return target.AvService != IntPtr.Zero && target.BrightnessMax > 0 &&
                Write(target.AvService, BrightnessCode, (ushort)Math.Round(Math.Clamp(value, 0f, 1f) * target.BrightnessMax));
        }
    }

    public bool SetContrast(string id, float value)
    {
        lock (this.sync)
        {
            return this.reach.TryGetValue(id, out var target) && target.AvService != IntPtr.Zero && target.ContrastMax > 0 &&
                Write(target.AvService, ContrastCode, (ushort)Math.Round(Math.Clamp(value, 0f, 1f) * target.ContrastMax));
        }
    }

    /// <summary>Finds the display's own mode that matches, and configures it: for this run of the app only, or kept.</summary>
    public bool SetMode(string id, DisplayMode mode, bool keep)
    {
        uint display;
        lock (this.sync)
        {
            if (!this.reach.TryGetValue(id, out var target))
                return false;
            display = target.Display;
        }

        var all = CopyModes(display);
        if (all == IntPtr.Zero)
            return false;
        try
        {
            var native = FindMode(all, mode);
            if (native == IntPtr.Zero || CGBeginDisplayConfiguration(out var config) != 0)
                return false;
            if (CGConfigureDisplayWithDisplayMode(config, display, native, IntPtr.Zero) != 0)
            {
                CGCancelDisplayConfiguration(config);
                return false;
            }
            return CGCompleteDisplayConfiguration(config, keep ? ConfigurePermanently : ConfigureForAppOnly) == 0;
        }
        finally
        {
            CFRelease(all);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Displays and their modes
    // ---------------------------------------------------------------------------------------------

    static uint[] ActiveDisplays()
    {
        var displays = new uint[16];
        return CGGetActiveDisplayList(16, displays, out var count) == 0 ? displays.Take((int)count).ToArray() : [];
    }

    /// <summary>
    /// The same ids the notch gives displays (<c>NotchDisplay.Id</c>): vendor, model and serial in hex, with
    /// a second display alike down to the serial told apart by its order.
    /// </summary>
    static string[] DisplayIds(uint[] displays)
    {
        var ids = new string[displays.Length];
        var seen = new Dictionary<string, int>();
        for (var i = 0; i < displays.Length; i++)
        {
            var display = displays[i];
            var id = $"{CGDisplayVendorNumber(display):x}-{CGDisplayModelNumber(display):x}-{CGDisplaySerialNumber(display):x}";
            seen[id] = seen.TryGetValue(id, out var count) ? count + 1 : 1;
            ids[i] = seen[id] == 1 ? id : $"{id}-{seen[id]}";
        }
        return ids;
    }

    /// <summary>Every mode, HiDPI duplicates included (System Settings' "looks like" sizes are those).</summary>
    static IntPtr CopyModes(uint display)
    {
        using var options = NSDictionary.FromObjectAndKey(NSNumber.FromBoolean(true), ShowHiDpiModes);
        return CGDisplayCopyAllDisplayModes(display, options.Handle);
    }

    /// <summary>
    /// <c>kCGDisplayShowDuplicateLowResolutionModes</c>, read from CoreGraphics: its value is not its name
    /// (it is "kCGDisplayResolution"), so a string spelled out here would be ignored.
    /// </summary>
    static readonly NSString ShowHiDpiModes = Dlfcn.GetStringConstant(Dlfcn.dlopen(CoreGraphicsLib, 0), "kCGDisplayShowDuplicateLowResolutionModes")
        ?? new NSString("kCGDisplayResolution");

    static List<DisplayMode> Modes(uint display)
    {
        var all = CopyModes(display);
        if (all == IntPtr.Zero)
            return [];

        var current = CGDisplayCopyDisplayMode(display);
        try
        {
            var modes = Enumerable.Range(0, (int)CFArrayGetCount(all))
                .Select(i => CFArrayGetValueAtIndex(all, i))
                .Where(m => m != IntPtr.Zero && CGDisplayModeIsUsableForDesktopGUI(m) != 0)
                .ToList();

            // The panel's own size: the mode flagged native, else the most pixels on offer.
            var nativeMode = modes.FirstOrDefault(m => (CGDisplayModeGetIOFlags(m) & NativeFlag) != 0);
            var native = nativeMode != IntPtr.Zero
                ? ((int)CGDisplayModeGetPixelWidth(nativeMode), (int)CGDisplayModeGetPixelHeight(nativeMode))
                : modes.Select(m => ((int)CGDisplayModeGetPixelWidth(m), (int)CGDisplayModeGetPixelHeight(m))).OrderByDescending(p => p.Item1 * p.Item2).FirstOrDefault();

            return modes
                .Select(m => new DisplayMode(
                    (int)CGDisplayModeGetWidth(m),
                    (int)CGDisplayModeGetHeight(m),
                    (int)CGDisplayModeGetPixelWidth(m),
                    (int)CGDisplayModeGetPixelHeight(m),
                    Math.Round(CGDisplayModeGetRefreshRate(m), 2),
                    current != IntPtr.Zero && Same(m, current),
                    ((int)CGDisplayModeGetPixelWidth(m), (int)CGDisplayModeGetPixelHeight(m)) == native,
                    (CGDisplayModeGetIOFlags(m) & DefaultFlag) != 0
                ))
                .Distinct()
                .ToList();
        }
        finally
        {
            if (current != IntPtr.Zero)
                CGDisplayModeRelease(current);
            CFRelease(all);
        }
    }

    static bool Same(IntPtr a, IntPtr b)
        => CGDisplayModeGetIODisplayModeID(a) == CGDisplayModeGetIODisplayModeID(b) &&
           CGDisplayModeGetWidth(a) == CGDisplayModeGetWidth(b) &&
           CGDisplayModeGetHeight(a) == CGDisplayModeGetHeight(b) &&
           CGDisplayModeGetPixelWidth(a) == CGDisplayModeGetPixelWidth(b) &&
           CGDisplayModeGetPixelHeight(a) == CGDisplayModeGetPixelHeight(b);

    /// <summary>The display's own mode (owned by <paramref name="all"/>) that is <paramref name="mode"/>, or zero.</summary>
    static IntPtr FindMode(IntPtr all, DisplayMode mode)
        => Enumerable.Range(0, (int)CFArrayGetCount(all))
            .Select(i => CFArrayGetValueAtIndex(all, i))
            .Where(m => m != IntPtr.Zero && CGDisplayModeIsUsableForDesktopGUI(m) != 0)
            .FirstOrDefault(m => mode.SameAs(new DisplayMode(
                (int)CGDisplayModeGetWidth(m),
                (int)CGDisplayModeGetHeight(m),
                (int)CGDisplayModeGetPixelWidth(m),
                (int)CGDisplayModeGetPixelHeight(m),
                CGDisplayModeGetRefreshRate(m),
                false, false, false)));

    // ---------------------------------------------------------------------------------------------
    // Apple's external displays
    // ---------------------------------------------------------------------------------------------

    static float? AppleBrightness(uint display)
    {
        try
        {
            return DisplayServicesGetBrightness(display, out var value) == 0 ? value : null;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    static bool SetAppleBrightness(uint display, float value)
    {
        try
        {
            return DisplayServicesSetBrightness(display, Math.Clamp(value, 0f, 1f)) == 0;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    // ---------------------------------------------------------------------------------------------
    // DDC/CI over IOAVService
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// The external displays' DDC services, by display. Each external framebuffer (AppleCLCD2, or
    /// IOMobileFramebufferShim on newer chips) publishes its EDID identity, and its DCPAVServiceProxy comes
    /// after it in the IOService plane. Matched on vendor and product, then serial; failing that, one
    /// external display and one service are each other's.
    /// </summary>
    Dictionary<uint, IntPtr> MatchServices(List<uint> external)
    {
        var result = new Dictionary<uint, IntPtr>();
        if (external.Count == 0)
            return result;

        List<AvService> found;
        try
        {
            found = this.FindServices();
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // An Intel Mac, or a macOS without IOAVService: no DDC/CI, everything else as usual.
            return result;
        }

        var unclaimed = new List<AvService>(found);
        foreach (var display in external)
        {
            var vendor = CGDisplayVendorNumber(display);
            var product = CGDisplayModelNumber(display);
            var serial = CGDisplaySerialNumber(display);
            var match = unclaimed
                .Where(s => s.Vendor == vendor && s.Product == product)
                .OrderByDescending(s => s.Serial == serial)
                .FirstOrDefault();
            if (match != null)
            {
                result[display] = match.Service;
                unclaimed.Remove(match);
            }
        }

        var unmatched = external.Where(d => !result.ContainsKey(d)).ToList();
        if (unmatched.Count == 1 && unclaimed.Count == 1)
            result[unmatched[0]] = unclaimed[0].Service;
        return result;
    }

    List<AvService> FindServices()
    {
        var found = new List<AvService>();
        var root = IORegistryGetRootEntry(0);
        if (root == 0 || IORegistryEntryCreateIterator(root, "IOService", IterateRecursively, out var iterator) != 0)
            return found;

        using var attributesKey = new NSString("DisplayAttributes");
        using var productKey = new NSString("ProductAttributes");
        using var vendorKey = new NSString("LegacyManufacturerID");
        using var productIdKey = new NSString("ProductID");
        using var serialKey = new NSString("SerialNumber");
        using var locationKey = new NSString("Location");

        (uint Vendor, uint Product, uint Serial)? framebuffer = null;
        var name = stackalloc byte[128];
        try
        {
            uint entry;
            while ((entry = IOIteratorNext(iterator)) != 0)
            {
                try
                {
                    var entryName = IORegistryEntryGetName(entry, name) == 0 ? Marshal.PtrToStringUTF8((IntPtr)name) ?? "" : "";
                    if (entryName.Contains("AppleCLCD2", StringComparison.Ordinal) || entryName.Contains("IOMobileFramebufferShim", StringComparison.Ordinal))
                    {
                        using var attributes = Property<NSDictionary>(entry, attributesKey);
                        var product = attributes?.ObjectForKey(productKey) as NSDictionary;
                        framebuffer = product == null ? null : (
                            Number(product, vendorKey),
                            Number(product, productIdKey),
                            Number(product, serialKey)
                        );
                    }
                    else if (entryName.Contains("DCPAVServiceProxy", StringComparison.Ordinal) && framebuffer is { } identity)
                    {
                        using var location = Property<NSString>(entry, locationKey);
                        var service = location?.ToString() == "External" ? IOAVServiceCreateWithService(IntPtr.Zero, entry) : IntPtr.Zero;
                        if (service != IntPtr.Zero)
                        {
                            this.services.Add(service);
                            found.Add(new AvService(identity.Vendor, identity.Product, identity.Serial, service));
                        }
                        framebuffer = null;
                    }
                }
                finally
                {
                    IOObjectRelease(entry);
                }
            }
        }
        finally
        {
            IOObjectRelease(iterator);
        }
        return found;
    }

    static T? Property<T>(uint entry, NSString key) where T : NSObject
    {
        var value = IORegistryEntryCreateCFProperty(entry, key.Handle, IntPtr.Zero, 0);
        return value == IntPtr.Zero ? null : Runtime.GetNSObject<T>(value, owns: true);
    }

    static uint Number(NSDictionary dictionary, NSString key)
        => dictionary.ObjectForKey(key) is NSNumber n ? (uint)(n.UInt64Value & 0xFFFFFFFF) : 0;

    /// <summary>
    /// Asks the monitor for a VCP code's current and maximum values: "get VCP feature", sent twice as the
    /// tools that work with the most monitors do, then the eleven-byte reply. Tried a few times, since a
    /// busy monitor drops requests; null when it never answers sensibly.
    /// </summary>
    static (int Current, int Max)? Read(IntPtr service, byte code)
    {
        var request = stackalloc byte[4];
        request[0] = 0x82;
        request[1] = 0x01;
        request[2] = code;
        request[3] = (byte)(DestinationAddress ^ DdcHost ^ request[0] ^ request[1] ^ request[2]);
        var reply = stackalloc byte[11];

        for (var attempt = 0; attempt < ReadAttempts; attempt++)
        {
            if (Send(service, request, 4))
            {
                Thread.Sleep(50);
                new Span<byte>(reply, 11).Clear();
                if (IOAVServiceReadI2C(service, DdcChip, DdcHost, reply, 11) == 0 && IsReply(reply, code))
                {
                    var max = (reply[6] << 8) | reply[7];
                    var current = (reply[8] << 8) | reply[9];
                    if (max > 0)
                        return (Math.Min(current, max), max);
                }
            }
            Thread.Sleep(20);
        }
        return null;
    }

    /// <summary>A "VCP feature reply" for this code, with no error and a checksum that adds up.</summary>
    static bool IsReply(byte* reply, byte code)
    {
        var checksum = ReplyAddress;
        for (var i = 0; i < 10; i++)
            checksum ^= reply[i];
        return reply[2] == 0x02 && reply[3] == 0x00 && reply[4] == code && checksum == reply[10];
    }

    /// <summary>"Set VCP feature": the code and the new value, high byte first.</summary>
    static bool Write(IntPtr service, byte code, ushort value)
    {
        var request = stackalloc byte[6];
        request[0] = 0x84;
        request[1] = 0x03;
        request[2] = code;
        request[3] = (byte)(value >> 8);
        request[4] = (byte)(value & 0xFF);
        request[5] = (byte)(DestinationAddress ^ DdcHost ^ request[0] ^ request[1] ^ request[2] ^ request[3] ^ request[4]);
        return Send(service, request, 6);
    }

    /// <summary>Writes a request <see cref="WriteCycles"/> times, a moment apart. True when any of them went out.</summary>
    static bool Send(IntPtr service, byte* request, uint length)
    {
        var sent = false;
        for (var i = 0; i < WriteCycles; i++)
        {
            Thread.Sleep(10);
            sent |= IOAVServiceWriteI2C(service, DdcChip, DdcHost, request, length) == 0;
        }
        return sent;
    }

    void ReleaseServices()
    {
        foreach (var service in this.services)
            CFRelease(service);
        this.services.Clear();
    }

    public void Dispose()
    {
        lock (this.sync)
            this.ReleaseServices();
    }
}

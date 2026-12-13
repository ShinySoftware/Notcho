using System.Globalization;
using System.Runtime.InteropServices;
using Foundation;
using ObjCRuntime;
using Shiny;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// USB HID devices through IOKit: listed from the I/O Registry's <c>IOHIDDevice</c> entries, and written to as hidapi's
/// macOS backend does it (an <c>IOHIDDevice</c> made from the entry, opened without seizing it, and given an output report
/// with <c>IOHIDDeviceSetReport</c>), so the device stays usable by G HUB and anything else at the same time.
/// </summary>
/// <remarks>
/// Writing a vendor-defined report needs no permission: Input Monitoring (Privacy &amp; Security) is only asked for opening
/// keyboards and the like to read what's typed, and Notcho isn't sandboxed, so no USB entitlement is needed either.
/// A device's path is its registry entry id (<c>DevSrvsID:&lt;id&gt;</c>), as hidapi names it; it changes when it's plugged in again.
/// </remarks>
[Singleton]
sealed class MacHidDevices : IHidDevices
{
    const string IOKitLib = "/System/Library/Frameworks/IOKit.framework/IOKit";
    const string CoreFoundationLib = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    const string PathPrefix = "DevSrvsID:";
    const int OutputReport = 1;
    const int NotPrivileged = unchecked((int)0xE00002C1);
    const int NotPermitted = unchecked((int)0xE00002E2);
    const int ExclusiveAccess = unchecked((int)0xE00002C5);

    public bool IsSupported => true;

    public IReadOnlyList<HidDeviceInfo> Devices(ushort vendorId, ushort usagePage)
    {
        var devices = new List<HidDeviceInfo>();
        // Every HID device, a few dozen at most, each checked for the vendor: IOKit takes the matching dictionary's reference.
        var matching = IOServiceMatching("IOHIDDevice");
        if (matching == IntPtr.Zero || IOServiceGetMatchingServices(0, matching, out var iterator) != 0)
            return devices;
        try
        {
            for (var service = IOIteratorNext(iterator); service != 0; service = IOIteratorNext(iterator))
            {
                var device = Describe(service, vendorId, usagePage);
                if (device != null)
                    devices.Add(device);
                IOObjectRelease(service);
            }
        }
        finally
        {
            IOObjectRelease(iterator);
        }
        return devices;
    }

    /// <summary>The device a registry entry is, or null when it's another vendor's or has no collection on the usage page.</summary>
    static HidDeviceInfo? Describe(uint service, ushort vendorId, ushort usagePage)
    {
        if (Number(service, "VendorID") != vendorId || Number(service, "ProductID") is not { } productId)
            return null;
        if (!HasUsagePage(service, usagePage))
            return null;
        if (IORegistryEntryGetRegistryEntryID(service, out var entryId) != 0)
            return null;
        return new HidDeviceInfo(
            PathPrefix + entryId.ToString(CultureInfo.InvariantCulture),
            vendorId,
            (ushort)productId,
            NonEmpty(Text(service, "SerialNumber")),
            NonEmpty(Text(service, "Product")));
    }

    /// <summary>Whether one of the device's usage pairs, or its primary usage, is on the page; true when it says neither.</summary>
    static bool HasUsagePage(uint service, ushort usagePage)
    {
        using var pairs = Property(service, "DeviceUsagePairs") as NSArray;
        using var pageKey = new NSString("DeviceUsagePage");
        var pages = new List<long>();
        if (pairs != null)
        {
            for (nuint i = 0; i < pairs.Count; i++)
            {
                var pair = pairs.GetItem<NSDictionary>(i);
                if (pair?[pageKey] is NSNumber page)
                    pages.Add(page.Int64Value);
            }
        }
        if (Number(service, "PrimaryUsagePage") is { } primary)
            pages.Add(primary);
        return pages.Count == 0 || pages.Contains(usagePage);
    }

    public void Write(string path, ReadOnlySpan<byte> report)
    {
        if (!path.StartsWith(PathPrefix, StringComparison.Ordinal) || !UInt64.TryParse(path[PathPrefix.Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var entryId))
            throw new IOException($"No HID device at {path}");
        if (report.Length == 0)
            return;

        // IOServiceGetMatchingService takes the matching dictionary's reference.
        var service = IOServiceGetMatchingService(0, IORegistryEntryIDMatching(entryId));
        if (service == 0)
            throw new IOException("The device isn't plugged in");
        var device = IOHIDDeviceCreate(IntPtr.Zero, service);
        IOObjectRelease(service);
        if (device == IntPtr.Zero)
            throw new IOException("The device couldn't be opened");
        try
        {
            Check(IOHIDDeviceOpen(device, 0), "open");
            try
            {
                // As hidapi does: a numbered report goes whole, its id first, with the id given alongside.
                var bytes = report.ToArray();
                Check(IOHIDDeviceSetReport(device, OutputReport, bytes[0], bytes, bytes.Length), "write to");
            }
            finally
            {
                IOHIDDeviceClose(device, 0);
            }
        }
        finally
        {
            CFRelease(device);
        }
    }

    static void Check(int result, string doing)
    {
        if (result == NotPrivileged || result == NotPermitted)
            throw new UnauthorizedAccessException($"macOS won't let Notcho {doing} the device (0x{result:X8})");
        if (result == ExclusiveAccess)
            throw new IOException($"Another app has the device to itself (0x{result:X8})");
        if (result != 0)
            throw new IOException($"Couldn't {doing} the device (0x{result:X8})");
    }

    static NSObject? Property(uint service, string key)
    {
        using var name = new NSString(key);
        var value = IORegistryEntryCreateCFProperty(service, name.Handle, IntPtr.Zero, 0);
        return value == IntPtr.Zero ? null : Runtime.GetNSObject(value, owns: true);
    }

    static long? Number(uint service, string key)
    {
        using var value = Property(service, key);
        return value is NSNumber number ? number.Int64Value : null;
    }

    static string? Text(uint service, string key)
    {
        using var value = Property(service, key);
        return value is NSString text ? text.ToString() : null;
    }

    static string? NonEmpty(string? text) => String.IsNullOrWhiteSpace(text) ? null : text.Trim();

    [DllImport(IOKitLib)]
    static extern IntPtr IOServiceMatching(string name);

    [DllImport(IOKitLib)]
    static extern IntPtr IORegistryEntryIDMatching(ulong entryId);

    [DllImport(IOKitLib)]
    static extern int IOServiceGetMatchingServices(uint mainPort, IntPtr matching, out uint iterator);

    [DllImport(IOKitLib)]
    static extern uint IOServiceGetMatchingService(uint mainPort, IntPtr matching);

    [DllImport(IOKitLib)]
    static extern uint IOIteratorNext(uint iterator);

    [DllImport(IOKitLib)]
    static extern int IOObjectRelease(uint obj);

    [DllImport(IOKitLib)]
    static extern int IORegistryEntryGetRegistryEntryID(uint entry, out ulong entryId);

    [DllImport(IOKitLib)]
    static extern IntPtr IORegistryEntryCreateCFProperty(uint entry, IntPtr key, IntPtr allocator, uint options);

    [DllImport(IOKitLib)]
    static extern IntPtr IOHIDDeviceCreate(IntPtr allocator, uint service);

    [DllImport(IOKitLib)]
    static extern int IOHIDDeviceOpen(IntPtr device, uint options);

    [DllImport(IOKitLib)]
    static extern int IOHIDDeviceClose(IntPtr device, uint options);

    [DllImport(IOKitLib)]
    static extern int IOHIDDeviceSetReport(IntPtr device, int reportType, nint reportId, byte[] report, nint length);

    [DllImport(CoreFoundationLib)]
    static extern void CFRelease(IntPtr value);
}

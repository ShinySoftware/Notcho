using System.Runtime.InteropServices;
using Foundation;
using ObjCRuntime;
using Shiny;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>The internal battery, from IOKit's power sources (what the menu bar's battery reads).</summary>
[Singleton]
sealed class MacBattery : IBatteryReader
{
    const string IOKitLib = "/System/Library/Frameworks/IOKit.framework/IOKit";
    const string CoreFoundationLib = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    [DllImport(IOKitLib)]
    static extern IntPtr IOPSCopyPowerSourcesInfo();

    [DllImport(IOKitLib)]
    static extern IntPtr IOPSCopyPowerSourcesList(IntPtr blob);

    /// <summary>Not a copy: it belongs to the blob.</summary>
    [DllImport(IOKitLib)]
    static extern IntPtr IOPSGetPowerSourceDescription(IntPtr blob, IntPtr source);

    [DllImport(CoreFoundationLib)]
    static extern void CFRelease(IntPtr value);

    public BatteryReading? Read()
    {
        var blob = IOPSCopyPowerSourcesInfo();
        if (blob == IntPtr.Zero)
            return null;
        try
        {
            using var sources = Runtime.GetNSObject<NSArray>(IOPSCopyPowerSourcesList(blob), owns: true);
            var count = sources?.Count ?? 0;
            for (nuint i = 0; i < count; i++)
            {
                var description = Runtime.GetNSObject<NSDictionary>(IOPSGetPowerSourceDescription(blob, sources!.ValueAt(i)));
                var reading = description != null ? Battery(description) : null;
                if (reading != null)
                    return reading;
            }
            return null;
        }
        catch
        {
            return null;
        }
        finally
        {
            CFRelease(blob);
        }
    }

    /// <summary>The source as a battery reading, or null when it isn't the internal battery.</summary>
    static BatteryReading? Battery(NSDictionary description)
    {
        if ((description["Type"] as NSString)?.ToString() != "InternalBattery")
            return null;

        var current = (description["Current Capacity"] as NSNumber)?.DoubleValue ?? 0;
        var max = (description["Max Capacity"] as NSNumber)?.DoubleValue ?? 0;
        if (max <= 0)
            return null;

        var charging = (description["Is Charging"] as NSNumber)?.BoolValue ?? false;
        var onPower = (description["Power Source State"] as NSString)?.ToString() == "AC Power";
        return new BatteryReading(100 * current / max, charging, onPower);
    }
}

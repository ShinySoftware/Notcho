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

    [DllImport(IOKitLib)]
    static extern unsafe IntPtr IOPSNotificationCreateRunLoopSource(delegate* unmanaged<IntPtr, void> callback, IntPtr context);

    [DllImport(CoreFoundationLib)]
    static extern IntPtr CFRunLoopGetMain();

    [DllImport(CoreFoundationLib)]
    static extern void CFRunLoopAddSource(IntPtr runLoop, IntPtr source, IntPtr mode);

    /// <summary>The reader hearing IOKit's notifications, for the unmanaged callback.</summary>
    static MacBattery? current;

    EventHandler? changed;
    IntPtr source;

    /// <summary>
    /// IOKit's power source notification, on the main run loop: it comes when the charge, charging or the power source
    /// changes. Listened for from the first subscriber on, for the app's life.
    /// </summary>
    public event EventHandler? Changed
    {
        add
        {
            this.changed += value;
            this.Listen();
        }
        remove => this.changed -= value;
    }

    unsafe void Listen()
    {
        if (this.source != IntPtr.Zero)
            return;
        current = this;
        this.source = IOPSNotificationCreateRunLoopSource(&OnPowerChanged, IntPtr.Zero);
        if (this.source != IntPtr.Zero)
        {
            using var mode = new NSString("kCFRunLoopDefaultMode");
            CFRunLoopAddSource(CFRunLoopGetMain(), this.source, mode.Handle);
        }
    }

    [UnmanagedCallersOnly]
    static void OnPowerChanged(IntPtr context)
    {
        try
        {
            current?.changed?.Invoke(current, EventArgs.Empty);
        }
        catch
        {
            // Nothing may escape into IOKit.
        }
    }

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

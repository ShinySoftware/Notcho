using System.Runtime.InteropServices;
using Shiny;
using Notcho.Platform;

namespace Notcho.Windows;

/// <summary>
/// The laptop panel's brightness through WMI (root\WMI), the same provider the brightness keys and the
/// quick settings slider drive. Desktop monitors don't expose it, so there it is null and unobserved. WMI is reached
/// through <see cref="Wmi"/>, which runs under NativeAOT, as System.Management doesn't.
/// </summary>
[Singleton]
sealed class WindowsBrightnessControl : IBrightnessControl, IDisposable
{
    const string Scope = @"root\WMI";
    /// <summary>
    /// How long a query that found no panel is believed. The host polls an unobserved brightness every second, and on a
    /// desktop every one of those would be a WMI query on the main thread for nothing; a laptop whose lid was shut (its
    /// panel inactive) is found again within this long of opening it.
    /// </summary>
    static readonly TimeSpan NoPanelFor = TimeSpan.FromMinutes(1);
    IDisposable? watcher;
    DateTime noPanelUntil = DateTime.MinValue;

    public float? Brightness
    {
        get
        {
            if (DateTime.UtcNow < this.noPanelUntil)
                return null;

            float? brightness = null;
            try
            {
                var monitors = Wmi.Query(Scope, "SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active=True", "CurrentBrightness");
                if (monitors.Select(m => m.GetValueOrDefault("CurrentBrightness")).FirstOrDefault(v => v != null) is { } current)
                    brightness = Convert.ToByte(current) / 100f;
            }
            catch (COMException) { }
            catch (UnauthorizedAccessException) { }

            if (brightness == null)
                this.noPanelUntil = DateTime.UtcNow + NoPanelFor;
            return brightness;
        }
    }

    public void SetBrightness(float value)
    {
        var percent = (byte)Math.Round(Math.Clamp(value, 0f, 1f) * 100);
        try
        {
            Wmi.Invoke(
                Scope,
                "WmiMonitorBrightnessMethods",
                "SELECT __PATH FROM WmiMonitorBrightnessMethods WHERE Active=True",
                "WmiSetBrightness",
                ("Timeout", ComInterop.Variant.FromInt32(1)),
                ("Brightness", ComInterop.Variant.FromByte(percent)));
        }
        catch (COMException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>WmiMonitorBrightnessEvent fires for the keys, the slider and adaptive brightness alike.</summary>
    public bool Observe(Action onChange)
    {
        if (this.Brightness == null)
            return false;

        try
        {
            this.watcher = Wmi.Watch(Scope, "SELECT * FROM WmiMonitorBrightnessEvent", onChange);
            return true;
        }
        catch (COMException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    public void Dispose()
    {
        this.watcher?.Dispose();
    }
}

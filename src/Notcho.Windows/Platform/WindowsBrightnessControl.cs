using System.Management;
using Shiny;
using Notcho.Platform;

namespace Notcho.Windows;

/// <summary>
/// The laptop panel's brightness through WMI (root\WMI), the same provider the brightness keys and the
/// quick settings slider drive. Desktop monitors don't expose it, so there it is null and unobserved.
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
    ManagementEventWatcher? watcher;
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
                using var searcher = new ManagementObjectSearcher(Scope, "SELECT CurrentBrightness FROM WmiMonitorBrightness WHERE Active=True");
                // The collection and every object in it are COM objects: all let go of, not only the one read.
                using var results = searcher.Get();
                foreach (var monitor in results)
                {
                    using (monitor)
                        brightness ??= Convert.ToByte(monitor["CurrentBrightness"]) / 100f;
                }
            }
            catch (ManagementException) { }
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
            using var searcher = new ManagementObjectSearcher(Scope, "SELECT * FROM WmiMonitorBrightnessMethods WHERE Active=True");
            using var results = searcher.Get();
            foreach (ManagementObject monitor in results)
            {
                using (monitor)
                    monitor.InvokeMethod("WmiSetBrightness", [(uint)1, percent]);
            }
        }
        catch (ManagementException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>WmiMonitorBrightnessEvent fires for the keys, the slider and adaptive brightness alike.</summary>
    public bool Observe(Action onChange)
    {
        if (this.Brightness == null)
            return false;

        try
        {
            this.watcher = new ManagementEventWatcher(new ManagementScope(Scope), new EventQuery("SELECT * FROM WmiMonitorBrightnessEvent"));
            this.watcher.EventArrived += (_, _) => onChange();
            this.watcher.Start();
            return true;
        }
        catch (ManagementException)
        {
            this.watcher?.Dispose();
            this.watcher = null;
            return false;
        }
    }

    public void Dispose()
    {
        this.watcher?.Stop();
        this.watcher?.Dispose();
    }
}

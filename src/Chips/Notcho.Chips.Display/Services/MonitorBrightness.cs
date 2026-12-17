using Notcho.Chips;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// The controls bar's brightness slider on the monitors themselves, when there's no built-in panel to set (a MacBook
/// with its lid closed, a desktop Mac, a PC with only external monitors): every monitor whose brightness the Display
/// tab can set, through <see cref="DisplayService"/>, so the slider and the tab write over the same queue and never
/// talk to a monitor at once. The main monitor's reading is the slider's.
/// </summary>
sealed class MonitorBrightness(DisplayService display, SystemControlsService system) : IMonitorBrightness, IChipLifecycle
{
    public float? Brightness
    {
        get
        {
            var settable = this.Settable().ToList();
            var main = settable.FirstOrDefault(m => m.Info.IsPrimary) ?? settable.FirstOrDefault();
            return main?.Brightness;
        }
    }

    public void SetBrightness(float value)
    {
        foreach (var monitor in this.Settable())
            display.SetBrightness(monitor, value);
    }

    /// <summary>
    /// Hands the slider over to the monitors, and reads them once (off the main thread) when there's no panel, so the
    /// slider has a value without the Display tab being opened first.
    /// </summary>
    public Task StartAsync(CancellationToken ct)
    {
        system.UseMonitors(this);
        if (system.DisplayBrightness == null)
            display.Refresh();
        return Task.CompletedTask;
    }

    IEnumerable<MonitorState> Settable() => display.Monitors.Where(m => m.Info.Brightness == BrightnessVia.Monitor && m.Brightness != null);
}

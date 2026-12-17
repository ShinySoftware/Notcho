namespace Notcho.Platform;

/// <summary>
/// The monitors' own brightness, set over their cable (DDC) as the Display tab does, for the controls bar's slider when
/// there's no built-in panel to set: a MacBook with its lid closed, a desktop Mac, a PC with only external monitors.
/// Given to <see cref="Services.SystemControlsService.UseMonitors"/> by the Display chip, so the SDK never knows the chip.
/// </summary>
public interface IMonitorBrightness
{
    /// <summary>The main monitor's brightness as last read or set, 0 to 1; null while there's none that can be set.</summary>
    float? Brightness { get; }

    /// <summary>Sets every monitor that can be set to this brightness, off the main thread and a drag's values run together.</summary>
    void SetBrightness(float value);
}

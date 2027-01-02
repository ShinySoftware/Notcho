namespace Notcho.Platform;

/// <summary>
/// The display's warmer colours at night (a Mac's Night Shift), turned on and off by an action
/// (<c>display.nightshift</c>). Only a Mac's: Windows' Night light has no setting an app may change, and Linux desktops
/// each keep their own.
/// </summary>
public interface INightShift
{
    /// <summary>The displays here can be made warmer.</summary>
    bool IsSupported { get; }

    /// <summary>It's on now, by hand or by its schedule.</summary>
    bool IsOn { get; }

    /// <summary>Turns it on or off until its schedule next changes it, as Control Centre's switch does.</summary>
    void Set(bool on);
}

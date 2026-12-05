namespace Notcho.Platform;

/// <summary>How a monitor's brightness can be changed, if at all.</summary>
public enum BrightnessVia
{
    /// <summary>It can't be, from here.</summary>
    None,

    /// <summary>
    /// The built-in panel's own control (<see cref="IBrightnessControl"/>), the one the brightness keys and
    /// the controls bar move. Changed through <see cref="Services.SystemControlsService"/>, so a drag
    /// doesn't also pop the brightness HUD.
    /// </summary>
    System,

    /// <summary>The monitor itself, over DDC/CI, through <see cref="IDisplayControls"/>.</summary>
    Monitor
}

/// <summary>A resolution a monitor can be set to.</summary>
/// <param name="Width">Across in points: how big things look. The same as <paramref name="PixelWidth"/> except on a HiDPI (Retina) mode.</param>
/// <param name="Height">Down in points.</param>
/// <param name="PixelWidth">Across in pixels, as the panel draws it.</param>
/// <param name="PixelHeight">Down in pixels.</param>
/// <param name="RefreshRate">In hertz, or 0 when the platform doesn't say (most built-in panels on macOS).</param>
/// <param name="IsCurrent">The monitor is in this mode now.</param>
/// <param name="IsNative">The panel's own pixel size, drawn one to one (or two to one, on HiDPI).</param>
/// <param name="IsDefault">The mode the system picks for the monitor by default.</param>
public sealed record DisplayMode(int Width, int Height, int PixelWidth, int PixelHeight, double RefreshRate, bool IsCurrent, bool IsNative, bool IsDefault)
{
    /// <summary>Drawn with more than one pixel per point.</summary>
    public bool IsHiDpi => this.PixelWidth > this.Width;

    /// <summary>The same mode, whether or not either is the current one.</summary>
    public bool SameAs(DisplayMode other)
        => this.Width == other.Width &&
           this.Height == other.Height &&
           this.PixelWidth == other.PixelWidth &&
           this.PixelHeight == other.PixelHeight &&
           Math.Abs(this.RefreshRate - other.RefreshRate) < 0.5;
}

/// <summary>A connected monitor, and what can be changed on it.</summary>
/// <param name="Id">
/// The same id <c>NotchDisplay.Id</c> gives the display where the platform can tell (macOS: vendor, model and
/// serial; Windows: <c>\\.\DISPLAY1</c>; Linux: the connector), so the name the notch uses can be shown.
/// </param>
/// <param name="Name">What to call it when the notch's own list doesn't have it.</param>
/// <param name="IsBuiltIn">A laptop's own panel.</param>
/// <param name="Brightness">How its brightness can be changed.</param>
/// <param name="CanControlContrast">Its contrast can be read and set over DDC/CI.</param>
/// <param name="BrightnessReading">Its brightness, 0..1, as read while finding out what it answers to; null for <see cref="BrightnessVia.System"/>, which is read where it lives.</param>
/// <param name="ContrastReading">Its contrast, 0..1, as read alongside.</param>
/// <param name="BrightnessNote">Why brightness can't be changed, when it can't: shown in its place.</param>
/// <param name="ContrastNote">Why contrast can't be changed, when it can't.</param>
/// <param name="Modes">Every mode it offers; <see cref="Services.DisplayService"/> picks the sensible ones to show.</param>
/// <param name="ResolutionNote">Why resolution can't be changed, when <paramref name="Modes"/> is empty.</param>
/// <param name="IsVirtual">One of Notcho's virtual displays (see <see cref="IVirtualDisplays"/>): its size changes by making it again, never through <see cref="IDisplayControls.SetMode"/>.</param>
public sealed record MonitorInfo(
    string Id,
    string Name,
    bool IsBuiltIn,
    bool IsPrimary,
    BrightnessVia Brightness,
    bool CanControlContrast,
    float? BrightnessReading,
    float? ContrastReading,
    string? BrightnessNote,
    string? ContrastNote,
    IReadOnlyList<DisplayMode> Modes,
    string? ResolutionNote,
    bool IsVirtual = false)
{
    public bool CanControlBrightness => this.Brightness != BrightnessVia.None;

    public bool CanChangeResolution => this.Modes.Count > 1;
}

/// <summary>
/// Brightness, contrast and resolution for every connected monitor. DDC/CI is slow (tens to hundreds of
/// milliseconds a request, and a monitor that doesn't answer takes longer to give up on), so every member
/// may block: <see cref="Services.DisplayService"/> only ever calls them off the main thread, and one at a
/// time. None of them touches UI.
/// </summary>
public interface IDisplayControls
{
    /// <summary>
    /// The connected monitors, the primary first, with what each one answers to and its brightness and
    /// contrast as they are. Probes DDC/CI, so it's slow.
    /// </summary>
    IReadOnlyList<MonitorInfo> GetMonitors();

    /// <summary>Sets a monitor's own brightness over DDC/CI, 0..1. False when it couldn't be sent.</summary>
    bool SetBrightness(string id, float value);

    /// <summary>Sets a monitor's contrast over DDC/CI, 0..1. False when it couldn't be sent.</summary>
    bool SetContrast(string id, float value);

    /// <summary>
    /// Changes a monitor's resolution. A trial isn't saved, so it doesn't outlive the session (on macOS, it
    /// doesn't outlive the app); <paramref name="keep"/> saves it as the monitor's resolution.
    /// </summary>
    bool SetMode(string id, DisplayMode mode, bool keep);

    /// <summary>
    /// A mode set without <c>keep</c> ends with the app, a crash included (macOS's app-only configuration).
    /// Elsewhere it lasts the session, so whatever sets one must note how to put it back.
    /// </summary>
    bool ModesEndWithApp => false;
}

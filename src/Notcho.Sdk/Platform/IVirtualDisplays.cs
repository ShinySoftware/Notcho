namespace Notcho.Platform;

/// <summary>
/// A virtual display to make: a monitor that isn't there, at a size picked in the Display tab.
/// </summary>
/// <param name="Serial">Its own number, the same every time it's made, so the system remembers where it was arranged.</param>
/// <param name="Width">Across in points: how big things look on it.</param>
/// <param name="Height">Down in points.</param>
/// <param name="HiDpi">Drawn at two pixels a point, as a Retina display is (only where <see cref="VirtualDisplayAbilities.HiDpiSizes"/> offers its size).</param>
public sealed record VirtualDisplaySpec(uint Serial, int Width, int Height, bool HiDpi)
{
    /// <summary>Across in pixels.</summary>
    public int PixelWidth => this.HiDpi ? this.Width * 2 : this.Width;

    /// <summary>Down in pixels.</summary>
    public int PixelHeight => this.HiDpi ? this.Height * 2 : this.Height;
}

/// <summary>What a platform's virtual displays can be.</summary>
/// <param name="MaxWidth">The widest it'll make, in pixels.</param>
/// <param name="MaxHeight">The tallest, in pixels.</param>
/// <param name="HiDpiSizes">The sizes (in points) it can make HiDPI; empty when none.</param>
/// <param name="MaxCount">How many it can have at once: Windows' driver is set up with a fixed number of outputs.</param>
public sealed record VirtualDisplayAbilities(int MaxWidth, int MaxHeight, IReadOnlyList<(int Width, int Height)> HiDpiSizes, int MaxCount = int.MaxValue);

/// <summary>
/// Something a platform needs done once before it can make virtual displays, said on the Display tab: Windows needs a
/// display driver installed, which asks for administrator rights.
/// </summary>
/// <param name="Reason">What's missing, in a sentence.</param>
/// <param name="Action">The button that sees to it ("Install Driver"); null when Notcho can't, and the reason says what to do.</param>
public sealed record VirtualDisplaySetup(string Reason, string? Action);

/// <summary>
/// Virtual displays, one implementation per head that has them: macOS (CoreGraphics' private classes), Windows (an
/// indirect display driver, installed once) and Linux (the desktop portal's virtual screen casts, on Wayland). Called
/// on the main thread. How long a display lives is the platform's (<see cref="OutlivesNotcho"/>).
/// </summary>
public interface IVirtualDisplays
{
    /// <summary>This system can make them (the classes, the session or the driver they need can be had).</summary>
    bool IsSupported { get; }

    VirtualDisplayAbilities Abilities { get; }

    /// <summary>What has to be done before one can be made (Windows' driver), read again each time the tab is; null when nothing.</summary>
    VirtualDisplaySetup? SetupNeeded => null;

    /// <summary>Does what <see cref="SetupNeeded"/> says. Throws, with a reason to show, when it can't; cancelled when the person said no.</summary>
    Task InstallAsync() => Task.CompletedTask;

    /// <summary>
    /// A display stays when Notcho quits or crashes (Windows' do), so Notcho keeps a record of the ones it made, takes
    /// them away at quit and takes away what a crash left at the next start. On a Mac and on Linux they go with Notcho.
    /// </summary>
    bool OutlivesNotcho => false;

    /// <summary>
    /// The display shows up in <see cref="IDisplayControls.GetMonitors"/>. Linux's don't (the monitors there are the
    /// graphics card's connectors), so their cards show without waiting for one.
    /// </summary>
    bool ListedAsMonitor => true;

    /// <summary>The id <see cref="IDisplayControls"/> will list the display under (<see cref="MonitorInfo.Id"/>), so its card can be found.</summary>
    string MonitorId(VirtualDisplaySpec spec);

    /// <summary>Makes the display. Throws, with a reason to show, when the system won't; cancelled when the person said no.</summary>
    Task CreateAsync(VirtualDisplaySpec spec);

    /// <summary>
    /// Changes a display's size where it is, keeping its windows on it. False when the platform can only make it
    /// again at the new size (a Mac can't change a virtual display's mode).
    /// </summary>
    Task<bool> ResizeAsync(VirtualDisplaySpec spec) => Task.FromResult(false);

    /// <summary>Takes the display away. Nothing happens when there's none with that serial.</summary>
    Task RemoveAsync(uint serial);

    /// <summary>
    /// Takes away displays a crash left (see <see cref="OutlivesNotcho"/>), as they were recorded; ones no longer
    /// there are skipped.
    /// </summary>
    async Task RemoveLeftoversAsync(IReadOnlyList<VirtualDisplaySpec> leftovers)
    {
        foreach (var leftover in leftovers)
            await this.RemoveAsync(leftover.Serial);
    }

    /// <summary>What the system made, when it isn't what was asked for (a desktop that picks its own size); null when it is.</summary>
    string? Note(uint serial) => null;

    /// <summary>A window showing the display live. It shows at once; dispose it to close it.</summary>
    IVirtualDisplayWindow OpenWindow(VirtualDisplaySpec spec);

    /// <summary>
    /// The system took a display away on its own, by serial: the desktop ended its screen cast, the driver restarted,
    /// or it was turned off in the system's settings. Raised on any thread.
    /// </summary>
    event EventHandler<uint>? Ended
    {
        add { }
        remove { }
    }
}

/// <summary>A virtual display shown in a window of its own. Called on the main thread.</summary>
public interface IVirtualDisplayWindow : IAsyncDisposable
{
    /// <summary>Floats over every other window, on every Space and over full-screen apps.</summary>
    bool KeepOnTop { get; set; }

    void Resize(AirPlayWindowSize size);

    /// <summary>Why the display can't be shown (Screen Recording isn't allowed, say); null while it is.</summary>
    string? Problem { get; }

    /// <summary>The person closed the window. The display stays.</summary>
    event EventHandler? Closed;

    /// <summary>It started showing, or couldn't. Raised on the main thread.</summary>
    event EventHandler? Changed;
}

/// <summary>How big a device's window is, from the AirPlay tab.</summary>
public enum AirPlayWindowSize
{
    /// <summary>As big as fits on the screen it's on.</summary>
    Fit,

    /// <summary>Half the device's pixels.</summary>
    Half,

    /// <summary>One of the device's pixels to one of the screen's.</summary>
    Actual
}

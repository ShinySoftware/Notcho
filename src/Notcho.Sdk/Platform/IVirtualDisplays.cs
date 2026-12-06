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
public sealed record VirtualDisplayAbilities(int MaxWidth, int MaxHeight, IReadOnlyList<(int Width, int Height)> HiDpiSizes);

/// <summary>
/// Virtual displays, one implementation per head that has them (macOS for now): made and removed on the main
/// thread. A display lives until it's removed, or until Notcho quits.
/// </summary>
public interface IVirtualDisplays
{
    /// <summary>This system can make them (the classes they need are there).</summary>
    bool IsSupported { get; }

    VirtualDisplayAbilities Abilities { get; }

    /// <summary>The id <see cref="IDisplayControls"/> will list the display under (<see cref="MonitorInfo.Id"/>), so its card can be found.</summary>
    string MonitorId(VirtualDisplaySpec spec);

    /// <summary>Makes the display. Throws, with a reason to show, when the system won't.</summary>
    void Create(VirtualDisplaySpec spec);

    /// <summary>Takes the display away. Nothing happens when there's none with that serial.</summary>
    void Remove(uint serial);

    /// <summary>A window showing the display live. It shows at once; dispose it to close it.</summary>
    IVirtualDisplayWindow OpenWindow(VirtualDisplaySpec spec);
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

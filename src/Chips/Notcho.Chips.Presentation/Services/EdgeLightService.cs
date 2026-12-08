using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// The edge light, lit only by presentation mode: Notcho's own, drawn by the head (macOS, Windows, Linux under X11), in
/// the look from the settings; a change to the look while it's on shows at once. On a Mac with an Edge Light of its own
/// (see <see cref="ISystemEdgeLight"/>), ours steps aside while the Mac's is showing and comes back when it stops: two
/// glows round the screen would be one too many.
/// </summary>
/// <remarks>Registered as itself: Shiny's generator would otherwise register it only by its interfaces.</remarks>
[Singleton(AsSelf = true)]
public sealed class EdgeLightService : IDisposable
{
    /// <summary>How much a brighter or dimmer key moves the brightness.</summary>
    public const double Step = 0.15;

    /// <summary>How often the Mac's is looked at while ours is wanted: nothing says when it starts or stops showing.</summary>
    static readonly TimeSpan WatchInterval = TimeSpan.FromSeconds(1);

    readonly IEdgeLight? drawn;
    readonly ISystemEdgeLight? system;
    readonly DesktopSettings settings;
    readonly IDispatcher dispatcher;
    readonly Lock gate = new();
    Timer? watch;
    /// <summary>Ours is on screen now.</summary>
    bool shown;

    public EdgeLightService(IEnumerable<IEdgeLight> drawn, IEnumerable<ISystemEdgeLight> system, DesktopSettings settings, IDispatcher dispatcher)
    {
        this.dispatcher = dispatcher;
        this.drawn = drawn.FirstOrDefault();
        this.system = system.FirstOrDefault();
        this.settings = settings;
        settings.Changed += (_, key) =>
        {
            if (key.StartsWith("EdgeLight", StringComparison.Ordinal))
                this.Apply(restyle: true);
        };
    }

    /// <summary>This head draws one (none under Wayland).</summary>
    public bool IsAvailable => this.drawn != null;

    /// <summary>The computer has an Edge Light of its own (a Mac on macOS 26.2 or later): ours steps aside while it shows.</summary>
    public bool HasSystemLight => this.system?.IsSupported == true;

    /// <summary>Presentation mode wants it on.</summary>
    public bool IsOn { get; private set; }

    /// <summary>Wanted, but the Mac's own is showing, so ours is off.</summary>
    public bool SteppedAside => this.IsOn && !this.shown;

    /// <summary>How it looks now, from the settings.</summary>
    public EdgeLightLook Look => new EdgeLightLook(this.settings.EdgeLightBrightness, this.settings.EdgeLightWarmth, this.settings.EdgeLightWidth, this.settings.EdgeLightAllDisplays).Clamped();

    /// <summary>Turned on or off, or stepped aside or back. On the main thread.</summary>
    public event EventHandler? Changed;

    /// <summary>On or off: presentation mode's alone to call.</summary>
    public void Set(bool on)
    {
        if (this.drawn == null || on == this.IsOn)
            return;
        this.IsOn = on;
        lock (this.gate)
        {
            this.watch?.Dispose();
            this.watch = on && this.system != null ? new Timer(_ => this.Apply(restyle: false), null, WatchInterval, WatchInterval) : null;
        }
        this.Apply(restyle: false);
        this.RaiseChanged();
    }

    /// <summary>Opens the Mac's own Edge Light menu (Control Center's Video Effects), on a Mac with one.</summary>
    public void ShowSystemControls() => this.system?.ShowControls();

    /// <summary>Brighter (or dimmer, for a negative step). Shown at once if it's on; never turns it on.</summary>
    public void Nudge(double by) => this.settings.EdgeLightBrightness = Math.Round(this.settings.EdgeLightBrightness + by, 2);

    /// <summary>
    /// Ours shown when it's wanted and the Mac's isn't showing, hidden otherwise; <paramref name="restyle"/> draws a shown
    /// one again in the look as it is now.
    /// </summary>
    void Apply(bool restyle)
    {
        if (this.drawn is not { } light)
            return;

        bool changed;
        lock (this.gate)
        {
            var show = this.IsOn && this.system?.IsActive != true;
            changed = show != this.shown;
            this.shown = show;
            if (show && (changed || restyle))
                light.Show(this.Look);
            else if (!show && changed)
                light.Hide();
        }
        // Stepping aside or back while it's wanted: the deck key's state and the tab follow.
        if (changed && this.IsOn)
            this.RaiseChanged();
    }

    /// <summary>
    /// On the main thread, whoever asked: the watch's timer runs on the thread pool, and what listens (the deck, the
    /// tab) touches the UI.
    /// </summary>
    void RaiseChanged()
    {
        if (this.dispatcher.IsDispatchRequired)
            this.dispatcher.Dispatch(() => this.Changed?.Invoke(this, EventArgs.Empty));
        else
            this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        lock (this.gate)
        {
            this.watch?.Dispose();
            this.watch = null;
        }
    }
}

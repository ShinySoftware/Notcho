using Shiny;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// Virtual displays: monitors that aren't there, made at a size picked in the Display tab, for screen sharing a
/// clean desktop (shown in a window) or as extra workspace. Adds, resizes and removes them through
/// <see cref="IVirtualDisplays"/>, remembers them (<see cref="DisplaySettings.VirtualDisplays"/>) and makes them again
/// when Notcho starts, opens their windows, and asks <see cref="DisplayService"/> to read the monitors again after
/// each change so their cards appear. Everything here is on the main thread.
/// </summary>
/// <remarks>
/// A size is changed by making the display again at the new size, with the same serial: on macOS a virtual
/// display's mode can't be changed once it's made.
/// </remarks>
[Singleton]
public sealed class VirtualDisplayService
{
    /// <summary>A new display takes a moment to settle before the monitors are read again.</summary>
    static readonly TimeSpan Settle = TimeSpan.FromSeconds(1.5);

    readonly DisplaySettings settings;
    readonly IVirtualDisplays? platform;
    readonly DisplayService display;
    readonly IDispatcher dispatcher;
    readonly VirtualDisplayServiceLocalized l;
    readonly List<VirtualDisplaySpec> alive = [];
    readonly Dictionary<uint, IVirtualDisplayWindow> windows = [];

    public VirtualDisplayService(DisplaySettings settings, IEnumerable<IVirtualDisplays> platform, DisplayService display, IDispatcher dispatcher, Notcho.Services.VirtualDisplayServiceLocalized l)
    {
        this.settings = settings;
        this.platform = platform.FirstOrDefault();
        this.display = display;
        this.dispatcher = dispatcher;
        this.l = l;
    }

    /// <summary>A display was added, resized or removed, a window opened or closed, or something went wrong.</summary>
    public event EventHandler? Changed;

    /// <summary>This system can make virtual displays.</summary>
    public bool IsSupported => this.platform?.IsSupported == true;

    public VirtualDisplayAbilities Abilities => this.platform?.Abilities ?? new VirtualDisplayAbilities(0, 0, []);

    /// <summary>The virtual displays there now, oldest first.</summary>
    public IReadOnlyList<VirtualDisplaySpec> Displays => this.alive.ToList();

    /// <summary>What went wrong last, to say on the tab; null when nothing has.</summary>
    public string? Problem { get; private set; }

    /// <summary>Makes the remembered displays again, when Settings has that on. Once, as Notcho starts.</summary>
    public void Start()
    {
        if (!this.IsSupported)
            return;
        if (!this.settings.VirtualDisplaysBringBack)
        {
            this.settings.VirtualDisplays = [];
            return;
        }

        foreach (var spec in VirtualDisplayPlan.Load(this.settings.VirtualDisplays))
            this.TryCreate(spec);
        this.Save();
        if (this.alive.Count > 0)
            this.RefreshSoon();
        this.Raise();
    }

    /// <summary>The virtual display listed under this monitor id, if it's one of ours.</summary>
    public VirtualDisplaySpec? Find(string monitorId)
        => this.platform == null ? null : this.alive.FirstOrDefault(d => this.platform.MonitorId(d) == monitorId);

    /// <summary>Makes a new virtual display at a size the platform offers.</summary>
    public void Add(int width, int height, bool hiDpi)
    {
        if (!this.IsSupported)
            return;
        this.Problem = null;
        if (!VirtualDisplayPlan.CanMake(this.Abilities, width, height, hiDpi))
        {
            this.Problem = this.l.SizeNotOffered;
            this.Raise();
            return;
        }

        var spec = new VirtualDisplaySpec(VirtualDisplayPlan.NextSerial(this.alive), width, height, hiDpi);
        if (this.TryCreate(spec))
        {
            this.Save();
            this.RefreshSoon();
        }
        this.Raise();
    }

    /// <summary>Makes the display again at a new size, keeping its serial (and so where it's arranged); its window comes back with it.</summary>
    public async Task ResizeAsync(uint serial, int width, int height, bool hiDpi)
    {
        if (this.alive.FirstOrDefault(d => d.Serial == serial) is not { } old)
            return;
        this.Problem = null;
        if (!VirtualDisplayPlan.CanMake(this.Abilities, width, height, hiDpi))
        {
            this.Problem = this.l.SizeNotOffered;
            this.Raise();
            return;
        }

        var hadWindow = this.windows.ContainsKey(serial);
        // Out of the list before the first await, so a second resize meanwhile finds nothing to do.
        var index = this.alive.IndexOf(old);
        this.alive.Remove(old);
        await this.HideWindowAsync(serial);
        this.platform!.Remove(serial);

        var resized = old with { Width = width, Height = height, HiDpi = hiDpi };
        // Made again as it was when the new size won't take, so a failed resize doesn't lose the display.
        var made = this.TryCreate(resized, index) || this.TryCreate(old, index, quiet: true);
        this.Save();
        this.RefreshSoon();
        this.Raise();
        if (made && hadWindow)
            this.dispatcher.DispatchDelayed(Settle, () => this.ShowWindow(serial));
    }

    /// <summary>Takes the display away, and its window with it.</summary>
    public async Task RemoveAsync(uint serial)
    {
        if (this.alive.FirstOrDefault(d => d.Serial == serial) is not { } spec)
            return;
        this.Problem = null;
        this.alive.Remove(spec);
        await this.HideWindowAsync(serial);
        this.platform!.Remove(serial);
        this.Save();
        this.RefreshSoon();
        this.Raise();
    }

    /// <summary>Its window is open.</summary>
    public bool HasWindow(uint serial) => this.windows.ContainsKey(serial);

    /// <summary>The window's problem (Screen Recording not allowed, say), when it has one.</summary>
    public string? WindowProblem(uint serial) => this.windows.TryGetValue(serial, out var window) ? window.Problem : null;

    public bool IsOnTop(uint serial) => this.windows.TryGetValue(serial, out var window) && window.KeepOnTop;

    /// <summary>Opens a window showing the display live.</summary>
    public void ShowWindow(uint serial)
    {
        if (this.windows.ContainsKey(serial) || this.alive.FirstOrDefault(d => d.Serial == serial) is not { } spec)
            return;
        try
        {
            var window = this.platform!.OpenWindow(spec);
            window.KeepOnTop = this.settings.VirtualDisplayKeepOnTop;
            window.Closed += (_, _) =>
            {
                if (this.windows.Remove(serial))
                    _ = window.DisposeAsync().AsTask();
                this.Raise();
            };
            window.Changed += (_, _) => this.Raise();
            this.windows[serial] = window;
        }
        catch (Exception ex)
        {
            this.Problem = this.l.CouldntShowFormat(ex.Message);
        }
        this.Raise();
    }

    public async Task HideWindowAsync(uint serial)
    {
        if (!this.windows.Remove(serial, out var window))
            return;
        await window.DisposeAsync();
        this.Raise();
    }

    /// <summary>Floats the window over everything, or doesn't; new windows do the same from now on.</summary>
    public void ToggleOnTop(uint serial)
    {
        if (!this.windows.TryGetValue(serial, out var window))
            return;
        window.KeepOnTop = !window.KeepOnTop;
        this.settings.VirtualDisplayKeepOnTop = window.KeepOnTop;
        this.Raise();
    }

    public void ResizeWindow(uint serial, AirPlayWindowSize size)
    {
        if (this.windows.TryGetValue(serial, out var window))
            window.Resize(size);
    }

    /// <summary>Whether the displays are made again when Notcho starts.</summary>
    public bool BringBack
    {
        get => this.settings.VirtualDisplaysBringBack;
        set
        {
            this.settings.VirtualDisplaysBringBack = value;
            this.Raise();
        }
    }

    bool TryCreate(VirtualDisplaySpec spec, int index = -1, bool quiet = false)
    {
        try
        {
            this.platform!.Create(spec);
        }
        catch (Exception ex)
        {
            if (!quiet)
                this.Problem = this.l.CouldntMakeFormat(VirtualDisplayPlan.Describe(spec), ex.Message);
            return false;
        }
        if (index >= 0 && index <= this.alive.Count)
            this.alive.Insert(index, spec);
        else
            this.alive.Add(spec);
        return true;
    }

    void Save() => this.settings.VirtualDisplays = this.alive.Select(VirtualDisplayPlan.Serialize).ToList();

    void RefreshSoon() => this.dispatcher.DispatchDelayed(Settle, this.display.Refresh);

    void Raise() => this.Changed?.Invoke(this, EventArgs.Empty);
}

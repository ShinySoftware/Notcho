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
/// <para>
/// A size is changed where the display is when the platform can (Windows), and otherwise by making the display again
/// at the new size, with the same serial: on macOS a virtual display's mode can't be changed once it's made.
/// </para>
/// <para>
/// Where a display outlives Notcho (Windows), the ones alive are recorded (<see cref="DisplaySettings.VirtualDisplayRestore"/>)
/// and taken away at quit; what a crash left is taken away at the next start. Changes are made one at a time, as the
/// platform may take a while over one (Windows' display changes, Linux's portal dialog).
/// </para>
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
    /// <summary>One change at a time: a second tap waits for the first to finish rather than racing it for a serial.</summary>
    readonly SemaphoreSlim changing = new(1, 1);

    public VirtualDisplayService(DisplaySettings settings, IEnumerable<IVirtualDisplays> platform, DisplayService display, IDispatcher dispatcher, Notcho.Services.VirtualDisplayServiceLocalized l)
    {
        this.settings = settings;
        this.platform = platform.FirstOrDefault();
        this.display = display;
        this.dispatcher = dispatcher;
        this.l = l;
        if (this.platform != null)
            this.platform.Ended += (_, serial) => this.dispatcher.Dispatch(() => this.OnEnded(serial));
    }

    /// <summary>A display was added, resized or removed, a window opened or closed, or something went wrong.</summary>
    public event EventHandler? Changed;

    /// <summary>This system can make virtual displays.</summary>
    public bool IsSupported => this.platform?.IsSupported == true;

    public VirtualDisplayAbilities Abilities => this.platform?.Abilities ?? new VirtualDisplayAbilities(0, 0, []);

    /// <summary>What has to be done once before a display can be made (Windows' driver); null when nothing.</summary>
    public VirtualDisplaySetup? Setup => this.IsSupported ? this.platform!.SetupNeeded : null;

    /// <summary>The setup is under way (the administrator prompt, the driver installing).</summary>
    public bool IsInstalling { get; private set; }

    /// <summary>A change is under way, for the tab to say so rather than look as if nothing happened.</summary>
    public bool IsBusy { get; private set; }

    /// <summary>The virtual displays there now, oldest first.</summary>
    public IReadOnlyList<VirtualDisplaySpec> Displays => this.alive.ToList();

    /// <summary>Another display can be added.</summary>
    public bool CanAdd => VirtualDisplayPlan.CanAdd(this.Abilities, this.alive.Count);

    /// <summary>The display shows up among the monitors, so its card waits for it; on Linux it never does.</summary>
    public bool ListedAsMonitor => this.platform?.ListedAsMonitor ?? true;

    /// <summary>What went wrong last, to say on the tab; null when nothing has.</summary>
    public string? Problem { get; private set; }

    /// <summary>
    /// As Notcho starts: takes away what a crash left behind, then makes the remembered displays again when Settings
    /// has that on.
    /// </summary>
    public async Task StartAsync()
    {
        if (!this.IsSupported)
            return;
        // Remembered but not made while the setup is missing (Windows' driver uninstalled), so they come back after it.
        var ready = this.platform!.SetupNeeded == null;
        var bringBack = this.settings.VirtualDisplaysBringBack && ready
            ? VirtualDisplayPlan.ToBringBack(this.settings.VirtualDisplays, this.Abilities)
            : [];
        if (!this.settings.VirtualDisplaysBringBack)
            this.settings.VirtualDisplays = [];

        await this.changing.WaitAsync();
        try
        {
            var leftovers = VirtualDisplayPlan.LeftoversToRemove(this.settings.VirtualDisplayRestore, bringBack);
            if (leftovers.Count > 0)
                await this.TryAsync(() => this.platform!.RemoveLeftoversAsync(leftovers));

            foreach (var spec in bringBack)
                await this.TryCreateAsync(spec);
            if (this.settings.VirtualDisplaysBringBack && ready)
                this.Save();
            else
                this.Record();
        }
        finally
        {
            this.changing.Release();
        }
        if (this.alive.Count > 0)
            this.RefreshSoon();
        this.Raise();
    }

    /// <summary>
    /// At quit, where displays outlive Notcho: their windows closed and the displays taken away, without forgetting
    /// them (they're brought back at the next start). Elsewhere the system takes them away with Notcho.
    /// </summary>
    public async Task StopAsync()
    {
        if (this.platform is not { OutlivesNotcho: true } || this.alive.Count == 0)
            return;
        foreach (var serial in this.windows.Keys.ToList())
            await this.HideWindowAsync(serial);
        foreach (var spec in this.alive.ToList())
            await this.TryAsync(() => this.platform.RemoveAsync(spec.Serial));
        this.alive.Clear();
        this.Record();
    }

    /// <summary>Does the setup <see cref="Setup"/> asks for (Windows: installs the driver, asking for administrator rights).</summary>
    public async Task InstallAsync()
    {
        if (!this.IsSupported || this.IsInstalling)
            return;
        this.Problem = null;
        this.IsInstalling = true;
        this.Raise();
        try
        {
            await this.platform!.InstallAsync();
        }
        catch (OperationCanceledException)
        {
            // The person said no to the administrator prompt: nothing to say.
        }
        catch (Exception ex)
        {
            this.Problem = this.l.CouldntInstallFormat(ex.Message);
        }
        finally
        {
            this.IsInstalling = false;
        }
        this.RefreshSoon();
        this.Raise();
    }

    /// <summary>The virtual display listed under this monitor id, if it's one of ours.</summary>
    public VirtualDisplaySpec? Find(string monitorId)
        => this.platform == null ? null : this.alive.FirstOrDefault(d => this.platform.MonitorId(d) == monitorId);

    /// <summary>What the system made, when it isn't what was asked for.</summary>
    public string? Note(uint serial) => this.platform?.Note(serial);

    /// <summary>Makes a new virtual display at a size the platform offers.</summary>
    public async Task AddAsync(int width, int height, bool hiDpi)
    {
        if (!this.IsSupported)
            return;
        await this.changing.WaitAsync();
        try
        {
            this.Problem = null;
            if (!VirtualDisplayPlan.CanMake(this.Abilities, width, height, hiDpi))
            {
                this.Problem = this.l.SizeNotOffered;
                return;
            }
            if (!this.CanAdd)
            {
                this.Problem = this.l.NoMoreFormat(this.Abilities.MaxCount);
                return;
            }

            var spec = new VirtualDisplaySpec(VirtualDisplayPlan.NextSerial(this.alive), width, height, hiDpi);
            this.Busy(true);
            if (await this.TryCreateAsync(spec))
            {
                this.Save();
                this.RefreshSoon();
            }
        }
        finally
        {
            this.Busy(false);
            this.changing.Release();
            this.Raise();
        }
    }

    /// <summary>
    /// Changes the display's size: where it is when the platform can, otherwise by making it again at the new size,
    /// keeping its serial (and so where it's arranged), its window coming back with it.
    /// </summary>
    public async Task ResizeAsync(uint serial, int width, int height, bool hiDpi)
    {
        await this.changing.WaitAsync();
        try
        {
            if (this.alive.FirstOrDefault(d => d.Serial == serial) is not { } old)
                return;
            this.Problem = null;
            if (!VirtualDisplayPlan.CanMake(this.Abilities, width, height, hiDpi))
            {
                this.Problem = this.l.SizeNotOffered;
                return;
            }

            this.Busy(true);
            var resized = old with { Width = width, Height = height, HiDpi = hiDpi };
            var index = this.alive.IndexOf(old);
            if (await this.TryResizeInPlaceAsync(resized))
            {
                this.alive[index] = resized;
                this.Save();
                this.RefreshSoon();
                return;
            }

            var hadWindow = this.windows.ContainsKey(serial);
            this.alive.Remove(old);
            await this.HideWindowAsync(serial);
            await this.TryAsync(() => this.platform!.RemoveAsync(serial));

            // Made again as it was when the new size won't take, so a failed resize doesn't lose the display.
            var made = await this.TryCreateAsync(resized, index) || await this.TryCreateAsync(old, index, quiet: true);
            this.Save();
            this.RefreshSoon();
            if (made && hadWindow)
                this.dispatcher.DispatchDelayed(Settle, () => this.ShowWindow(serial));
        }
        finally
        {
            this.Busy(false);
            this.changing.Release();
            this.Raise();
        }
    }

    /// <summary>Takes the display away, and its window with it.</summary>
    public async Task RemoveAsync(uint serial)
    {
        await this.changing.WaitAsync();
        try
        {
            if (this.alive.FirstOrDefault(d => d.Serial == serial) is not { } spec)
                return;
            this.Problem = null;
            this.alive.Remove(spec);
            await this.HideWindowAsync(serial);
            this.Busy(true);
            await this.TryAsync(() => this.platform!.RemoveAsync(serial));
            this.Save();
            this.RefreshSoon();
        }
        finally
        {
            this.Busy(false);
            this.changing.Release();
            this.Raise();
        }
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

    /// <summary>The system took a display away: its card and window go, and it's forgotten, as if it had been removed.</summary>
    void OnEnded(uint serial)
    {
        if (this.alive.FirstOrDefault(d => d.Serial == serial) is not { } spec)
            return;
        this.alive.Remove(spec);
        _ = this.HideWindowAsync(serial);
        this.Problem = this.l.EndedFormat(VirtualDisplayPlan.Describe(spec));
        this.Save();
        this.RefreshSoon();
        this.Raise();
    }

    async Task<bool> TryCreateAsync(VirtualDisplaySpec spec, int index = -1, bool quiet = false)
    {
        try
        {
            await this.platform!.CreateAsync(spec);
        }
        catch (OperationCanceledException)
        {
            // The person turned down the system's own dialog (Linux's portal): nothing to say.
            return false;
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

    /// <summary>The platform changed the size where the display is; false when it can't, or couldn't (then it's made again).</summary>
    async Task<bool> TryResizeInPlaceAsync(VirtualDisplaySpec spec)
    {
        try
        {
            return await this.platform!.ResizeAsync(spec);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>A removal that fails leaves nothing to do but say so: the display's card goes either way.</summary>
    async Task TryAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            this.Problem = this.l.CouldntRemoveFormat(ex.Message);
        }
    }

    void Busy(bool busy)
    {
        if (this.IsBusy == busy)
            return;
        this.IsBusy = busy;
        this.Raise();
    }

    /// <summary>Remembers the displays for the next start, and records them where they outlive Notcho.</summary>
    void Save()
    {
        this.settings.VirtualDisplays = this.alive.Select(VirtualDisplayPlan.Serialize).ToList();
        this.Record();
    }

    void Record()
    {
        if (this.platform is { OutlivesNotcho: true })
            this.settings.VirtualDisplayRestore = this.alive.Select(VirtualDisplayPlan.Serialize).ToList();
    }

    void RefreshSoon() => this.dispatcher.DispatchDelayed(Settle, this.display.Refresh);

    void Raise() => this.Changed?.Invoke(this, EventArgs.Empty);
}

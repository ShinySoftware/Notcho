using Shiny;
using Shiny.Maui.Controls.Desktop.Notch;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>A monitor as the Display tab shows it: what it is, the resolutions worth offering, and its brightness and contrast as last read or set.</summary>
public sealed class MonitorState
{
    internal MonitorState(MonitorInfo info, string name)
    {
        this.Info = info;
        this.Name = name;
        this.Modes = DisplayModes.Sensible(info.Modes);
        this.Brightness = info.BrightnessReading;
        this.Contrast = info.ContrastReading;
    }

    public MonitorInfo Info { get; private set; }

    /// <summary>The notch's own name for it where it has one, so both lists agree.</summary>
    public string Name { get; }

    /// <summary>The resolutions worth a chip, smallest (biggest text) first.</summary>
    public IReadOnlyList<DisplayMode> Modes { get; private set; }

    public DisplayMode? Current => this.Info.Modes.FirstOrDefault(m => m.IsCurrent);

    /// <summary>0..1, or null when it couldn't be read.</summary>
    public float? Brightness { get; internal set; }

    public float? Contrast { get; internal set; }

    /// <summary>The monitor is in <paramref name="mode"/> now, before a fresh reading says so.</summary>
    internal void MarkCurrent(DisplayMode mode)
    {
        this.Info = this.Info with { Modes = this.Info.Modes.Select(m => m with { IsCurrent = m.SameAs(mode) }).ToList() };
        this.Modes = DisplayModes.Sensible(this.Info.Modes);
    }
}

/// <summary>A resolution being tried, and what it goes back to unless it's kept in time.</summary>
public sealed record PendingResolution(string MonitorId, string MonitorName, DisplayMode Mode, DisplayMode Previous, DateTimeOffset RevertsAt);

/// <summary>
/// The Display tab's monitors: brightness, contrast and resolution for each, through <see cref="IDisplayControls"/>.
/// Everything that talks to a monitor runs off the main thread and one request at a time, since DDC/CI is
/// slow and a monitor's bus takes one conversation at once. A slider's writes are coalesced: while one goes
/// out, newer values replace each other, and only the last is sent after it. The built-in panel's
/// brightness goes through <see cref="SystemControlsService"/>, like the controls bar's slider.
/// A new resolution is a trial, like the system's own "Keep these settings?": it goes back by itself unless
/// it's kept within <see cref="ConfirmFor"/>, so a mode the monitor can't show never strands anyone.
/// </summary>
[Singleton]
public sealed class DisplayService
{
    /// <summary>How long a new resolution waits to be kept before it goes back.</summary>
    public static readonly TimeSpan ConfirmFor = TimeSpan.FromSeconds(15);

    /// <summary>Opening the tab reads the monitors again once the last reading is this old.</summary>
    static readonly TimeSpan Stale = TimeSpan.FromSeconds(10);

    /// <summary>A slider's writes wait this long for the next value, so a drag sends a few writes, not one per step.</summary>
    static readonly TimeSpan WriteDelay = TimeSpan.FromMilliseconds(120);

    enum Feature
    {
        Brightness,
        Contrast
    }

    readonly IDispatcher dispatcher;
    readonly TimeProvider time;
    readonly IDisplayControls? controls;
    readonly SystemControlsService system;
    readonly INotchWindowFactory factory;
    readonly DisplayServiceLocalized l;
    /// <summary>One conversation with the monitors at a time: reads, writes and mode changes alike.</summary>
    readonly SemaphoreSlim gate = new(1, 1);
    readonly Dictionary<(string Id, Feature Feature), float> wanted = new();
    IReadOnlyList<MonitorState> monitors = [];
    IDispatcherTimer? countdown;
    DateTimeOffset? lastRefresh;
    bool refreshing;
    bool refreshAgain;
    bool writing;

    public DisplayService(IDispatcher dispatcher, TimeProvider time, IEnumerable<IDisplayControls> controls, SystemControlsService system, INotchWindowFactory factory, Notcho.Services.DisplayServiceLocalized l)
    {
        this.l = l;
        this.dispatcher = dispatcher;
        this.time = time;
        this.controls = controls.FirstOrDefault();
        this.system = system;
        this.factory = factory;
    }

    /// <summary>The monitors were read again, or a resolution trial started or ended.</summary>
    public event EventHandler? Changed;

    /// <summary>This platform can change anything about its monitors at all.</summary>
    public bool IsSupported => this.controls != null;

    /// <summary>The connected monitors as last read, the primary first. Empty until the first reading lands.</summary>
    public IReadOnlyList<MonitorState> Monitors => this.monitors;

    /// <summary>The monitors are being read, and haven't been before.</summary>
    public bool IsLoading => this.refreshing && this.lastRefresh == null;

    /// <summary>A resolution being tried, waiting to be kept.</summary>
    public PendingResolution? Pending { get; private set; }

    /// <summary>The last resolution that couldn't be set, said once on the tab.</summary>
    public string? Problem { get; private set; }

    public TimeSpan PendingRemaining
        => this.Pending is { } pending && pending.RevertsAt > this.time.GetUtcNow() ? pending.RevertsAt - this.time.GetUtcNow() : TimeSpan.Zero;

    /// <summary>Reads the monitors again when the last reading is old (or there's none). Called as the tab opens.</summary>
    public void RefreshIfStale()
    {
        var fresh = this.lastRefresh is { } at && this.time.GetUtcNow() - at < Stale;
        if (!fresh)
            this.Refresh();
    }

    /// <summary>Reads every monitor again, off the main thread, and says <see cref="Changed"/> when it's done.</summary>
    public void Refresh()
    {
        if (this.controls is not { } controls)
            return;
        if (this.refreshing)
        {
            this.refreshAgain = true;
            return;
        }

        this.refreshing = true;
        // The notch's names come from the main thread (AppKit's screens); the monitors are read off it.
        var names = this.factory.GetDisplays().ToDictionary(d => d.Id, d => d.Name);
        _ = Task.Run(async () =>
        {
            IReadOnlyList<MonitorInfo> read = [];
            await this.gate.WaitAsync().ConfigureAwait(false);
            try
            {
                read = controls.GetMonitors();
            }
            catch (Exception)
            {
                // A platform call that threw is a monitor list we can't show; the tab says there's nothing.
            }
            finally
            {
                this.gate.Release();
            }
            this.dispatcher.Dispatch(() => this.Loaded(read, names));
        });
    }

    void Loaded(IReadOnlyList<MonitorInfo> read, Dictionary<string, string> names)
    {
        this.Store(read, names);
        this.refreshing = false;
        this.Changed?.Invoke(this, EventArgs.Empty);
        if (this.refreshAgain)
        {
            this.refreshAgain = false;
            this.Refresh();
        }
    }

    void Store(IReadOnlyList<MonitorInfo> read, Dictionary<string, string> names)
    {
        var brightness = this.system.DisplayBrightness;
        this.monitors = read
            .Select(info => new MonitorState(info, names.GetValueOrDefault(info.Id) ?? info.Name))
            .ToList();
        foreach (var monitor in this.monitors.Where(m => m.Info.Brightness == BrightnessVia.System))
            monitor.Brightness = brightness;
        this.lastRefresh = this.time.GetUtcNow();
    }

    /// <summary>
    /// Reads every monitor now, off the main thread, and hands back what was read (kept as <see cref="Monitors"/>
    /// too). For presentation mode, which needs each monitor's mode as it is before it changes one. Called on
    /// the main thread.
    /// </summary>
    public Task<IReadOnlyList<MonitorState>> ReadNowAsync()
    {
        var done = new TaskCompletionSource<IReadOnlyList<MonitorState>>();
        if (this.controls is not { } controls)
        {
            done.SetResult([]);
            return done.Task;
        }

        var names = this.factory.GetDisplays().ToDictionary(d => d.Id, d => d.Name);
        _ = Task.Run(async () =>
        {
            IReadOnlyList<MonitorInfo> read = [];
            await this.gate.WaitAsync().ConfigureAwait(false);
            try
            {
                read = controls.GetMonitors();
            }
            catch (Exception)
            {
                // Nothing read is nothing to change.
            }
            finally
            {
                this.gate.Release();
            }
            this.dispatcher.Dispatch(() =>
            {
                this.Store(read, names);
                this.Changed?.Invoke(this, EventArgs.Empty);
                done.TrySetResult(this.monitors);
            });
        });
        return done.Task;
    }

    /// <summary>A mode set for presentation mode ends with Notcho on this platform, a crash included.</summary>
    public bool SessionModesEndWithApp => this.controls?.ModesEndWithApp ?? false;

    /// <summary>
    /// Sets a mode for presentation mode: at once and not saved, with no trial to keep, since the profile was
    /// chosen on purpose. True when the monitor took it. Called on the main thread; answers on it.
    /// </summary>
    public Task<bool> SetSessionModeAsync(string id, DisplayMode mode)
    {
        var done = new TaskCompletionSource<bool>();
        if (this.controls == null)
        {
            done.SetResult(false);
            return done.Task;
        }
        _ = this.ApplyAsync(id, mode, false, applied =>
        {
            if (applied)
                this.monitors.FirstOrDefault(m => m.Info.Id == id)?.MarkCurrent(mode);
            this.Changed?.Invoke(this, EventArgs.Empty);
            done.TrySetResult(applied);
        });
        return done.Task;
    }

    /// <summary>
    /// Sets a mode on this thread, for the way out of the app, when there's no later to answer on. Waits a
    /// moment at most for anything else talking to the monitors.
    /// </summary>
    public bool SetSessionModeNow(string id, DisplayMode mode)
    {
        if (this.controls == null)
            return false;
        var entered = this.gate.Wait(TimeSpan.FromSeconds(2));
        try
        {
            return this.controls.SetMode(id, mode, false);
        }
        catch (Exception)
        {
            return false;
        }
        finally
        {
            if (entered)
                this.gate.Release();
        }
    }

    /// <summary>The built-in panel's brightness as it is now: the keys and the controls bar move it too.</summary>
    public float? SystemBrightness => this.system.DisplayBrightness;

    public void SetBrightness(MonitorState monitor, float value)
    {
        value = Math.Clamp(value, 0f, 1f);
        monitor.Brightness = value;
        if (monitor.Info.Brightness == BrightnessVia.System)
            this.system.SetBrightness(value);
        else if (monitor.Info.Brightness == BrightnessVia.Monitor)
            this.Queue(monitor.Info.Id, Feature.Brightness, value);
    }

    public void SetContrast(MonitorState monitor, float value)
    {
        value = Math.Clamp(value, 0f, 1f);
        monitor.Contrast = value;
        if (monitor.Info.CanControlContrast)
            this.Queue(monitor.Info.Id, Feature.Contrast, value);
    }

    /// <summary>Wants a value written. A writer already running picks it up; otherwise one starts.</summary>
    void Queue(string id, Feature feature, float value)
    {
        lock (this.wanted)
        {
            this.wanted[(id, feature)] = value;
            if (this.writing)
                return;
            this.writing = true;
        }
        _ = Task.Run(this.WriteAsync);
    }

    /// <summary>
    /// Sends what's wanted, the latest value of each, until nothing more is: waiting a moment first each
    /// time, so the values a drag makes in the meantime come down to one.
    /// </summary>
    async Task WriteAsync()
    {
        var more = true;
        while (more)
        {
            await Task.Delay(WriteDelay).ConfigureAwait(false);
            KeyValuePair<(string Id, Feature Feature), float>[] batch;
            lock (this.wanted)
            {
                batch = this.wanted.ToArray();
                this.wanted.Clear();
                more = batch.Length > 0;
                this.writing = more;
            }
            if (more)
                await this.SendAsync(batch).ConfigureAwait(false);
        }
    }

    async Task SendAsync(KeyValuePair<(string Id, Feature Feature), float>[] batch)
    {
        await this.gate.WaitAsync().ConfigureAwait(false);
        try
        {
            foreach (var ((id, feature), value) in batch)
            {
                try
                {
                    _ = feature == Feature.Brightness ? this.controls!.SetBrightness(id, value) : this.controls!.SetContrast(id, value);
                }
                catch (Exception)
                {
                    // A monitor that stopped answering keeps the value it had; the next drag tries again.
                }
            }
        }
        finally
        {
            this.gate.Release();
        }
    }

    /// <summary>
    /// Tries a resolution: it's set at once, not saved, and goes back by itself after <see cref="ConfirmFor"/>
    /// unless <see cref="KeepMode"/> is called first. One trial at a time.
    /// </summary>
    public void SetMode(MonitorState monitor, DisplayMode mode)
    {
        if (this.controls == null || this.Pending != null || mode.IsCurrent || monitor.Current is not { } previous)
            return;

        this.Problem = null;
        this.Pending = new PendingResolution(monitor.Info.Id, monitor.Name, mode, previous, this.time.GetUtcNow() + ConfirmFor);
        monitor.MarkCurrent(mode);
        this.StartCountdown();
        this.Changed?.Invoke(this, EventArgs.Empty);

        var pending = this.Pending;
        _ = this.ApplyAsync(monitor.Info.Id, mode, false, applied =>
        {
            // The monitor refused it: nothing to keep or revert, and the chip goes back to how it was.
            if (applied || !ReferenceEquals(this.Pending, pending))
                return;
            this.StopCountdown();
            this.Pending = null;
            monitor.MarkCurrent(previous);
            this.Problem = this.l.ModeRefusedFormat(monitor.Name, DisplayModes.Describe(mode));
            this.Changed?.Invoke(this, EventArgs.Empty);
        });
    }

    /// <summary>Keeps the resolution being tried, saving it as the monitor's own.</summary>
    public void KeepMode()
    {
        if (this.Pending is not { } pending)
            return;
        this.StopCountdown();
        this.Pending = null;
        _ = this.ApplyAsync(pending.MonitorId, pending.Mode, true, _ => this.ReadAgainSoon());
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Puts back the resolution from before the trial: from the tab, or when the time runs out.</summary>
    public void RevertMode()
    {
        if (this.Pending is not { } pending)
            return;
        this.StopCountdown();
        this.Pending = null;
        this.monitors.FirstOrDefault(m => m.Info.Id == pending.MonitorId)?.MarkCurrent(pending.Previous);
        _ = this.ApplyAsync(pending.MonitorId, pending.Previous, false, _ => this.ReadAgainSoon());
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Sets a mode off the main thread, then reports back on it.</summary>
    async Task ApplyAsync(string id, DisplayMode mode, bool keep, Action<bool> done)
    {
        var applied = false;
        await this.gate.WaitAsync().ConfigureAwait(false);
        try
        {
            applied = this.controls!.SetMode(id, mode, keep);
        }
        catch (Exception)
        {
            // Said as not applied: a trial goes back to how it was.
        }
        finally
        {
            this.gate.Release();
        }
        this.dispatcher.Dispatch(() => done(applied));
    }

    /// <summary>A display change settles over a second or so; the reading after it says what the monitors really are now.</summary>
    void ReadAgainSoon()
        => this.dispatcher.DispatchDelayed(TimeSpan.FromSeconds(1.5), this.Refresh);

    void StartCountdown()
    {
        this.countdown ??= this.CreateCountdown();
        this.countdown.Start();
    }

    IDispatcherTimer CreateCountdown()
    {
        var timer = this.dispatcher.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(250);
        timer.Tick += (_, _) =>
        {
            if (this.Pending != null && this.PendingRemaining <= TimeSpan.Zero)
                this.RevertMode();
        };
        return timer;
    }

    void StopCountdown() => this.countdown?.Stop();
}

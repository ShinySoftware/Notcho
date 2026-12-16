using Microsoft.Extensions.Logging;
using Notcho.Chips;
using Notcho.Decor;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// The screen's decorations: which theme is up (through the year, all year, or none), shown by the head's
/// <see cref="IScreenDecor"/> while nothing says otherwise, and worn by the closed notch (<see cref="INotchDressing"/>).
/// </summary>
/// <remarks>
/// They step aside while presenting, and hold still (lit, nothing falling) when the system asks for less motion or the
/// computer's on its battery: a scene is only ever shown again when what it would show has changed, and a still one
/// leaves a head nothing to animate. The day is looked at again each midnight, when New Year's Eve's ends in a burst of
/// confetti. A celebration from any feature (<see cref="Celebrations"/>) throws confetti while they're up.
/// </remarks>
public sealed class DecorService : IChipLifecycle, INotchDressing, IDisposable
{
    readonly IScreenDecor? decor;
    readonly IPresentationMode? presentation;
    readonly IBatteryReader? battery;
    readonly DecorSettings settings;
    readonly Celebrations celebrations;
    readonly TimeProvider time;
    readonly IDispatcher dispatcher;
    readonly ILogger<DecorService> logger;
    ITimer? midnight;
    string? shownKey;
    bool started;

    public DecorService(IEnumerable<IScreenDecor> decor, IEnumerable<IPresentationMode> presentation, IEnumerable<IBatteryReader> battery, DecorSettings settings,
        Celebrations celebrations, TimeProvider time, IDispatcher dispatcher, ILogger<DecorService> logger)
    {
        this.decor = decor.FirstOrDefault();
        this.presentation = presentation.FirstOrDefault();
        this.battery = battery.FirstOrDefault();
        this.settings = settings;
        this.celebrations = celebrations;
        this.time = time;
        this.dispatcher = dispatcher;
        this.logger = logger;
    }

    /// <summary>This head can put decorations on the screen (none under Wayland); the notch dresses up either way.</summary>
    public bool IsSupported => this.decor != null;

    /// <summary>The displays connected now, the main one first; empty where the head can't say.</summary>
    public IReadOnlyList<DecorDisplay> Displays => this.decor?.Displays ?? [];

    /// <summary>Falling snow and confetti can be shown here.</summary>
    public bool CanFall => this.decor?.CanFall == true;

    /// <summary>The theme up today by the schedule, whether or not something has it stepping aside; null when none is.</summary>
    public DecorTheme? Theme => this.settings.DecorSchedule switch
    {
        DecorSchedule.Always => this.settings.DecorTheme,
        DecorSchedule.Seasons => DecorSeasons.For(this.time.GetLocalNow().DateTime, this.settings.DecorSeasonsOff, DecorSettings.ReadBirthday(this.settings.DecorBirthday)),
        _ => null
    };

    /// <summary>Presentation mode is on, so they're down for now.</summary>
    public bool SteppedAside => this.presentation?.IsOn == true;

    /// <summary>Up now: a theme in season and nothing in the way.</summary>
    public bool IsShowing => this.Theme != null && !this.SteppedAside;

    /// <summary>Held still: the system asks for less motion (Reduce Motion, Low Power Mode), or on the battery when Settings says so.</summary>
    public bool IsStill => this.decor?.PrefersStill == true || (this.settings.DecorStillOnBattery && this.battery?.Read() is { OnPower: false });

    /// <summary>What's up changed: the theme, stepping aside, holding still. On the main thread.</summary>
    public event EventHandler? Changed;

    public Task StartAsync(CancellationToken ct)
    {
        this.started = true;
        this.settings.Changed += (_, key) =>
        {
            if (key.StartsWith("Decor", StringComparison.Ordinal))
                this.OnMain(this.Apply);
        };
        if (this.presentation != null)
            this.presentation.Changed += (_, _) => this.OnMain(this.Apply);
        if (this.battery != null)
            this.battery.Changed += (_, _) => this.OnMain(this.Apply);
        if (this.decor != null)
            this.decor.PrefersStillChanged += (_, _) => this.OnMain(this.Apply);
        this.celebrations.Celebrated += (_, what) => this.OnMain(() => this.Celebrate(what));
        this.ScheduleMidnight();
        this.OnMain(this.Apply);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        this.decor?.Hide();
        return Task.CompletedTask;
    }

    /// <summary>
    /// The decorations as the settings and the moment have them: the scene shown when it's changed, taken away when
    /// nothing's up. The notch's dress follows.
    /// </summary>
    void Apply()
    {
        if (!this.started)
            return;
        var theme = this.IsShowing ? this.Theme : null;
        var scene = theme is { } t ? DecorThemes.Scene(t, this.settings, this.IsStill) : null;
        if (scene?.Key != this.shownKey)
        {
            this.shownKey = scene?.Key;
            try
            {
                if (scene != null)
                    this.decor?.Show(scene);
                else
                    this.decor?.Hide();
            }
            catch (Exception ex)
            {
                // A head that can't draw them now leaves the screen as it was; the notch still dresses.
                this.logger.LogWarning(ex, "Decorations couldn't be shown");
            }
        }
        this.DressChanged();
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Confetti, while they're up and moving, unless Settings has turned celebrations off.</summary>
    void Celebrate(string what)
    {
        if (!this.IsShowing || !this.settings.DecorCelebrate || this.IsStill || this.decor is not { CanFall: true } d)
            return;
        this.logger.LogDebug("Celebrating {What}", what);
        d.Burst(DecorThemes.Confetti(this.settings));
    }

    /// <summary>Throws confetti now (Settings' Try it, the deck's key), while they're up.</summary>
    public void Celebrate() => this.celebrations.Celebrate("decor");

    /// <summary>
    /// The next local midnight: the day's theme is looked at again, and New Year's Eve's goes out with a bang. Set again
    /// each time, so a clock change or a long sleep only makes it late, never lost.
    /// </summary>
    void ScheduleMidnight()
    {
        var now = this.time.GetLocalNow();
        var next = new DateTimeOffset(now.Date.AddDays(1), now.Offset);
        this.midnight?.Dispose();
        this.midnight = this.time.CreateTimer(_ => this.OnMain(() =>
        {
            var today = this.time.GetLocalNow();
            var newYear = today.Month == 1 && today.Day == 1 && this.Theme == DecorTheme.NewYear;
            this.Apply();
            if (newYear)
                this.celebrations.Celebrate("new year");
            this.ScheduleMidnight();
        }), null, next - now + TimeSpan.FromSeconds(1), Timeout.InfiniteTimeSpan);
    }

    void OnMain(Action action)
    {
        if (this.dispatcher.IsDispatchRequired)
            this.dispatcher.Dispatch(action);
        else
            action();
    }

    // ---------------------------------------------------------------------------------------------
    // The notch's dress
    // ---------------------------------------------------------------------------------------------

    DecorTheme? dressedFor;

    /// <summary>What the closed notch wears: the theme's, while it's up and Settings lets it dress.</summary>
    public IDrawable? Dress => this.dressedFor is { } theme ? NotchDresses.For(theme) : null;

    public string Key => this.dressedFor?.ToString() ?? "";

    event EventHandler? DressedChanged;

    event EventHandler? INotchDressing.Changed
    {
        add => this.DressedChanged += value;
        remove => this.DressedChanged -= value;
    }

    void DressChanged()
    {
        var wears = this.IsShowing && this.settings.DecorDressNotch ? this.Theme : null;
        if (wears == this.dressedFor)
            return;
        this.dressedFor = wears;
        this.DressedChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        this.midnight?.Dispose();
        this.midnight = null;
    }
}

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
/// <para>
/// They step aside while presenting, and hold still (lit, nothing falling) when the system asks for less motion or the
/// computer's on its battery: a scene is only ever shown again when what it would show has changed, and a still one
/// leaves a head nothing to animate. The day is looked at again each midnight, when New Year's Eve's ends in a
/// celebration.
/// </para>
/// <para>
/// Celebrations (confetti, nachos, fireworks) are played on purpose, from Draw's celebration tools (through
/// <see cref="ICelebrationPlayer"/>), a deck key or Settings' Try it, whether the decorations are up or not, and over a slide show too: on the show's display while one
/// runs full screen, otherwise on the displays the decorations go on. A feature's celebrating (<see cref="Celebrations"/>)
/// plays the one Settings picks, but only while the decorations are up, so a presentation is never interrupted by one
/// the presenter didn't ask for. Held still by the system, a celebration's pieces fade in and out where they'd be
/// rather than move: it was asked for, so it still shows, without the motion.
/// </para>
/// </remarks>
public sealed class DecorService : IChipLifecycle, INotchDressing, ICelebrationPlayer, IDisposable
{
    readonly IScreenDecor? decor;
    readonly IPresentationMode? presentation;
    readonly IBatteryReader? battery;
    readonly ISlideShows? shows;
    readonly DecorSettings settings;
    readonly Celebrations celebrations;
    readonly TimeProvider time;
    readonly IDispatcher dispatcher;
    readonly ILogger<DecorService> logger;
    readonly GuideMarks? guide;
    ITimer? midnight;
    string? shownKey;
    bool started;

    public DecorService(IEnumerable<IScreenDecor> decor, IEnumerable<IPresentationMode> presentation, IEnumerable<IBatteryReader> battery,
        IEnumerable<ISlideShows> shows, DecorSettings settings, Celebrations celebrations, TimeProvider time, IDispatcher dispatcher, ILogger<DecorService> logger,
        GuideMarks? guide = null)
    {
        this.decor = decor.FirstOrDefault();
        this.presentation = presentation.FirstOrDefault();
        this.battery = battery.FirstOrDefault();
        this.shows = shows.FirstOrDefault();
        this.settings = settings;
        this.celebrations = celebrations;
        this.time = time;
        this.dispatcher = dispatcher;
        this.logger = logger;
        this.guide = guide;
    }

    /// <summary>This head can put decorations on the screen (none under Wayland); the notch dresses up either way.</summary>
    public bool IsSupported => this.decor != null;

    /// <summary>The displays connected now, the main one first; empty where the head can't say.</summary>
    public IReadOnlyList<DecorDisplay> Displays => this.decor?.Displays ?? [];

    /// <summary>Falling snow and the like can be shown here.</summary>
    public bool CanFall => this.decor?.CanFall == true;

    /// <summary>Celebrations can be played here (macOS and Windows; not Linux, which has no compositor to move them).</summary>
    public bool CanCelebrate => this.decor?.CanCelebrate == true;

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
        this.decor?.StopCelebrating();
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

    // ---------------------------------------------------------------------------------------------
    // Celebrations
    // ---------------------------------------------------------------------------------------------

    /// <summary>Every celebration, in the order they're offered.</summary>
    public static IReadOnlyList<DecorCelebrationKind> Kinds { get; } = Enum.GetValues<DecorCelebrationKind>();

    /// <summary>A celebration can be played now: this computer can.</summary>
    public bool CanPlay(DecorCelebrationKind kind) => this.CanCelebrate;

    bool ICelebrationPlayer.CanPlay => this.CanCelebrate;

    void ICelebrationPlayer.Play(DecorCelebrationKind kind) => this.OnMain(() => this.Play(kind));

    void ICelebrationPlayer.Stop() => this.StopCelebrating();

    /// <summary>The keys the celebrations had here before they were Draw's tools, emptied as they're handed over.</summary>
    public IReadOnlyList<(DecorCelebrationKind Kind, string Key)> GiveUpKeys()
    {
        var keys = Kinds.Select(k => (Kind: k, Key: this.settings.KeyFor(k))).Where(k => k.Key.Length > 0).ToList();
        foreach (var (kind, _) in keys)
            this.settings.SetKey(kind, "");
        return keys;
    }

    /// <summary>
    /// Plays a celebration now, asked for on purpose (the tab, a deck key, its key): over everything, while presenting
    /// too, in place of one still playing. Nothing when this computer can't, or it's switched off.
    /// </summary>
    public void Play(DecorCelebrationKind kind) => this.Play(kind, null);

    /// <summary>
    /// <see cref="Play(DecorCelebrationKind)"/>, held still or not whatever the system asks (<paramref name="still"/>;
    /// null for what it asks): so the still version can be seen without turning Reduce Motion on.
    /// </summary>
    public void Play(DecorCelebrationKind kind, bool? still)
    {
        if (!this.CanPlay(kind))
            return;
        this.Show(kind, still);
        Usage.Action("decor.celebrate", ("kind", kind.ToString()));
        this.guide?.Mark(DecorGuide.Celebrated);
    }

    /// <summary>The last celebration played: what, when (on <see cref="TimeProvider"/>'s clock), and how it was made.</summary>
    public (DecorCelebrationKind Kind, DateTimeOffset At, DecorCelebration Celebration)? LastPlayed { get; private set; }

    /// <summary>Takes away a celebration still playing (Esc does too, through Draw).</summary>
    public void StopCelebrating() => this.decor?.StopCelebrating();

    /// <summary>A feature celebrated: the celebration Settings picks, while the decorations are up and Settings lets it.</summary>
    void Celebrate(string what)
    {
        var kind = this.settings.DecorCelebrateWith;
        if (!this.IsShowing || !this.settings.DecorCelebrate || !this.CanPlay(kind))
            return;
        this.logger.LogDebug("Celebrating {What}", what);
        this.Show(kind);
    }

    void Show(DecorCelebrationKind kind, bool? still = null)
    {
        if (this.decor == null)
            return;
        try
        {
            var celebration = DecorThemes.Celebration(kind, this.settings, still ?? this.decor.PrefersStill);
            this.LastPlayed = (kind, this.time.GetUtcNow(), celebration);
            this.decor.Celebrate(celebration, this.CelebrationDisplays());
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Celebration {Kind} couldn't be played", kind);
        }
    }

    /// <summary>
    /// Where a celebration plays: on the slide show's display while one fills a display, where the audience is looking;
    /// otherwise on the displays Settings puts the decorations on (the main display, to start with).
    /// </summary>
    public IReadOnlyList<string>? CelebrationDisplays()
    {
        if (this.shows?.Screen is { } screen)
            return [screen.Id];
        return this.settings.DecorAllDisplays ? null : this.settings.DecorDisplays;
    }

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
        this.decor?.StopCelebrating();
        this.midnight?.Dispose();
        this.midnight = null;
    }
}

/// <summary>Decorations' Get started steps. Ids are stored once done: never renamed.</summary>
public static class DecorGuide
{
    /// <summary>A celebration was played on purpose.</summary>
    public const string Celebrated = "decor.celebrate";
}

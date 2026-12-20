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
/// Celebrations (confetti, nachos, fireworks) are played on purpose, from the tab, a deck key or a key of their own
/// tapped in any app, whether the decorations are up or not, and over a slide show too: on the show's display while one
/// runs full screen, otherwise on the displays the decorations go on. A feature's celebrating (<see cref="Celebrations"/>)
/// plays the one Settings picks, but only while the decorations are up, so a presentation is never interrupted by one
/// the presenter didn't ask for. Held still by the system, a celebration's pieces fade in and out where they'd be
/// rather than move: it was asked for, so it still shows, without the motion.
/// </para>
/// </remarks>
public sealed class DecorService : IChipLifecycle, INotchDressing, IDisposable
{
    /// <summary>Each celebration's key's owner with <see cref="IGlobalKey"/> starts with this: <c>Decor.Nachos</c>.</summary>
    public const string KeyOwnerPrefix = "Decor.";

    readonly IScreenDecor? decor;
    readonly IPresentationMode? presentation;
    readonly IBatteryReader? battery;
    readonly IGlobalKey? key;
    readonly ISlideShows? shows;
    readonly DecorSettings settings;
    readonly Celebrations celebrations;
    readonly TimeProvider time;
    readonly IDispatcher dispatcher;
    readonly ILogger<DecorService> logger;
    readonly GuideMarks? guide;
    readonly HashSet<string> watching = [];
    /// <summary>The owner whose key is down with nothing else pressed since: up now, it's a tap.</summary>
    string? tapping;
    ITimer? midnight;
    string? shownKey;
    bool started;

    public DecorService(IEnumerable<IScreenDecor> decor, IEnumerable<IPresentationMode> presentation, IEnumerable<IBatteryReader> battery, IEnumerable<IGlobalKey> keys,
        IEnumerable<ISlideShows> shows, DecorSettings settings, Celebrations celebrations, TimeProvider time, IDispatcher dispatcher, ILogger<DecorService> logger,
        GuideMarks? guide = null)
    {
        this.decor = decor.FirstOrDefault();
        this.presentation = presentation.FirstOrDefault();
        this.battery = battery.FirstOrDefault();
        this.key = keys.FirstOrDefault();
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
            if (key is nameof(DecorSettings.DecorConfettiKey) or nameof(DecorSettings.DecorNachosKey) or nameof(DecorSettings.DecorFireworksKey) or nameof(DecorSettings.DecorCelebrationsOff))
                this.OnMain(this.FollowKeys);
        };
        this.key?.Changed += (_, e) => this.OnKey(e);
        if (this.presentation != null)
            this.presentation.Changed += (_, _) => this.OnMain(this.Apply);
        if (this.battery != null)
            this.battery.Changed += (_, _) => this.OnMain(this.Apply);
        if (this.decor != null)
            this.decor.PrefersStillChanged += (_, _) => this.OnMain(this.Apply);
        this.celebrations.Celebrated += (_, what) => this.OnMain(() => this.Celebrate(what));
        this.ScheduleMidnight();
        this.OnMain(this.Apply);
        this.OnMain(this.FollowKeys);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        foreach (var owner in this.watching)
            this.key?.Stop(owner);
        this.watching.Clear();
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

    /// <summary>The celebrations switched on in Settings, in the order they're offered.</summary>
    public IReadOnlyList<DecorCelebrationKind> CelebrationsOn
        => Enum.GetValues<DecorCelebrationKind>().Where(k => !this.settings.DecorCelebrationsOff.Contains(k)).ToList();

    /// <summary>A celebration can be played now: this computer can, and it's switched on.</summary>
    public bool CanPlay(DecorCelebrationKind kind) => this.CanCelebrate && !this.settings.DecorCelebrationsOff.Contains(kind);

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

    /// <summary>Takes away a celebration still playing (Esc does too).</summary>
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

    /// <summary>A celebration's owner with <see cref="IGlobalKey"/>.</summary>
    public static string KeyOwner(DecorCelebrationKind kind) => KeyOwnerPrefix + kind;

    /// <summary>The keys the head offers.</summary>
    public IReadOnlyList<KeyBinding> Bindings => (this.key?.Bindings ?? []).Select(KeyBinding.Find).OfType<KeyBinding>().ToList();

    /// <summary>A head that watches keys in other apps.</summary>
    public bool HasKeys => this.key != null;

    /// <summary>The system lets Notcho see keys in other apps (Accessibility, on a Mac).</summary>
    public bool KeysTrusted => this.key?.IsTrusted == true;

    /// <summary>Asks for what <see cref="KeysTrusted"/> needs.</summary>
    public void RequestKeyTrust() => this.key?.RequestTrust();

    /// <summary>A celebration's key, while the head offers it; null when it has none.</summary>
    public KeyBinding? KeyFor(DecorCelebrationKind kind)
    {
        var found = KeyBinding.Find(this.settings.KeyFor(kind));
        return found != null && this.key?.Bindings.Contains(found.Name) == true ? found : null;
    }

    /// <summary>
    /// The keys another owner has (Dictation's, Capture's, another celebration's): not offered for this one, and a key
    /// taken by another is left to it.
    /// </summary>
    public IReadOnlySet<string> TakenFrom(DecorCelebrationKind kind)
    {
        var watched = (this.key?.Watched ?? new Dictionary<string, string>()).Where(w => w.Key != KeyOwner(kind)).Select(w => w.Value);
        var mine = Enum.GetValues<DecorCelebrationKind>().Where(k => k != kind).Select(this.settings.KeyFor).Where(k => k.Length > 0);
        return watched.Concat(mine).ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>A celebration's key is being watched now (chosen, switched on, and allowed).</summary>
    public bool IsWatching(DecorCelebrationKind kind) => this.key?.Watched.ContainsKey(KeyOwner(kind)) == true;

    /// <summary>
    /// Each celebration's key watched while it's chosen and the celebration's on, and let go otherwise. Public so
    /// Settings can try again once Accessibility may have been allowed.
    /// </summary>
    public void FollowKeys()
    {
        if (this.key == null || !this.started)
            return;
        this.tapping = null;
        var wanted = this.CanCelebrate
            ? Enum.GetValues<DecorCelebrationKind>()
                .Where(k => !this.settings.DecorCelebrationsOff.Contains(k))
                .Select(k => (Owner: KeyOwner(k), Binding: this.KeyFor(k)))
                .Where(k => k.Binding != null)
                .ToDictionary(k => k.Owner, k => k.Binding!.Name)
            : [];
        foreach (var owner in this.watching.Where(o => !wanted.ContainsKey(o)).ToList())
        {
            this.key.Stop(owner);
            this.watching.Remove(owner);
        }
        foreach (var (owner, binding) in wanted)
        {
            if (this.key.Watch(owner, binding))
                this.watching.Add(owner);
            else
                this.logger.LogInformation("Decorations: {Owner}'s key isn't allowed yet", owner);
        }
    }

    /// <summary>
    /// A tap of a celebration's key plays it: down and up again with nothing else pressed between, so a modifier used
    /// for a shortcut plays nothing. Esc, which reaches every owner, takes one playing away.
    /// </summary>
    void OnKey(GlobalKeyEventArgs e)
    {
        if (e.Event == GlobalKeyEvent.Escape && this.watching.Contains(e.Owner))
        {
            this.StopCelebrating();
            return;
        }
        if (!this.watching.Contains(e.Owner))
            return;
        switch (e.Event)
        {
            case GlobalKeyEvent.Down:
                this.tapping = e.Owner;
                break;
            case GlobalKeyEvent.Up when this.tapping == e.Owner:
                this.tapping = null;
                if (Enum.TryParse<DecorCelebrationKind>(e.Owner[KeyOwnerPrefix.Length..], out var kind) && !this.TakenFrom(kind).Contains(this.settings.KeyFor(kind)))
                    this.Play(kind);
                break;
            default:
                this.tapping = null;
                break;
        }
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

    /// <summary>And the plate either side of it.</summary>
    public IDrawable? PlateDress => this.dressedFor is { } theme ? NotchDresses.ForPlate(theme) : null;

    /// <summary>And the other plates, along their top.</summary>
    public IDrawable? PlateCap => this.dressedFor is { } theme ? NotchDresses.Settled(theme) : null;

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

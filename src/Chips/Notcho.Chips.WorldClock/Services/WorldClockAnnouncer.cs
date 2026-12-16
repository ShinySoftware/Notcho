using System.Globalization;
using Microsoft.Extensions.Logging;
using Shiny.Speech;

namespace Notcho.Services;

/// <summary>
/// Says the time in the one announced city aloud, in the system's voice: on its hour, or every half or quarter hour,
/// keeping quiet at night here unless told not to. A timer is set for the next announcement only, and set again whenever
/// the city, how often or the list changes. Nothing on a head without a voice (Linux).
/// </summary>
[Singleton]
public sealed class WorldClockAnnouncer : IChipLifecycle, IDisposable
{
    readonly WorldClockService clocks;
    readonly WorldClockSettings settings;
    readonly TimeProvider time;
    readonly IDispatcher dispatcher;
    readonly ITextToSpeechService? speech;
    /// <summary>The speakers picked in Settings, where the speech library runs; without it, the system's default.</summary>
    readonly SpeechOutput? speakers;
    readonly WorldClockAnnouncerLocalized l;
    readonly ILogger logger;
    ITimer? timer;
    bool started;

    public WorldClockAnnouncer(
        WorldClockService clocks,
        WorldClockSettings settings,
        TimeProvider time,
        IDispatcher dispatcher,
        IEnumerable<ITextToSpeechService> speech,
        Notcho.Services.WorldClockAnnouncerLocalized l,
        ILogger<WorldClockAnnouncer> logger,
        SpeechOutput? speakers = null)
    {
        this.speakers = speakers;
        this.clocks = clocks;
        this.settings = settings;
        this.time = time;
        this.dispatcher = dispatcher;
        this.speech = speech.FirstOrDefault();
        this.l = l;
        this.logger = logger;
        settings.Changed += (_, key) =>
        {
            if (key is nameof(WorldClockSettings.WorldClockAnnounce) or nameof(WorldClockSettings.WorldClockAnnounceEvery) or nameof(WorldClockSettings.WorldClockPlaces))
                this.Schedule();
        };
    }

    /// <summary>Whether this head has a voice to announce with; Settings offers announcing only where it does.</summary>
    public bool IsSupported => this.speech != null;

    public Task StartAsync(CancellationToken ct)
    {
        this.started = true;
        this.Schedule();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        this.started = false;
        this.StopTimer();
        return Task.CompletedTask;
    }

    /// <summary>
    /// What is said for a place's time: "It's 9:00 PM in Tokyo." in the language shown, the time as this language writes
    /// it. Pure, for the tests.
    /// </summary>
    internal static string Sentence(DateTimeOffset local, string place, Func<string, string, string> format)
        => format(local.ToString("t", CultureInfo.CurrentCulture), place);

    /// <summary>Says the announced city's time now, for Settings' Hear it now; quiet hours don't apply to a press.</summary>
    public Task AnnounceNowAsync() => this.clocks.Announced is { } place ? this.SayAsync(place) : Task.CompletedTask;

    /// <summary>
    /// Sets the timer for the next announcement after <paramref name="after"/> (or now), when a city is announced and
    /// there's a voice to say it.
    /// </summary>
    void Schedule(DateTimeOffset? after = null)
    {
        this.StopTimer();
        if (!this.started || this.speech == null || this.clocks.Announced is not { } place || WorldCities.Zone(place.Zone) is not { } zone)
            return;
        var now = this.time.GetUtcNow();
        var from = after is { } a && a > now ? a : now;
        var next = WorldClockMath.NextAnnouncement(from, zone, this.settings.WorldClockAnnounceEvery);
        this.timer = this.time.CreateTimer(_ => this.dispatcher.Dispatch(() => this.Fire(next)), null, next - now, Timeout.InfiniteTimeSpan);
    }

    /// <summary>
    /// The announcement fell due: said unless it's night here and quiet hours are on, then the next one set from the moment
    /// this one was due (not from now, so a timer firing a hair early can't announce the same minute twice).
    /// </summary>
    void Fire(DateTimeOffset due)
    {
        var here = TimeZoneInfo.ConvertTime(due, this.clocks.Here).TimeOfDay;
        var quiet = this.settings.WorldClockAnnounceQuiet && WorldClockMath.IsQuietHours(here);
        if (this.clocks.Announced is { } place && !quiet)
            _ = this.SayAsync(place, due);
        this.Schedule(due);
    }

    /// <summary>
    /// Says a place's time at <paramref name="at"/> (now when not given). Never cuts in on something already being read
    /// aloud (a translation, say): that announcement is skipped instead.
    /// </summary>
    async Task SayAsync(WorldClockPlace place, DateTimeOffset? at = null)
    {
        if (this.speech == null || this.speech.IsSpeaking || WorldCities.Zone(place.Zone) is not { } zone)
            return;
        var local = TimeZoneInfo.ConvertTime(at ?? this.time.GetUtcNow(), zone);
        try
        {
            var options = new TextToSpeechOptions { Culture = CultureInfo.CurrentUICulture };
            await this.speech.SpeakAsync(Sentence(local, place.Name, this.l.SayFormat), this.speakers?.Apply(options) ?? options).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Announcing the time in {Place} failed", place.Name);
        }
    }

    void StopTimer()
    {
        this.timer?.Dispose();
        this.timer = null;
    }

    public void Dispose() => this.StopTimer();
}

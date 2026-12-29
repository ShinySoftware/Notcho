using Microsoft.Extensions.Logging;
using Notcho.Chips;
using Shiny;

namespace Notcho.Services;

/// <summary>
/// Today's day, from every chip that offers part of it (<see cref="ITodaySource"/>), knowing none of them. It works only while
/// something shows Today (the tab or its widget): then it asks the sources to fetch what's stale every five minutes, looks
/// again every minute for now moving on, and raises <see cref="Changed"/> only when what would show is different.
/// </summary>
[Singleton]
public sealed class TodayService
{
    public const string TabId = "Today";

    static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);
    static readonly TimeSpan RefreshEvery = TimeSpan.FromMinutes(5);

    readonly IReadOnlyList<ITodaySource> sources;
    readonly IDispatcher dispatcher;
    readonly TimeProvider time;
    readonly ILogger<TodayService> logger;
    readonly TodayWrapUp wrapUp;
    EventHandler? changed;
    int listeners;
    ITimer? clock;
    string? shownKey;
    bool pending;
    bool refreshing;
    DateTimeOffset refreshedAt = DateTimeOffset.MinValue;

    public TodayService(IEnumerable<ITodaySource> sources, IDispatcher dispatcher, TimeProvider time, ILogger<TodayService> logger, TodayWrapUp wrapUp)
    {
        this.wrapUp = wrapUp;
        this.sources = sources.OrderBy(s => s.Order).ToList();
        this.dispatcher = dispatcher;
        this.time = time;
        this.logger = logger;
        foreach (var source in this.sources)
            source.Changed += this.OnSourceChanged;
    }

    /// <summary>What shows changed. Listening starts the clock; the last to stop listening stops it.</summary>
    public event EventHandler? Changed
    {
        add
        {
            this.changed += value;
            this.listeners++;
            if (this.listeners == 1)
                this.Start();
        }
        remove
        {
            this.changed -= value;
            this.listeners = Math.Max(0, this.listeners - 1);
            if (this.listeners == 0)
                this.Stop();
        }
    }

    /// <summary>Whether a source by its id can say anything here (the calendar allowed, say).</summary>
    public bool IsAvailable(string id) => this.sources.Any(s => s.Id == id && Safely(s, () => s.IsAvailable, false));

    /// <summary>Whether any source by its id is registered at all: a head without it has nothing to ask for.</summary>
    public bool Has(string id) => this.sources.Any(s => s.Id == id);

    /// <summary>The day as it stands, from what the sources have now.</summary>
    public TodayPlan Plan()
    {
        var now = this.time.GetLocalNow().DateTime;
        var today = DateOnly.FromDateTime(now);
        var available = this.sources.Where(s => Safely(s, () => s.IsAvailable, false)).ToList();
        var entries = available.SelectMany(s => Safely(s, () => s.Entries(today, now).Select(e => (s.Order, e)).ToList(), []));
        var glances = available.SelectMany(s => Safely(s, () => s.Glances(now).ToList(), []));
        return TodayPlan.Arrange(entries, glances, now);
    }

    /// <summary>Asks every source to fetch what's stale, together; one failing doesn't hold up the rest.</summary>
    public async Task RefreshAsync(CancellationToken ct = default)
    {
        if (this.refreshing)
            return;
        this.refreshing = true;
        this.refreshedAt = this.time.GetUtcNow();
        try
        {
            var asks = this.sources
                .Where(s => Safely(s, () => s.IsAvailable, false))
                .Select(async s =>
                {
                    try
                    {
                        await s.RefreshAsync(ct).ConfigureAwait(true);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        this.logger.LogWarning(ex, "Today: {Source} couldn't refresh", s.Id);
                    }
                });
            await Task.WhenAll(asks).ConfigureAwait(true);
        }
        finally
        {
            this.refreshing = false;
        }
        this.Raise();
    }

    /// <summary>A source changed, perhaps off the main thread and several at once: looked at together a moment later.</summary>
    void OnSourceChanged(object? sender, EventArgs e) => this.dispatcher.Dispatch(() =>
    {
        if (this.pending || this.listeners == 0)
            return;
        this.pending = true;
        this.dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(250), () =>
        {
            this.pending = false;
            this.Raise();
        });
    });

    /// <summary>Tells the listeners, if what would show is different from what they last built.</summary>
    void Raise()
    {
        if (this.listeners == 0)
            return;
        var key = this.Key(this.Plan());
        if (key == this.shownKey)
            return;
        this.shownKey = key;
        this.changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Something built Today: what it built is what's shown now.</summary>
    public void Shown(TodayPlan plan) => this.shownKey = this.Key(plan);

    /// <summary>What shows: the plan, and whether the wrap-up is offered, which the minute's look brings on at its hour.</summary>
    string Key(TodayPlan plan) => this.wrapUp.IsOffered ? plan.Key + "|wrap-up" : plan.Key;

    void Start()
    {
        this.clock = this.time.CreateTimer(_ => this.dispatcher.Dispatch(this.Tick), null, Minute, Minute);
        if (this.time.GetUtcNow() - this.refreshedAt > RefreshEvery)
            _ = this.RefreshAsync();
    }

    void Stop()
    {
        this.clock?.Dispose();
        this.clock = null;
    }

    void Tick()
    {
        if (this.listeners == 0)
            return;
        if (this.time.GetUtcNow() - this.refreshedAt > RefreshEvery)
            _ = this.RefreshAsync();
        else
            this.Raise();
    }

    /// <summary>A source's answer, or <paramref name="otherwise"/> when it throws: one chip's fault never empties the day.</summary>
    T Safely<T>(ITodaySource source, Func<T> read, T otherwise)
    {
        try
        {
            return read();
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Today: {Source} failed", source.Id);
            return otherwise;
        }
    }
}

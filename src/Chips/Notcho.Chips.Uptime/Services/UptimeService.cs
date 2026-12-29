using System.Net.NetworkInformation;
using Microsoft.Extensions.Logging;
using Notcho.Views;
using Shiny;

namespace Notcho.Services;

/// <summary>
/// Uptime: checks each watch on its own schedule and keeps its last results in memory, and says when something's wrong so
/// the closed notch turns red (<see cref="INotchAttention"/>), the peek says what, and the deck's key lights.
/// </summary>
/// <remarks>
/// One timer ticks every <see cref="Tick"/>; each tick checks the watches that are due, one check at a time per watch,
/// each due again after <see cref="UptimeRules.NextCheck"/> (jittered, sooner to confirm a failure, backing off while
/// down). Nothing's checked while the computer has no network, and after a sleep the checks due are put off a little, so
/// a network still waking up isn't taken for every site down. While presentation mode is on the notch isn't turned red
/// (the peek still says what's wrong).
/// </remarks>
[Singleton(AsSelf = true)]
public sealed class UptimeService : IChipLifecycle, INotchAttention, IDisposable
{
    public const string TabId = "Uptime";

    /// <summary>How often the schedule is looked at.</summary>
    public static readonly TimeSpan Tick = TimeSpan.FromSeconds(10);

    /// <summary>How long checks are put off after the computer wakes.</summary>
    static readonly TimeSpan AfterWake = TimeSpan.FromSeconds(20);

    readonly UptimeSettings settings;
    readonly IUptimeProbe probe;
    readonly TimeProvider time;
    readonly IPresentationMode? presentation;
    readonly ILogger<UptimeService> logger;
    readonly IDispatcher dispatcher;
    readonly object gate = new();
    readonly Dictionary<string, WatchState> states = [];
    readonly CancellationTokenSource stopping = new();
    ITimer? timer;
    DateTimeOffset lastTick;

    public UptimeService(UptimeSettings settings, IUptimeProbe probe, TimeProvider time, IEnumerable<IPresentationMode> presentation, IDispatcher dispatcher, ILogger<UptimeService> logger)
    {
        this.dispatcher = dispatcher;
        this.settings = settings;
        this.probe = probe;
        this.time = time;
        this.presentation = presentation.FirstOrDefault();
        this.logger = logger;
        settings.Changed += (_, key) =>
        {
            if (key == nameof(UptimeSettings.UptimeWatches))
                this.WatchesChanged();
        };
        if (this.presentation != null)
            this.presentation.Changed += (_, _) => this.Raise();
    }

    /// <summary>What a watch has been through, in memory only.</summary>
    sealed class WatchState
    {
        public List<UptimeResult> History { get; } = [];
        public DateTimeOffset Due { get; set; }
        public bool Checking { get; set; }
        /// <summary>What its results are for, its kind and target: either edited in Settings starts the watch afresh.</summary>
        public string Checks { get; set; } = "";
    }

    /// <summary>A watch was checked, or the watches changed. On the main thread.</summary>
    public event EventHandler? Changed;

    public IReadOnlyList<UptimeWatch> Watches => this.settings.Watches;

    /// <summary>The watch's results so far, oldest first.</summary>
    public IReadOnlyList<UptimeResult> History(string id)
    {
        lock (this.gate)
            return this.states.TryGetValue(id, out var state) ? [.. state.History] : [];
    }

    /// <summary>Whether the watch is being checked now.</summary>
    public bool IsChecking(string id)
    {
        lock (this.gate)
            return this.states.TryGetValue(id, out var state) && state.Checking;
    }

    public UptimeAssessment Assess(UptimeWatch watch) => UptimeRules.Assess(watch, this.History(watch.Id), this.time.GetUtcNow());

    /// <summary>Every watch that's wrong now (see <see cref="UptimeAssessment.IsWrong"/>), the worst first.</summary>
    public IReadOnlyList<(UptimeWatch Watch, UptimeAssessment Assessment)> Wrong()
        => this.Watches.Select(w => (Watch: w, Assessment: this.Assess(w))).Where(p => p.Assessment.IsWrong).OrderByDescending(p => p.Assessment.Health).ToList();

    /// <summary>The worst of the watches given (all of them when null), with how it's doing; null with none.</summary>
    public (UptimeWatch Watch, UptimeAssessment Assessment)? Worst(string? id = null)
    {
        var all = this.Watches.Where(w => id == null || w.Id == id).Select(w => (Watch: w, Assessment: this.Assess(w))).ToList();
        return all.Count == 0 ? null : all.OrderByDescending(p => p.Assessment.Health).First();
    }

    /// <summary>The colour the closed notch is washed in: red while anything's wrong, but never during a presentation.</summary>
    public Color? Attention => this.presentation?.IsOn != true && this.Wrong().Count > 0 ? Ui.Red : null;

    string INotchAttention.Key => this.Attention == null ? "" : "uptime";

    public Task StartAsync(CancellationToken ct)
    {
        this.lastTick = this.time.GetUtcNow();
        this.WatchesChanged();
        this.timer = this.time.CreateTimer(_ => this.OnTick(), null, TimeSpan.FromSeconds(2), Tick);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        this.Dispose();
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        this.timer?.Dispose();
        this.timer = null;
        this.stopping.Cancel();
    }

    /// <summary>Checks one watch now (or every one, with null), whatever their schedule, unless one's being checked already.</summary>
    /// <param name="from">Where it was pressed, for the usage action: <c>notch</c> (the tab, Settings, the deck's key) or <c>phone</c>.</param>
    public void CheckNow(string? id = null, string from = "notch")
    {
        Usage.Action("uptime.check-now", ("from", from));
        var now = this.time.GetUtcNow();
        lock (this.gate)
        {
            foreach (var state in this.states.Where(s => id == null || s.Key == id).Select(s => s.Value))
                state.Due = now;
        }
        this.CheckDue(now);
    }

    /// <summary>
    /// Adds a watch of the kind given for what was typed; false when it can't be watched as one (see
    /// <see cref="UptimeWatch.Normalise(string, UptimeKind)"/>). The usage action says the kind, never the address.
    /// </summary>
    public bool Add(string target, string name, int everyMinutes, UptimeKind kind = UptimeKind.Page)
    {
        if (UptimeWatch.Normalise(target, kind) == null)
            return false;
        this.settings.Watches = [.. this.Watches, UptimeWatch.New(target, name, everyMinutes, kind)];
        Usage.Action("uptime.add", ("kind", UptimeWatch.KindName(kind)));
        return true;
    }

    /// <summary>Whether a port watch on this computer (<c>localhost</c>, <c>127.0.0.1</c> or <c>::1</c>) has this port.</summary>
    public bool WatchesLocalPort(int port)
        => this.Watches.Any(w => w.Kind == UptimeKind.Tcp && w.Port == port && IsThisComputer(w.Host));

    static bool IsThisComputer(string host)
        => host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || host is "127.0.0.1" or "::1" or "[::1]";

    public void Update(string id, Func<UptimeWatch, UptimeWatch> change)
        => this.settings.Watches = this.Watches.Select(w => w.Id == id ? change(w) : w).ToList();

    public void Remove(string id) => this.settings.Watches = this.Watches.Where(w => w.Id != id).ToList();

    /// <summary>Moves a watch one place up the list (a negative step) or down.</summary>
    public void Move(string id, int step)
    {
        var watches = this.Watches.ToList();
        var from = watches.FindIndex(w => w.Id == id);
        var to = from + step;
        if (from < 0 || to < 0 || to >= watches.Count)
            return;
        (watches[from], watches[to]) = (watches[to], watches[from]);
        this.settings.Watches = watches;
    }

    /// <summary>
    /// The watches changed (here, or synced from another computer): a new watch, or one whose kind or target changed, is checked
    /// in the next few seconds, each a little apart; one taken away is forgotten.
    /// </summary>
    void WatchesChanged()
    {
        var watches = this.Watches;
        var now = this.time.GetUtcNow();
        lock (this.gate)
        {
            var kept = watches.Select(w => w.Id).ToHashSet();
            foreach (var gone in this.states.Keys.Where(k => !kept.Contains(k)).ToList())
                this.states.Remove(gone);
            var fresh = watches.Where(w => !this.states.TryGetValue(w.Id, out var known) || known.Checks != ChecksOf(w)).ToList();
            for (var i = 0; i < fresh.Count; i++)
                this.states[fresh[i].Id] = new WatchState { Checks = ChecksOf(fresh[i]), Due = now + TimeSpan.FromSeconds(1 + i * 2 + Random.Shared.NextDouble() * 2) };
        }
        this.Raise();
        if (this.timer != null)
            this.CheckDue(now);
    }

    /// <summary>What a watch's results are for: its kind and its target, so a change to either isn't judged by the old results.</summary>
    static string ChecksOf(UptimeWatch watch) => $"{UptimeWatch.KindName(watch.Kind)}|{watch.Target}";

    void OnTick()
    {
        var now = this.time.GetUtcNow();
        var since = now - this.lastTick;
        this.lastTick = now;
        if (UptimeRules.Slept(since, Tick))
        {
            this.logger.LogInformation("Uptime: woke after {Gap}; checks put off for a moment", since);
            lock (this.gate)
            {
                foreach (var state in this.states.Values.Where(s => s.Due < now + AfterWake))
                    state.Due = now + AfterWake + TimeSpan.FromSeconds(Random.Shared.NextDouble() * 10);
            }
            return;
        }
        this.CheckDue(now);
    }

    /// <summary>Starts a check of every watch that's due and not being checked; none at all while there's no network.</summary>
    void CheckDue(DateTimeOffset now)
    {
        if (this.stopping.IsCancellationRequested || !IsOnline())
            return;
        List<UptimeWatch> due;
        lock (this.gate)
        {
            due = this.Watches.Where(w => this.states.TryGetValue(w.Id, out var s) && !s.Checking && s.Due <= now).ToList();
            foreach (var watch in due)
                this.states[watch.Id].Checking = true;
        }
        foreach (var watch in due)
            _ = this.CheckAsync(watch);
        if (due.Count > 0)
            this.Raise();
    }

    async Task CheckAsync(UptimeWatch watch)
    {
        UptimeResult result;
        using (Usage.Time("uptime.check"))
            result = await this.probe.CheckAsync(watch, this.stopping.Token).ConfigureAwait(false);

        var wasWrong = this.Assess(watch).IsWrong;
        lock (this.gate)
        {
            if (this.states.TryGetValue(watch.Id, out var state) && state.Checks == ChecksOf(watch))
            {
                state.Checking = false;
                state.History.Add(result);
                if (state.History.Count > UptimeRules.HistoryLength)
                    state.History.RemoveRange(0, state.History.Count - UptimeRules.HistoryLength);
                state.Due = this.time.GetUtcNow() + UptimeRules.NextCheck(watch, UptimeRules.FailuresInRow(state.History), Random.Shared.NextDouble());
            }
        }
        var isWrong = this.Assess(watch).IsWrong;
        if (isWrong != wasWrong)
            Usage.Action(isWrong ? "uptime.wrong" : "uptime.right");
        this.Raise();
    }

    /// <summary>Whether any network is up: when none is, every check would fail and tell the person nothing they don't know.</summary>
    static bool IsOnline()
    {
        try
        {
            return NetworkInterface.GetIsNetworkAvailable();
        }
        catch (NetworkInformationException)
        {
            return true;
        }
    }

    void Raise() => this.dispatcher.Dispatch(() => this.Changed?.Invoke(this, EventArgs.Empty));
}

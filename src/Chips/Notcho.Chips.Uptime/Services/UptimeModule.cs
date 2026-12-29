using System.Collections.Concurrent;
using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Notcho.Deck;
using Notcho.Deck.Modules;
using Shiny.UniversalHubs;

namespace Notcho.Services;

/// <summary>
/// The Uptime page on the server: a hub (<see cref="IUptimeHub"/>, at <c>/api/p/uptime</c>) for a paired phone showing the
/// watches as they are, with a Check now. Each phone gets every watch on joining and whenever a check starts or ends or
/// the watches change, the latest only (a phone that falls behind skips to now).
/// </summary>
/// <remarks>
/// It names no <see cref="IDeckPageModule.Grant"/>, so any paired phone may use it: the page only reads what the tab shows
/// (each watch's name, how it's doing, when it was checked and how long that took, never its address), and its one action,
/// Check now, only checks sooner what's checked anyway, a watch being checked already left to finish. Nothing on it adds,
/// edits or removes a watch, reads the computer or acts on it, so there's nothing for a phone to be allowed phone by
/// phone; pairing it is the person's say that it's theirs.
/// </remarks>
public sealed class UptimeModule : IDeckHubModule
{
    readonly IDeckUptime uptime;
    readonly ILogger logger;
    readonly ConcurrentDictionary<string, Connection> connections = new();

    public UptimeModule(DeckUptime uptime, ILogger<UptimeModule> logger) : this((IDeckUptime)uptime, logger)
    {
    }

    /// <summary>Over any <see cref="IDeckUptime"/>: the tests' fake.</summary>
    internal UptimeModule(IDeckUptime uptime, ILogger logger)
    {
        this.uptime = uptime;
        this.logger = logger;
        // The hub reaches this module through the hub server's DI.
        this.Hub = DeckHub.For<UptimeHub>(services => services.AddSingleton(this));
        uptime.Changed += (_, _) => this.Broadcast();
    }

    public string Id => UptimeRoutes.Module;

    public DeckPageInfo Info => new(this.uptime.PageName, "waveform.path.ecg");

    /// <summary>Always: the module only exists while the Uptime chip runs, and every head can check its watches.</summary>
    public bool IsShown => true;

    /// <summary>Never raised: nothing about the computer stops it showing while the chip runs.</summary>
    public event EventHandler? Changed
    {
        add { }
        remove { }
    }

    public DeckHub Hub { get; }

    /// <summary>The phones joined now.</summary>
    public int Listeners => this.connections.Count;

    /// <summary>A phone joined: it gets every watch now, then every change. Joining again starts it over.</summary>
    internal void Join(IUptimeListener listener)
    {
        var connection = new Connection(listener);
        if (this.connections.TryRemove(listener.Id, out var before))
            before.Close();
        this.connections[listener.Id] = connection;
        connection.Post(this.uptime.Snapshot());
        connection.Start();
    }

    /// <summary>A phone's connection ended (it went, was revoked, its page was hidden, or the server stopped).</summary>
    internal void Leave(string id)
    {
        if (this.connections.TryRemove(id, out var connection))
            connection.Close();
    }

    /// <summary>A phone's Check now: one watch by its id, or all of them with an empty id; an id that isn't a watch does nothing.</summary>
    internal void CheckNow(string? id)
    {
        try
        {
            this.uptime.CheckNow(String.IsNullOrWhiteSpace(id) ? null : id.Trim());
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Couldn't pass a phone's Check now on");
        }
    }

    void Broadcast()
    {
        if (this.connections.IsEmpty)
            return;
        var board = this.uptime.Snapshot();
        foreach (var connection in this.connections.Values)
            connection.Post(board);
    }

    /// <summary>
    /// A watch as a phone shows it: how it's doing and why, by value, its last response time, and how long ago it was
    /// checked as of <paramref name="now"/>.
    /// </summary>
    public static UptimeWatchView View(UptimeWatch watch, UptimeAssessment assessment, bool checking, DateTimeOffset now)
    {
        var last = assessment.Last;
        int? ago = last == null ? null : (int)Math.Max(0, Math.Floor((now - last.At).TotalSeconds));
        int? took = last?.Took is { } t ? (int)Math.Round(t.TotalMilliseconds) : null;
        var why = last == null || last.Up ? UptimeWhy.None : Why(last.Problem);
        return new UptimeWatchView(watch.Id, watch.Title, Check(watch.Kind), State(assessment.Health), why, last?.Status, took, ago, assessment.CertificateDays, checking);
    }

    /// <summary>Every watch, in the person's order, with how many are wrong.</summary>
    public static UptimeBoard Board(IReadOnlyList<(UptimeWatch Watch, UptimeAssessment Assessment, bool Checking)> watches, DateTimeOffset now)
        => new([.. watches.Select(w => View(w.Watch, w.Assessment, w.Checking, now))], watches.Count(w => w.Assessment.IsWrong));

    /// <summary>The wire's kinds, by name, so a kind added to one and not the other is caught (<c>UptimeModuleTests</c>).</summary>
    internal static UptimeCheck Check(UptimeKind kind) => kind switch
    {
        UptimeKind.Certificate => UptimeCheck.Certificate,
        UptimeKind.Tcp => UptimeCheck.Tcp,
        UptimeKind.Dns => UptimeCheck.Dns,
        UptimeKind.Ping => UptimeCheck.Ping,
        _ => UptimeCheck.Page
    };

    internal static UptimeState State(UptimeHealth health) => health switch
    {
        UptimeHealth.Up => UptimeState.Up,
        UptimeHealth.Failing => UptimeState.Failing,
        UptimeHealth.Expiring => UptimeState.Expiring,
        UptimeHealth.Certificate => UptimeState.Certificate,
        UptimeHealth.Down => UptimeState.Down,
        _ => UptimeState.Unknown
    };

    internal static UptimeWhy Why(UptimeProblem problem) => problem switch
    {
        UptimeProblem.Timeout => UptimeWhy.Timeout,
        UptimeProblem.Unreachable => UptimeWhy.Unreachable,
        UptimeProblem.Status => UptimeWhy.Status,
        UptimeProblem.MissingText => UptimeWhy.MissingText,
        UptimeProblem.Refused => UptimeWhy.Refused,
        UptimeProblem.NoAddress => UptimeWhy.NoAddress,
        UptimeProblem.WrongAddress => UptimeWhy.WrongAddress,
        UptimeProblem.NotAllowed => UptimeWhy.NotAllowed,
        _ => UptimeWhy.None
    };

    /// <summary>
    /// One phone. What's waiting to go to it is one slot, not a queue: the latest board, replacing the one before. Its pump
    /// pushes one at a time, so a phone (or a link) that falls behind skips to now rather than replaying the past.
    /// </summary>
    sealed class Connection(IUptimeListener listener)
    {
        /// <summary>Rung when the slot fills; one ring covers any number of fills before the pump wakes.</summary>
        readonly Channel<bool> wake = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
        UptimeBoard? waiting;

        public void Post(UptimeBoard board)
        {
            lock (this)
                this.waiting = board;
            this.wake.Writer.TryWrite(true);
        }

        public void Start() => _ = Task.Run(this.PumpAsync);

        public void Close() => this.wake.Writer.TryComplete();

        async Task PumpAsync()
        {
            await foreach (var _ in this.wake.Reader.ReadAllAsync())
            {
                UptimeBoard? board;
                lock (this)
                {
                    board = this.waiting;
                    this.waiting = null;
                }
                try
                {
                    if (board != null)
                        await listener.ChangedAsync(board);
                }
                catch (Exception)
                {
                    // The phone's link went mid-push: whatever comes next is the latest anyway, and leaving ends this.
                }
            }
        }
    }
}

/// <summary>
/// The computer's side of the uptime hub: what a phone is told, and the one thing it may ask. Kept behind an interface so
/// the module can be tested with a fake.
/// </summary>
interface IDeckUptime
{
    /// <summary>The Uptime page's name, for Settings ▸ Paired Devices.</summary>
    string PageName { get; }

    /// <summary>Every watch as a phone shows it, as it is now. Read on any thread.</summary>
    UptimeBoard Snapshot();

    /// <summary>Checks a watch now (every one with null). Called on the hub's threads.</summary>
    void CheckNow(string? id);

    /// <summary>A check started or ended, or the watches changed. Any thread.</summary>
    event EventHandler? Changed;
}

/// <summary>Uptime's watches, as the uptime module sees them.</summary>
public sealed class DeckUptime : IDeckUptime
{
    readonly UptimeService uptime;
    readonly TimeProvider time;
    readonly IDispatcher dispatcher;
    readonly UptimeChipLocalized l;

    public DeckUptime(UptimeService uptime, TimeProvider time, IDispatcher dispatcher, UptimeChipLocalized l)
    {
        this.uptime = uptime;
        this.time = time;
        this.dispatcher = dispatcher;
        this.l = l;
        uptime.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public string PageName => this.l.Uptime;

    public event EventHandler? Changed;

    public UptimeBoard Snapshot()
        => UptimeModule.Board([.. this.uptime.Watches.Select(w => (w, this.uptime.Assess(w), this.uptime.IsChecking(w.Id)))], this.time.GetUtcNow());

    /// <summary>On the main thread, where the tab and the deck's key check from too.</summary>
    public void CheckNow(string? id) => this.dispatcher.Dispatch(() => this.uptime.CheckNow(id, "phone"));
}

/// <summary>One phone on the Uptime page, as the module pushes to it: its hub connection (or the tests' memory).</summary>
interface IUptimeListener
{
    /// <summary>Its connection id.</summary>
    string Id { get; }

    /// <summary>Done once the push has gone out (or been kept for a phone that dropped and may come back).</summary>
    Task ChangedAsync(UptimeBoard board);
}

/// <summary>
/// The uptime hub: a new one for every call, in the hub server's DI (the Deck server's, which checked the phone before it
/// got here). Everything it does is the module's.
/// </summary>
sealed class UptimeHub(UptimeModule module, IHubContext<UptimeHub> context) : UniversalHub<IUptimeHub>
{
    public Task Join()
    {
        module.Join(new Listener(this.Context.ConnectionId, context));
        return Task.CompletedTask;
    }

    public Task CheckNow(string id)
    {
        module.CheckNow(id);
        return Task.CompletedTask;
    }

    public override Task OnDisconnectedAsync(HubConnection connection, HubDisconnect disconnect)
    {
        module.Leave(connection.Id);
        return Task.CompletedTask;
    }

    /// <summary>A phone's connection, pushed to through the hub's context (a hub itself lasts one call).</summary>
    sealed class Listener(string id, IHubContext<UptimeHub> context) : IUptimeListener
    {
        public string Id => id;

        public Task ChangedAsync(UptimeBoard board) => context.Clients.Client(id).Changed(board);
    }
}

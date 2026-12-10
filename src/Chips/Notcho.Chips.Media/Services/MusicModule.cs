using System.Collections.Concurrent;
using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Notcho.Deck;
using Notcho.Deck.Modules;
using Shiny.UniversalHubs;

namespace Notcho.Services;

/// <summary>
/// The Music page on the server: a hub (<see cref="IMusicHub"/>, at <c>/api/p/music</c>) for a paired phone showing what
/// the computer plays and driving it, with the artwork as a file (<see cref="IDeckFiles"/>). Each phone gets the whole
/// view on joining and on every change. The position isn't streamed: the phone carries it forward, and the module checks
/// once every <see cref="CheckEvery"/> while a phone is joined whether it jumped (a seek, from the phone or the
/// computer), which the player doesn't count as a change. Shown whenever the Media chip runs: nothing playing is the
/// phone's to say.
/// </summary>
public sealed class MusicModule : IDeckHubModule, IDeckFiles
{
    /// <summary>How often the position is checked for a jump while a phone is joined.</summary>
    public static readonly TimeSpan CheckEvery = TimeSpan.FromSeconds(1);

    /// <summary>A position this far from where the last view put it by now is a jump, and the phones hear it.</summary>
    public const double JumpSeconds = 1.5;

    readonly IDeckMusic music;
    readonly TimeProvider time;
    readonly ILogger logger;
    readonly ConcurrentDictionary<string, Connection> connections = new();
    readonly Lock gate = new();
    MusicView? lastSent;
    DateTimeOffset lastSentAt;
    ITimer? check;

    public MusicModule(DeckMusic music, TimeProvider time, ILogger<MusicModule> logger) : this((IDeckMusic)music, time, logger)
    {
    }

    /// <summary>Over any <see cref="IDeckMusic"/>: the tests' fake, with their clock.</summary>
    internal MusicModule(IDeckMusic music, TimeProvider time, ILogger logger)
    {
        this.music = music;
        this.time = time;
        this.logger = logger;
        // The hub reaches this module through the hub server's DI.
        this.Hub = DeckHub.For<MusicHub>(services => services.AddSingleton(this));
        music.Changed += (_, _) => this.Broadcast(this.music.Snapshot());
    }

    public string Id => MusicRoutes.Module;

    public DeckPageInfo Info => new(this.music.PageName, "music.note");

    /// <summary>Always: the module only exists while the Media chip runs, and every computer has a player to follow.</summary>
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

    /// <summary>A phone joined: it gets the whole view now, then every change. Joining again starts it over.</summary>
    internal void Join(IMusicListener listener)
    {
        var connection = new Connection(listener);
        if (this.connections.TryRemove(listener.Id, out var before))
            before.Close();
        this.connections[listener.Id] = connection;
        var view = this.music.Snapshot();
        connection.Post(view);
        connection.Start();
        lock (this.gate)
        {
            // The first phone: what it was told is what the checks measure against.
            if (this.lastSent == null)
            {
                this.lastSent = view;
                this.lastSentAt = this.time.GetUtcNow();
            }
            this.check ??= this.time.CreateTimer(_ => this.CheckPosition(), null, CheckEvery, CheckEvery);
        }
    }

    /// <summary>A phone's connection ended (it went, was revoked, its page was hidden, or the server stopped).</summary>
    internal void Leave(string id)
    {
        if (this.connections.TryRemove(id, out var connection))
            connection.Close();
        lock (this.gate)
        {
            if (!this.connections.IsEmpty)
                return;
            this.check?.Dispose();
            this.check = null;
            this.lastSent = null;
        }
    }

    /// <summary>A phone's command, as it came: checked here (a seek kept within the track), anything else ignored.</summary>
    internal void Do(MusicCommand command)
    {
        if (command.Checked(this.music.Snapshot().Duration) is not { } checkedCommand)
            return;
        try
        {
            this.music.Do(checkedCommand);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Couldn't pass a phone's music command on");
        }
    }

    public ValueTask<DeckFile?> GetAsync(string deviceId, string name, CancellationToken ct) => ValueTask.FromResult(this.music.Artwork(name));

    /// <summary>Every phone gets this view, and it's what the next check measures the position against.</summary>
    void Broadcast(MusicView view)
    {
        if (this.connections.IsEmpty)
            return;
        lock (this.gate)
        {
            this.lastSent = view;
            this.lastSentAt = this.time.GetUtcNow();
        }
        foreach (var connection in this.connections.Values)
            connection.Post(view);
    }

    /// <summary>The position now against where the last view puts it by now: sent again when it jumped, or anything else moved.</summary>
    void CheckPosition()
    {
        if (this.connections.IsEmpty)
            return;
        MusicView? last;
        DateTimeOffset at;
        lock (this.gate)
        {
            last = this.lastSent;
            at = this.lastSentAt;
        }
        var now = this.music.Snapshot();
        if (last == null || Jumped(last, now, this.time.GetUtcNow() - at))
            this.Broadcast(now);
    }

    /// <summary>Anything but the position differs, or the position isn't within <see cref="JumpSeconds"/> of where it'd be.</summary>
    internal static bool Jumped(MusicView last, MusicView now, TimeSpan since)
    {
        if (last with { Position = 0 } != now with { Position = 0 })
            return true;
        var expected = last.Position + (last.IsPlaying ? since.TotalSeconds : 0);
        if (last.Duration > 0)
            expected = Math.Min(expected, last.Duration);
        return Math.Abs(now.Position - expected) > JumpSeconds;
    }

    /// <summary>
    /// One phone. What's waiting to go to it is one slot, not a queue: the latest view, replacing the one before. Its pump
    /// pushes one at a time, so a phone (or a link) that falls behind skips to now rather than replaying the past.
    /// </summary>
    sealed class Connection(IMusicListener listener)
    {
        /// <summary>Rung when the slot fills; one ring covers any number of fills before the pump wakes.</summary>
        readonly Channel<bool> wake = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
        MusicView? waiting;

        public void Post(MusicView view)
        {
            lock (this)
                this.waiting = view;
            this.wake.Writer.TryWrite(true);
        }

        public void Start() => _ = Task.Run(this.PumpAsync);

        public void Close() => this.wake.Writer.TryComplete();

        async Task PumpAsync()
        {
            await foreach (var _ in this.wake.Reader.ReadAllAsync())
            {
                MusicView? view;
                lock (this)
                {
                    view = this.waiting;
                    this.waiting = null;
                }
                try
                {
                    if (view != null)
                        await listener.ChangedAsync(view);
                }
                catch (Exception)
                {
                    // The phone's link went mid-push: whatever comes next is the latest anyway, and leaving ends this.
                }
            }
        }
    }
}

/// <summary>One phone on the Music page, as the module pushes to it: its hub connection (or the tests' memory).</summary>
interface IMusicListener
{
    /// <summary>Its connection id.</summary>
    string Id { get; }

    /// <summary>Done once the push has gone out (or been kept for a phone that dropped and may come back).</summary>
    Task ChangedAsync(MusicView view);
}

/// <summary>
/// The music hub: a new one for every call, in the hub server's DI (the Deck server's, which checked the phone before it
/// got here). Everything it does is the module's.
/// </summary>
sealed class MusicHub(MusicModule module, IHubContext<MusicHub> context) : UniversalHub<IMusicHub>
{
    public Task Join()
    {
        module.Join(new Listener(this.Context.ConnectionId, context));
        return Task.CompletedTask;
    }

    public Task Do(MusicCommand command)
    {
        module.Do(command);
        return Task.CompletedTask;
    }

    public override Task OnDisconnectedAsync(HubConnection connection, HubDisconnect disconnect)
    {
        module.Leave(connection.Id);
        return Task.CompletedTask;
    }

    /// <summary>A phone's connection, pushed to through the hub's context (a hub itself lasts one call).</summary>
    sealed class Listener(string id, IHubContext<MusicHub> context) : IMusicListener
    {
        public string Id => id;

        public Task ChangedAsync(MusicView view) => context.Clients.Client(id).Changed(view);
    }
}

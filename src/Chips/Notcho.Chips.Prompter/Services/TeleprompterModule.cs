using System.Collections.Concurrent;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Notcho.Deck;
using Notcho.Deck.Modules;

namespace Notcho.Services;

/// <summary>
/// The Prompter page's Script mode on the server (<c>/api/p/teleprompter</c>): a paired phone reading the notch's script
/// in step with it, and driving it. Each phone gets the whole state on connecting and on every change, and the place,
/// coalesced to one frame per <see cref="PositionEvery"/>, as it moves. Shown whenever the Prompter chip runs: an empty
/// script is the phone's to explain.
/// </summary>
public sealed class TeleprompterModule : IDeckPageModule
{
    /// <summary>
    /// The place goes out at most this often: smooth enough for the phone to glide between (it has the rate), few enough
    /// for a slow phone. The notch moves ~30 times a second.
    /// </summary>
    public static readonly TimeSpan PositionEvery = TimeSpan.FromMilliseconds(66);

    /// <summary>
    /// A command is a few dozen bytes. Room for a couple of seconds of places behind a state, so the server's outbox
    /// (which drops the oldest) doesn't lose the script to a phone that stalls briefly.
    /// </summary>
    static readonly DeckSocketOptions SocketOptions = new() { MaxFrame = 1024, Outbox = 32 };

    readonly IDeckTeleprompter prompter;
    readonly TimeProvider time;
    readonly ILogger logger;
    readonly ConcurrentDictionary<Connection, byte> connections = new();
    readonly Lock gate = new();
    DateTimeOffset lastPosition = DateTimeOffset.MinValue;
    ITimer? flush;

    public TeleprompterModule(DeckTeleprompter prompter, TimeProvider time, ILogger<TeleprompterModule> logger) : this((IDeckTeleprompter)prompter, time, logger)
    {
    }

    /// <summary>Over any <see cref="IDeckTeleprompter"/>: the tests' fake, with their clock.</summary>
    internal TeleprompterModule(IDeckTeleprompter prompter, TimeProvider time, ILogger logger)
    {
        this.prompter = prompter;
        this.time = time;
        this.logger = logger;
        prompter.Changed += (_, _) => this.OnChanged();
        prompter.Moved += (_, _) => this.OnMoved();
    }

    public string Id => TeleprompterRoutes.Module;

    public DeckPageInfo Info => new(this.prompter.PageName, "text.alignleft");

    /// <summary>Always: the module only exists while the Prompter chip runs, and every computer can scroll a script.</summary>
    public bool IsShown => true;

    /// <summary>Never raised: nothing about the computer stops it showing while the chip runs.</summary>
    public event EventHandler? Changed
    {
        add { }
        remove { }
    }

    public DeckSocketOptions Socket => SocketOptions;

    /// <summary>The phones reading along now.</summary>
    public int Readers => this.connections.Count;

    public async Task RunAsync(IDeckPeer peer, CancellationToken closed)
    {
        var connection = new Connection(peer);
        this.connections[connection] = 0;
        connection.Post(TeleprompterFrame.State(this.prompter.Snapshot()));
        var pump = connection.PumpAsync(closed);
        try
        {
            await foreach (var frame in peer.ReceiveAsync(TeleprompterJson.Default.TeleprompterFrame))
            {
                if (TeleprompterCommand.From(frame) is { } command)
                    this.Do(command);
            }
        }
        finally
        {
            this.connections.TryRemove(connection, out _);
            connection.Close();
            await pump;
        }
    }

    void Do(TeleprompterCommand command)
    {
        try
        {
            this.prompter.Do(command);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Couldn't pass a phone's teleprompter command on");
        }
    }

    /// <summary>Anything but the place changed: every phone gets the whole state again, the script included.</summary>
    void OnChanged()
    {
        if (this.connections.IsEmpty)
            return;
        var frame = TeleprompterFrame.State(this.prompter.Snapshot());
        foreach (var connection in this.connections.Keys)
            connection.Post(frame);
    }

    /// <summary>
    /// The place moved: out now when the last went long enough ago, else once that time is up, with wherever it is by
    /// then. However often it moves, a phone gets at most one place per interval, and never a queue of old ones.
    /// </summary>
    void OnMoved()
    {
        if (this.connections.IsEmpty)
            return;
        lock (this.gate)
        {
            // One already waiting will send the latest.
            if (this.flush != null)
                return;
            var wait = this.lastPosition + PositionEvery - this.time.GetUtcNow();
            if (wait > TimeSpan.Zero)
            {
                this.flush = this.time.CreateTimer(_ => this.FlushPosition(), null, wait, Timeout.InfiniteTimeSpan);
                return;
            }
        }
        this.FlushPosition();
    }

    void FlushPosition()
    {
        lock (this.gate)
        {
            this.flush?.Dispose();
            this.flush = null;
            this.lastPosition = this.time.GetUtcNow();
        }
        var frame = TeleprompterFrame.Position(this.prompter.Snapshot());
        foreach (var connection in this.connections.Keys)
            connection.Move(frame);
    }

    /// <summary>
    /// One phone. What's waiting to go to it is two slots, not a queue: the latest state and the latest place, each
    /// replacing the one before. Its pump hands them to the peer one at a time, so a phone (or transport) that falls
    /// behind skips to now rather than replaying the past.
    /// </summary>
    sealed class Connection(IDeckPeer peer)
    {
        /// <summary>Rung when a slot fills; one ring covers any number of fills before the pump wakes.</summary>
        readonly Channel<bool> wake = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
        TeleprompterFrame? state;
        TeleprompterFrame? position;

        /// <summary>The whole state. It carries the place too, so a place waiting to go is stale now.</summary>
        public void Post(TeleprompterFrame frame)
        {
            lock (this)
            {
                this.state = frame;
                this.position = null;
            }
            this.wake.Writer.TryWrite(true);
        }

        public void Move(TeleprompterFrame frame)
        {
            lock (this)
                this.position = frame;
            this.wake.Writer.TryWrite(true);
        }

        public void Close() => this.wake.Writer.TryComplete();

        public async Task PumpAsync(CancellationToken closed)
        {
            try
            {
                await foreach (var _ in this.wake.Reader.ReadAllAsync(closed))
                {
                    foreach (var frame in this.Take())
                        await peer.SendAsync(frame, TeleprompterJson.Default.TeleprompterFrame);
                }
            }
            catch (OperationCanceledException)
            {
                // The phone went, was revoked, or the server stopped.
            }
        }

        /// <summary>What's waiting, state first, emptying the slots.</summary>
        IReadOnlyList<TeleprompterFrame> Take()
        {
            lock (this)
            {
                var frames = new[] { this.state, this.position }.OfType<TeleprompterFrame>().ToList();
                this.state = null;
                this.position = null;
                return frames;
            }
        }
    }
}

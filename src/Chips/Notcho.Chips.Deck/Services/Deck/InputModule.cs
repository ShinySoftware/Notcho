using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Notcho.Deck;
using Notcho.Deck.Modules;

namespace Notcho.Services.Deck;

/// <summary>
/// The Remote page's module (<c>/api/p/remote</c>): a paired phone moving this computer's pointer and typing. The socket
/// stays open while the phone is refused, saying why, so it goes live the moment the computer allows it. However the socket
/// ends, whatever it held is let go, so a phone that drops mid-drag never leaves a button pressed.
/// </summary>
public sealed class InputModule : IDeckSocketModule
{
    static readonly DeckSocketOptions SocketOptions = new() { MaxFrame = 16 * 1024, Outbox = 16 };

    readonly IDeckInput input;
    readonly ILogger logger;
    readonly ConcurrentDictionary<Connection, byte> connections = new();

    public InputModule(DeckInput input, ILogger<InputModule> logger) : this((IDeckInput)input, logger)
    {
    }

    /// <summary>Over any <see cref="IDeckInput"/>: the tests' fake.</summary>
    internal InputModule(IDeckInput input, ILogger logger)
    {
        this.input = input;
        this.logger = logger;
        input.AccessChanged += (_, _) => this.UpdateAll();
    }

    public string Id => InputRoutes.Module;

    public DeckPageInfo Info => new(this.input.PageName, "keyboard");

    /// <summary>
    /// Only where the computer can be driven at all. Switched off, or this phone not given it, the page stays and says so:
    /// hidden, the phone would have no way to find it.
    /// </summary>
    public bool IsShown => this.input.IsAvailable;

    /// <summary>Never raised: whether the computer can be driven doesn't change while Notcho runs.</summary>
    public event EventHandler? Changed
    {
        add { }
        remove { }
    }

    public DeckSocketOptions Socket => SocketOptions;

    /// <summary>The paired phones driving the mouse and keyboard now: connected, and allowed to.</summary>
    public IReadOnlyCollection<string> DrivingDeviceIds => this.connections.Keys.Where(c => c.Access == InputAccess.Allowed).Select(c => c.Peer.DeviceId).Distinct().ToList();

    /// <summary>A phone connected, left, or was allowed or refused. May be raised on any thread.</summary>
    public event EventHandler? DrivingChanged;

    public async Task RunAsync(IDeckPeer peer, CancellationToken closed)
    {
        var connection = new Connection(peer);
        this.connections[connection] = 0;
        this.Update(connection);
        try
        {
            await foreach (var frame in peer.ReceiveAsync(InputJson.Default.InputFrame))
            {
                var command = InputParser.Parse(frame);
                if (command != null)
                    this.Apply(connection, command);
            }
        }
        finally
        {
            this.connections.TryRemove(connection, out _);
            this.Release(connection);
            this.DrivingChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    void Apply(Connection connection, InputCommand command)
    {
        lock (connection)
        {
            if (connection.Access != InputAccess.Allowed || !connection.Latch.Track(command))
                return;
        }
        try
        {
            this.input.Apply(connection.Peer.DeviceId, command);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Couldn't apply {Command} from a phone", command.GetType().Name);
        }
    }

    /// <summary>Lets go of whatever the socket held: it's closing, or it was just refused.</summary>
    void Release(Connection connection)
    {
        IReadOnlyList<InputCommand> ups;
        lock (connection)
            ups = connection.Latch.Release();
        foreach (var up in ups)
        {
            try
            {
                this.input.Apply(connection.Peer.DeviceId, up);
            }
            catch (Exception ex)
            {
                this.logger.LogWarning(ex, "Couldn't let go of a button a phone held");
            }
        }
    }

    void UpdateAll()
    {
        foreach (var connection in this.connections.Keys)
            this.Update(connection);
    }

    /// <summary>Tells the phone where it stands, when that's changed (and the first time).</summary>
    void Update(Connection connection)
    {
        var access = this.input.Access(connection.Peer.DeviceId);
        bool released;
        lock (connection)
        {
            if (connection.Told && connection.Access == access)
                return;
            released = connection.Access == InputAccess.Allowed && access != InputAccess.Allowed;
            connection.Access = access;
            connection.Told = true;
        }
        if (released)
            this.Release(connection);

        var frame = access == InputAccess.Allowed
            ? new InputFrame(InputMessages.Ready, Os: this.input.System)
            : new InputFrame(InputMessages.Denied, Os: this.input.System, Why: InputParser.Denial(access), Message: this.input.Explain(access));
        // Queued, never awaited on the network: the server's outbox drops the oldest for a slow phone.
        _ = connection.Peer.SendAsync(frame, InputJson.Default.InputFrame);
        this.DrivingChanged?.Invoke(this, EventArgs.Empty);
    }

    sealed class Connection(IDeckPeer peer)
    {
        public IDeckPeer Peer { get; } = peer;

        public InputLatch Latch { get; } = new();

        /// <summary>Under the connection's lock.</summary>
        public InputAccess Access { get; set; } = InputAccess.Off;

        /// <summary>Whether the phone has been told where it stands yet. Under the connection's lock.</summary>
        public bool Told { get; set; }
    }
}

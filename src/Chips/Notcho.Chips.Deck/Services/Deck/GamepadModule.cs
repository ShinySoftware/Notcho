using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Notcho.Deck;
using Notcho.Deck.Modules;

namespace Notcho.Services.Deck;

/// <summary>
/// The Gamepad page's module (<c>/api/p/gamepad</c>): a paired phone's on-screen controller becoming a controller on the
/// computer. While controllers are off (or four phones are playing) the socket stays open saying why, and becomes a
/// controller the moment it can. However it closes, the controller is unplugged, so nothing stays held.
/// </summary>
public sealed class GamepadModule : IDeckSocketModule
{
    /// <summary>A controller's frame is a few dozen bytes, sent many times a second.</summary>
    static readonly DeckSocketOptions SocketOptions = new() { MaxFrame = 4 * 1024, Outbox = 8 };

    readonly IDeckGamepads pads;
    readonly ILogger logger;
    readonly ConcurrentDictionary<Connection, byte> connections = new();

    public GamepadModule(DeckGamepads pads, ILogger<GamepadModule> logger) : this((IDeckGamepads)pads, logger)
    {
    }

    /// <summary>Over any <see cref="IDeckGamepads"/>: the tests' fake.</summary>
    internal GamepadModule(IDeckGamepads pads, ILogger logger)
    {
        this.pads = pads;
        this.logger = logger;
        pads.AccessChanged += (_, _) => this.UpdateAll();
    }

    public string Id => GamepadRoutes.Module;

    public DeckPageInfo Info => new(this.pads.PageName, "gamecontroller.fill");

    /// <summary>Only where the computer can make controllers at all. Switched off, the page stays and says so.</summary>
    public bool IsShown => this.pads.IsAvailable;

    /// <summary>Never raised: whether the computer can make controllers doesn't change while Notcho runs.</summary>
    public event EventHandler? Changed
    {
        add { }
        remove { }
    }

    public DeckSocketOptions Socket => SocketOptions;

    /// <summary>The phones that are controllers now, by device, and which player each is.</summary>
    public IReadOnlyList<(string DeviceId, int Player)> Players
        => this.connections.Keys.Select(c => c.Pad is { } pad ? (c.Peer.DeviceId, pad.Player) : default).Where(p => p.DeviceId != null).OrderBy(p => p.Player).ToList();

    public async Task RunAsync(IDeckPeer peer, CancellationToken closed)
    {
        var connection = new Connection(peer);
        this.connections[connection] = 0;
        this.Update(connection);
        try
        {
            var pads = peer.ReceiveAsync(GamepadJson.Default.GamepadFrame).Where(f => f.T == GamepadMessages.Pad);
            await foreach (var frame in pads)
                connection.Update(GamepadState.From(frame), this.logger);
        }
        finally
        {
            this.connections.TryRemove(connection, out _);
            connection.Leave();
        }
    }

    void UpdateAll()
    {
        foreach (var connection in this.connections.Keys)
            this.Update(connection);
    }

    /// <summary>
    /// Plugs a controller in for the phone when it may have one (and unplugs it when it may not any more), then tells the
    /// phone where it stands, when that's changed. A phone turned away because four were playing is let in when one leaves.
    /// </summary>
    void Update(Connection connection)
    {
        var access = this.pads.Access;
        GamepadFrame frame;
        lock (connection)
        {
            // Walked from a snapshot: the phone may have gone since. Checked under the lock its cleanup takes, so a
            // controller is never plugged in for a socket that's already closed (and then never unplugged).
            if (connection.Gone)
                return;
            if (access != GamepadAccess.Allowed)
            {
                connection.UnplugLocked();
                if (connection.Told == access.ToString())
                    return;
                connection.Told = access.ToString();
                frame = new GamepadFrame(GamepadMessages.Denied, Kind: this.pads.Kind, Why: Denial(access), Message: this.pads.Explain(access));
            }
            else if (connection.Pad is { } pad)
            {
                if (connection.Told == "ready")
                    return;
                connection.Told = "ready";
                frame = new GamepadFrame(GamepadMessages.Ready, Player: pad.Player, Rumble: pad.CanRumble, Kind: this.pads.Kind);
            }
            else if (this.pads.Join(connection.Peer.DeviceId) is { } joined)
            {
                connection.Plug(joined, SendRumble);
                connection.Told = "ready";
                frame = new GamepadFrame(GamepadMessages.Ready, Player: joined.Player, Rumble: joined.CanRumble, Kind: this.pads.Kind);
            }
            else
            {
                if (connection.Told == "full")
                    return;
                connection.Told = "full";
                frame = new GamepadFrame(GamepadMessages.Denied, Kind: this.pads.Kind, Why: GamepadDenials.Full, Message: this.pads.Full);
            }
        }
        _ = connection.Peer.SendAsync(frame, GamepadJson.Default.GamepadFrame);
    }

    static void SendRumble(Connection connection, double strong, double weak)
    {
        var frame = new GamepadFrame(GamepadMessages.Rumble, Strong: Math.Clamp(strong, 0, 1), Weak: Math.Clamp(weak, 0, 1));
        _ = connection.Peer.SendAsync(frame, GamepadJson.Default.GamepadFrame);
    }

    static string Denial(GamepadAccess access) => access switch
    {
        GamepadAccess.Off => GamepadDenials.Off,
        GamepadAccess.NeedsPermission => GamepadDenials.NeedsPermission,
        _ => GamepadDenials.Unavailable
    };

    sealed class Connection(IDeckPeer peer)
    {
        Action<double, double>? rumble;

        public IDeckPeer Peer { get; } = peer;

        /// <summary>The controller plugged in for it, under the connection's lock; null while it's refused.</summary>
        public IDeckGamepad? Pad { get; private set; }

        /// <summary>What the phone was last told, under the connection's lock: an access, "ready" or "full".</summary>
        public string? Told { get; set; }

        /// <summary>The socket has closed, under the connection's lock: nothing is plugged in for it after that.</summary>
        public bool Gone { get; private set; }

        public void Plug(IDeckGamepad pad, Action<Connection, double, double> rumble)
        {
            this.Pad = pad;
            this.rumble = (strong, weak) => rumble(this, strong, weak);
            pad.Rumble += this.rumble;
        }

        public void Update(GamepadState state, ILogger logger)
        {
            IDeckGamepad? pad;
            lock (this)
                pad = this.Pad;
            try
            {
                pad?.Update(state);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Couldn't pass a phone's controller on");
            }
        }

        /// <summary>The socket closed: its controller unplugged, and none plugged in for it from now on.</summary>
        public void Leave()
        {
            lock (this)
            {
                this.Gone = true;
                this.UnplugLocked();
            }
        }

        public void UnplugLocked()
        {
            if (this.Pad is not { } pad)
                return;
            this.Pad = null;
            if (this.rumble != null)
                pad.Rumble -= this.rumble;
            pad.Dispose();
        }
    }
}

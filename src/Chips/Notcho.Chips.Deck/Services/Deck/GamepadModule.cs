using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Notcho.Deck;
using Notcho.Deck.Modules;
using Shiny.UniversalHubs;

namespace Notcho.Services.Deck;

/// <summary>
/// The Gamepad page's module: a hub (<see cref="IGamepadHub"/>, at <c>/api/p/gamepad</c>) making a paired phone's on-screen
/// controller a controller on the computer. While controllers are off (or four phones are playing) the phone stays on,
/// told why, and becomes a controller the moment it can. Nothing stays held: the controller lets go of everything when the
/// phone goes quiet while holding something (<see cref="GamepadRoutes.LetGoAfter"/>), as a dropped line is held open for
/// the phone to come back, and is unplugged when the connection ends.
/// </summary>
public sealed class GamepadModule : IDeckHubModule
{
    readonly IDeckGamepads pads;
    readonly ILogger logger;
    readonly TimeProvider time;
    readonly ConcurrentDictionary<string, Connection> connections = new();

    public GamepadModule(DeckGamepads pads, ILogger<GamepadModule> logger) : this((IDeckGamepads)pads, logger)
    {
    }

    /// <summary>Over any <see cref="IDeckGamepads"/>: the tests' fake, and their clock.</summary>
    internal GamepadModule(IDeckGamepads pads, ILogger logger, TimeProvider? time = null)
    {
        this.pads = pads;
        this.logger = logger;
        this.time = time ?? TimeProvider.System;
        pads.AccessChanged += (_, _) => this.UpdateAll();
        // The hub reaches this module through the hub server's DI.
        this.Hub = DeckHub.For<GamepadHub>(services => services.AddSingleton(this));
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

    public DeckHub Hub { get; }

    /// <summary>The phones that are controllers now, by device, and which player each is.</summary>
    public IReadOnlyList<(string DeviceId, int Player)> Players
        => this.connections.Values.Select(c => c.Pad is { } pad ? (c.Listener.DeviceId, pad.Player) : default).Where(p => p.DeviceId != null).OrderBy(p => p.Player).ToList();

    /// <summary>
    /// A phone joined: it's plugged in when it may be, and told where it stands. Joining again on the same connection (after
    /// its line came back) only tells it again.
    /// </summary>
    internal void Join(IGamepadListener listener)
    {
        var connection = this.connections.GetOrAdd(listener.Id, _ => new Connection(listener, this.time, this.logger));
        lock (connection)
            connection.Told = null;
        this.Update(connection);
    }

    /// <summary>A phone's buttons.</summary>
    internal void Press(string id, uint buttons)
    {
        if (this.connections.TryGetValue(id, out var connection))
            connection.Press(buttons);
    }

    /// <summary>A phone's sticks and triggers.</summary>
    internal void Move(string id, IReadOnlyList<double>? axes)
    {
        if (this.connections.TryGetValue(id, out var connection))
            connection.Move(axes);
    }

    /// <summary>A phone's connection ended (it went, was revoked, or the server stopped): its controller is unplugged.</summary>
    internal void Leave(string id)
    {
        if (this.connections.TryRemove(id, out var connection))
            connection.Leave();
        // A seat came free: a phone turned away because four were playing may have it.
        this.UpdateAll();
    }

    void UpdateAll()
    {
        foreach (var connection in this.connections.Values)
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
            // controller is never plugged in for a connection that's already ended (and then never unplugged).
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
            else if (this.pads.Join(connection.Listener.DeviceId) is { } joined)
            {
                connection.Plug(joined);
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
        connection.Tell(frame);
    }

    static string Denial(GamepadAccess access) => access switch
    {
        GamepadAccess.Off => GamepadDenials.Off,
        GamepadAccess.NeedsPermission => GamepadDenials.NeedsPermission,
        _ => GamepadDenials.Unavailable
    };

    /// <summary>
    /// One phone. Its buttons and its sticks come apart (the buttons every one, the sticks only the newest) and are put
    /// together here into the whole controller. While anything is held, going quiet for <see cref="GamepadRoutes.LetGoAfter"/>
    /// lets go of all of it.
    /// </summary>
    sealed class Connection
    {
        readonly ILogger logger;
        readonly ITimer quiet;
        Action<double, double>? rumble;
        uint buttons;
        IReadOnlyList<double> axes = [];

        public Connection(IGamepadListener listener, TimeProvider time, ILogger logger)
        {
            this.Listener = listener;
            this.logger = logger;
            this.quiet = time.CreateTimer(_ => this.LetGo(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }

        public IGamepadListener Listener { get; }

        /// <summary>The controller plugged in for it, under the connection's lock; null while it's refused.</summary>
        public IDeckGamepad? Pad { get; private set; }

        /// <summary>What the phone was last told, under the connection's lock: an access, "ready" or "full".</summary>
        public string? Told { get; set; }

        /// <summary>The connection has ended, under the connection's lock: nothing is plugged in for it after that.</summary>
        public bool Gone { get; private set; }

        public void Plug(IDeckGamepad pad)
        {
            this.Pad = pad;
            this.rumble = (strong, weak) => this.Tell(new GamepadFrame(GamepadMessages.Rumble, Strong: Math.Clamp(strong, 0, 1), Weak: Math.Clamp(weak, 0, 1)));
            pad.Rumble += this.rumble;
        }

        public void Tell(GamepadFrame frame) => _ = this.TellAsync(frame);

        async Task TellAsync(GamepadFrame frame)
        {
            try
            {
                await this.Listener.TellAsync(frame).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // The phone's line went mid-push: it's told again when it joins again.
            }
        }

        public void Press(uint buttons)
        {
            lock (this)
                this.buttons = buttons;
            this.Pass();
        }

        public void Move(IReadOnlyList<double>? axes)
        {
            lock (this)
                this.axes = axes ?? [];
            this.Pass();
        }

        /// <summary>The whole controller to its pad, and the quiet timer started again while anything's held.</summary>
        void Pass()
        {
            IDeckGamepad? pad;
            GamepadState state;
            lock (this)
            {
                pad = this.Pad;
                state = GamepadState.From(new GamepadFrame(GamepadMessages.Pad, B: this.buttons, A: this.axes));
                this.quiet.Change(state == GamepadState.Idle ? Timeout.InfiniteTimeSpan : GamepadRoutes.LetGoAfter, Timeout.InfiniteTimeSpan);
            }
            this.Update(pad, state);
        }

        /// <summary>Nothing heard while something was held: everything let go, until the phone says otherwise.</summary>
        void LetGo()
        {
            IDeckGamepad? pad;
            lock (this)
            {
                pad = this.Pad;
                this.buttons = 0;
                this.axes = [];
            }
            this.Update(pad, GamepadState.Idle);
        }

        void Update(IDeckGamepad? pad, GamepadState state)
        {
            try
            {
                pad?.Update(state);
            }
            catch (Exception ex)
            {
                this.logger.LogWarning(ex, "Couldn't pass a phone's controller on");
            }
        }

        /// <summary>The connection ended: its controller unplugged, and none plugged in for it from now on.</summary>
        public void Leave()
        {
            lock (this)
            {
                this.Gone = true;
                this.UnplugLocked();
            }
            this.quiet.Dispose();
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

/// <summary>One phone on the Gamepad page, as the module pushes to it: its hub connection (or the tests' memory).</summary>
interface IGamepadListener
{
    /// <summary>Its connection id.</summary>
    string Id { get; }

    /// <summary>The paired phone it is: which seat it has.</summary>
    string DeviceId { get; }

    /// <summary>Where it stands (<see cref="GamepadMessages.Ready"/>, <see cref="GamepadMessages.Denied"/>) or a rumble.</summary>
    Task TellAsync(GamepadFrame frame);
}

/// <summary>
/// The gamepad hub: a new one for every call, in the hub server's DI (the Deck server's, which checked the phone before it
/// got here, and made its device the connection's user). Everything it does is the module's.
/// </summary>
sealed class GamepadHub(GamepadModule module, IHubContext<GamepadHub> context) : UniversalHub<IGamepadHub>
{
    public Task Join()
    {
        module.Join(new Listener(this.Context.ConnectionId, this.Context.UserId ?? "", context));
        return Task.CompletedTask;
    }

    public void Press(uint buttons) => module.Press(this.Context.ConnectionId, buttons);

    public void Move(double[] axes) => module.Move(this.Context.ConnectionId, axes);

    public override Task OnDisconnectedAsync(HubConnection connection, HubDisconnect disconnect)
    {
        module.Leave(connection.Id);
        return Task.CompletedTask;
    }

    /// <summary>A phone's connection, pushed to through the hub's context (a hub itself lasts one call).</summary>
    sealed class Listener(string id, string deviceId, IHubContext<GamepadHub> context) : IGamepadListener
    {
        public string Id => id;

        public string DeviceId => deviceId;

        public Task TellAsync(GamepadFrame frame)
            => frame.T == GamepadMessages.Rumble
                ? context.Clients.Client(id).Rumbled(frame)
                : context.Clients.Client(id).Told(frame);
    }
}

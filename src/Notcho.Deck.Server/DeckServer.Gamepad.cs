using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Shiny.Net.HttpServer;
using Shiny.Net.HttpServer.WebSockets;

namespace Notcho.Deck.Server;

// The gamepad socket: a paired phone's on-screen controller becoming a controller on the computer.
public sealed partial class DeckServer
{
    const int MaxGamepadFrame = 4 * 1024;

    /// <summary>
    /// One phone's gamepad socket, from the upgrade to the close. The token is the first frame, as on the input socket, and
    /// the same Origin check guards the upgrade. While controllers are off (or four phones are playing) the socket stays
    /// open saying why, and becomes a controller the moment it can. However it closes, the controller is unplugged, so
    /// nothing stays held.
    /// </summary>
    async Task GamepadAsync(HttpContext ctx)
    {
        if (this.options.Gamepads is not { } pads)
        {
            await SendError(ctx, 404, L.NothingHere);
            return;
        }
        if (!ctx.Request.IsWebSocketRequest())
        {
            await SendError(ctx, 400, "This is a WebSocket.");
            return;
        }
        if (!InputOrigin.IsSameOrigin(ctx.Request.Headers.GetFirst("Origin"), ctx.Request.Host))
        {
            await SendError(ctx, 403, L.OnlyDeckPage);
            return;
        }

        var aborted = ctx.RequestAborted;
        await using var socket = await ctx.AcceptWebSocketAsync(new WebSocketAcceptOptions
        {
            // A controller's frame is a few dozen bytes, sent many times a second: deflate would only add to it.
            EnablePerMessageDeflate = false,
            KeepAliveInterval = TimeSpan.FromSeconds(15),
            MaxMessageLength = MaxGamepadFrame
        }, aborted);

        var device = await this.ReadInputAuthAsync(socket, aborted);
        if (device == null)
        {
            await CloseQuietly(socket, WebSocketCloseStatus.PolicyViolation, "Not paired.");
            return;
        }

        using var life = CancellationTokenSource.CreateLinkedTokenSource(aborted);
        var connection = new GamepadConnection(device.Id, life);
        var id = Guid.NewGuid();
        this.gamepads[id] = connection;
        this.UpdateGamepad(connection, pads);

        var pump = Task.Run(async () =>
        {
            await foreach (var text in connection.Outbox.Reader.ReadAllAsync(life.Token))
                await socket.SendAsync(text, life.Token);
        }, life.Token);

        try
        {
            while (await socket.ReceiveAsync(life.Token) is { } message)
            {
                var frame = message.Type == WebSocketOpcode.Text ? ReadGamepadFrame(message.Text) : null;
                if (frame?.T == GamepadMessages.Pad)
                    connection.Update(GamepadState.From(frame), this.logger);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or WebSocketProtocolException or ObjectDisposedException)
        {
            // The phone went away, slept, or was revoked.
        }
        finally
        {
            this.gamepads.TryRemove(id, out _);
            connection.Leave();
            connection.Outbox.Writer.TryComplete();
            life.Cancel();
            try
            {
                await pump;
            }
            catch (Exception)
            {
                // A send into a socket that was going anyway.
            }
            this.Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    static GamepadFrame? ReadGamepadFrame(string text)
    {
        try
        {
            return JsonSerializer.Deserialize(text, GamepadJson.Default.GamepadFrame);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    void OnGamepadAccessChanged(object? sender, EventArgs e)
    {
        if (this.options.Gamepads is not { } pads)
            return;
        foreach (var connection in this.gamepads.Values)
            this.UpdateGamepad(connection, pads);
    }

    /// <summary>
    /// Plugs a controller in for the phone when it may have one (and unplugs it when it may not any more), then tells the
    /// phone where it stands, when that's changed. A phone turned away because four were playing is let in when one leaves.
    /// </summary>
    void UpdateGamepad(GamepadConnection connection, IDeckGamepads pads)
    {
        var access = pads.Access;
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
                frame = new GamepadFrame(GamepadMessages.Denied, Kind: pads.Kind, Why: Denial(access), Message: pads.Explain(access));
            }
            else if (connection.Pad is { } pad)
            {
                if (connection.Told == "ready")
                    return;
                connection.Told = "ready";
                frame = new GamepadFrame(GamepadMessages.Ready, Player: pad.Player, Rumble: pad.CanRumble, Kind: pads.Kind);
            }
            else if (pads.Join(connection.DeviceId) is { } joined)
            {
                connection.Plug(joined, this.SendRumble);
                connection.Told = "ready";
                frame = new GamepadFrame(GamepadMessages.Ready, Player: joined.Player, Rumble: joined.CanRumble, Kind: pads.Kind);
            }
            else
            {
                if (connection.Told == "full")
                    return;
                connection.Told = "full";
                frame = new GamepadFrame(GamepadMessages.Denied, Kind: pads.Kind, Why: GamepadDenials.Full, Message: pads.Full);
            }
        }
        connection.Outbox.Writer.TryWrite(JsonSerializer.Serialize(frame, GamepadJson.Default.GamepadFrame));
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    void SendRumble(GamepadConnection connection, double strong, double weak)
    {
        var frame = new GamepadFrame(GamepadMessages.Rumble, Strong: Math.Clamp(strong, 0, 1), Weak: Math.Clamp(weak, 0, 1));
        connection.Outbox.Writer.TryWrite(JsonSerializer.Serialize(frame, GamepadJson.Default.GamepadFrame));
    }

    static string Denial(GamepadAccess access) => access switch
    {
        GamepadAccess.Off => GamepadDenials.Off,
        GamepadAccess.NeedsPermission => GamepadDenials.NeedsPermission,
        _ => GamepadDenials.Unavailable
    };

    /// <summary>The phones that are controllers now, by device, and which player each is.</summary>
    public IReadOnlyList<(string DeviceId, int Player)> GamepadPlayers
        => this.gamepads.Values.Select(c => c.Pad is { } pad ? (c.DeviceId, pad.Player) : default).Where(p => p.DeviceId != null).OrderBy(p => p.Player).ToList();

    sealed class GamepadConnection(string deviceId, CancellationTokenSource life)
    {
        Action<double, double>? rumble;

        public string DeviceId { get; } = deviceId;

        public Channel<string> Outbox { get; } = Channel.CreateBounded<string>(new BoundedChannelOptions(8) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });

        /// <summary>The controller plugged in for it, under the connection's lock; null while it's refused.</summary>
        public IDeckGamepad? Pad { get; private set; }

        /// <summary>What the phone was last told, under the connection's lock: an access, "ready" or "full".</summary>
        public string? Told { get; set; }

        /// <summary>The socket has closed, under the connection's lock: nothing is plugged in for it after that.</summary>
        public bool Gone { get; private set; }

        public void Plug(IDeckGamepad pad, Action<GamepadConnection, double, double> rumble)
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

        /// <summary>Ends the socket from outside: the phone was revoked, or the server is stopping.</summary>
        public void Close()
        {
            this.Outbox.Writer.TryComplete();
            try
            {
                life.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Already closed.
            }
        }
    }
}

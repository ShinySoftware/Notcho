using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Shiny.Net.HttpServer;
using Shiny.Net.HttpServer.WebSockets;

namespace Notcho.Deck.Server;

// The teleprompter socket: a paired phone reading the notch's script in step with it, and driving it.
public sealed partial class DeckServer
{
    const int MaxTeleprompterFrame = 1024;

    /// <summary>
    /// The place goes out at most this often: smooth enough for the phone to glide between, few enough for a slow phone.
    /// The notch moves ~30 times a second.
    /// </summary>
    static readonly TimeSpan TeleprompterPositionEvery = TimeSpan.FromMilliseconds(66);

    readonly Lock teleprompterGate = new();
    DateTimeOffset lastTeleprompterPosition;
    ITimer? teleprompterFlush;

    /// <summary>
    /// One phone's teleprompter socket, from the upgrade to the close. The token is the first frame and the same Origin
    /// check guards the upgrade, as on the gamepad socket. The whole state goes out on connecting and on every change;
    /// the place, coalesced, as it moves.
    /// </summary>
    async Task TeleprompterAsync(HttpContext ctx)
    {
        if (this.options.Teleprompter is not { } prompter)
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
            // Most frames are a place, a few dozen bytes many times a second; the script is sent only on a change, and a
            // few kilobytes on the local network is nothing.
            EnablePerMessageDeflate = false,
            KeepAliveInterval = TimeSpan.FromSeconds(15),
            MaxMessageLength = MaxTeleprompterFrame
        }, aborted);

        var device = await this.ReadInputAuthAsync(socket, aborted);
        if (device == null)
        {
            await CloseQuietly(socket, WebSocketCloseStatus.PolicyViolation, "Not paired.");
            return;
        }

        using var life = CancellationTokenSource.CreateLinkedTokenSource(aborted);
        var connection = new TeleprompterConnection(device.Id, life);
        var id = Guid.NewGuid();
        this.teleprompters[id] = connection;
        connection.Post(this.TeleprompterStateText(prompter));

        var pump = Task.Run(async () =>
        {
            await foreach (var _ in connection.Wake.Reader.ReadAllAsync(life.Token))
            {
                foreach (var text in connection.Take())
                    await socket.SendAsync(text, life.Token);
            }
        }, life.Token);

        try
        {
            while (await socket.ReceiveAsync(life.Token) is { } message)
            {
                var frame = message.Type == WebSocketOpcode.Text ? ReadTeleprompterFrame(message.Text) : null;
                if (frame != null && TeleprompterCommand.From(frame) is { } command)
                    this.DoTeleprompter(prompter, command);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or WebSocketProtocolException or ObjectDisposedException)
        {
            // The phone went away, slept, or was revoked.
        }
        finally
        {
            this.teleprompters.TryRemove(id, out _);
            connection.Wake.Writer.TryComplete();
            life.Cancel();
            try
            {
                await pump;
            }
            catch (Exception)
            {
                // A send into a socket that was going anyway.
            }
        }
    }

    static TeleprompterFrame? ReadTeleprompterFrame(string text)
    {
        try
        {
            return JsonSerializer.Deserialize(text, TeleprompterJson.Default.TeleprompterFrame);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    void DoTeleprompter(IDeckTeleprompter prompter, TeleprompterCommand command)
    {
        try
        {
            prompter.Do(command);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Couldn't pass a phone's teleprompter command on");
        }
    }

    string TeleprompterStateText(IDeckTeleprompter prompter)
        => JsonSerializer.Serialize(TeleprompterFrame.State(prompter.Snapshot()), TeleprompterJson.Default.TeleprompterFrame);

    /// <summary>Anything but the place changed: every phone gets the whole state again, the script included.</summary>
    void OnTeleprompterChanged(object? sender, EventArgs e)
    {
        if (this.options.Teleprompter is not { } prompter || this.teleprompters.IsEmpty)
            return;
        var text = this.TeleprompterStateText(prompter);
        foreach (var connection in this.teleprompters.Values)
            connection.Post(text);
    }

    /// <summary>
    /// The place moved: out now when the last went long enough ago, else once that time is up, with wherever it is by
    /// then. However often it moves, a phone gets at most one place per interval, and never a queue of old ones.
    /// </summary>
    void OnTeleprompterMoved(object? sender, EventArgs e)
    {
        if (this.teleprompters.IsEmpty)
            return;
        lock (this.teleprompterGate)
        {
            // One already waiting will send the latest.
            if (this.teleprompterFlush != null)
                return;
            var wait = this.lastTeleprompterPosition + TeleprompterPositionEvery - this.options.Time.GetUtcNow();
            if (wait > TimeSpan.Zero)
            {
                this.teleprompterFlush = this.options.Time.CreateTimer(_ => this.FlushTeleprompterPosition(), null, wait, Timeout.InfiniteTimeSpan);
                return;
            }
        }
        this.FlushTeleprompterPosition();
    }

    void FlushTeleprompterPosition()
    {
        lock (this.teleprompterGate)
        {
            this.teleprompterFlush?.Dispose();
            this.teleprompterFlush = null;
            this.lastTeleprompterPosition = this.options.Time.GetUtcNow();
        }
        if (this.options.Teleprompter is not { } prompter)
            return;
        var text = JsonSerializer.Serialize(TeleprompterFrame.Position(prompter.Snapshot()), TeleprompterJson.Default.TeleprompterFrame);
        foreach (var connection in this.teleprompters.Values)
            connection.Move(text);
    }

    void StopTeleprompterFlush()
    {
        lock (this.teleprompterGate)
        {
            this.teleprompterFlush?.Dispose();
            this.teleprompterFlush = null;
        }
    }

    /// <summary>
    /// One phone's teleprompter socket. What it's waiting to be sent is two slots, not a queue: the latest state and the
    /// latest place, each replacing the one before. A phone that falls behind skips to now rather than replaying the past.
    /// </summary>
    sealed class TeleprompterConnection(string deviceId, CancellationTokenSource life)
    {
        string? state;
        string? position;

        public string DeviceId { get; } = deviceId;

        /// <summary>Rung when a slot fills; one ring covers any number of fills before the pump wakes.</summary>
        public Channel<bool> Wake { get; } = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });

        /// <summary>The whole state. It carries the place too, so a place waiting to go is stale now.</summary>
        public void Post(string text)
        {
            lock (this)
            {
                this.state = text;
                this.position = null;
            }
            this.Wake.Writer.TryWrite(true);
        }

        public void Move(string text)
        {
            lock (this)
                this.position = text;
            this.Wake.Writer.TryWrite(true);
        }

        /// <summary>What's waiting, state first, emptying the slots.</summary>
        public IReadOnlyList<string> Take()
        {
            lock (this)
            {
                var texts = new[] { this.state, this.position }.OfType<string>().ToList();
                this.state = null;
                this.position = null;
                return texts;
            }
        }

        /// <summary>Ends the socket from outside: the phone was revoked, or the server is stopping.</summary>
        public void Close()
        {
            this.Wake.Writer.TryComplete();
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

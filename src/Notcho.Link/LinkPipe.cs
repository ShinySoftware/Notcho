using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using Shiny.Net.HttpServer.WebSockets;
using ShinySocket = Shiny.Net.HttpServer.WebSockets.WebSocket;
using ShinyCloseStatus = Shiny.Net.HttpServer.WebSockets.WebSocketCloseStatus;

namespace Notcho.Link;

/// <summary>
/// One stream between two paired Notchos: binary frames both ways, in order, until either end closes it. For what one
/// request per message can't carry well (a pointer moving 120 times a second): every frame goes on the one open socket,
/// and none waits on an answer to the last. The same at both ends, whichever opened it.
/// </summary>
/// <remarks>
/// Sends may come from any thread; they're taken one at a time, in the order they arrive. <see cref="ReceiveAllAsync"/>
/// is read by one reader only.
/// </remarks>
public abstract class LinkPipe : IAsyncDisposable
{
    readonly SemaphoreSlim sending = new(1, 1);
    readonly CancellationTokenSource life = new();
    int closed;

    /// <summary>The stream's name, as the opener asked for it.</summary>
    public required string Stream { get; init; }

    /// <summary>The other end's certificate fingerprint: who it is.</summary>
    public required string Fingerprint { get; init; }

    /// <summary>Cancelled once the pipe has closed, from either end.</summary>
    public CancellationToken Closed => this.life.Token;

    public bool IsOpen => Volatile.Read(ref this.closed) == 0;

    /// <summary>Sends one frame. False once the pipe has closed (then nothing more is sent); never throws for the network.</summary>
    public async ValueTask<bool> SendAsync(ReadOnlyMemory<byte> frame, CancellationToken cancellationToken = default)
    {
        if (!this.IsOpen)
            return false;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, this.life.Token);
        try
        {
            await this.sending.WaitAsync(linked.Token);
            try
            {
                await this.SendFrameAsync(frame, linked.Token);
                return true;
            }
            finally
            {
                this.sending.Release();
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or System.Net.WebSockets.WebSocketException or WebSocketProtocolException or ObjectDisposedException or InvalidOperationException)
        {
            if (!cancellationToken.IsCancellationRequested)
                this.Ended();
            return false;
        }
    }

    /// <summary>Every frame from the other end, until the pipe closes. One reader only.</summary>
    public async IAsyncEnumerable<ReadOnlyMemory<byte>> ReceiveAllAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, this.life.Token);
        while (true)
        {
            ReadOnlyMemory<byte>? frame;
            try
            {
                frame = await this.ReceiveFrameAsync(linked.Token);
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException or System.Net.WebSockets.WebSocketException or WebSocketProtocolException or ObjectDisposedException or InvalidOperationException)
            {
                frame = null;
            }
            if (frame is not { } received)
            {
                if (!cancellationToken.IsCancellationRequested)
                    this.Ended();
                yield break;
            }
            yield return received;
        }
    }

    /// <summary>Closes the pipe, telling the other end. Safe to call more than once.</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref this.closed, 1) != 0)
            return;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            await this.CloseSocketAsync(timeout.Token);
        }
        catch (Exception)
        {
            // Already gone: closing is best effort.
        }
        this.Cancel();
        GC.SuppressFinalize(this);
    }

    /// <summary>The socket ended under it (the other end closed, or the network went): marked closed without a close frame.</summary>
    void Ended()
    {
        if (Interlocked.Exchange(ref this.closed, 1) != 0)
            return;
        this.Cancel();
    }

    void Cancel()
    {
        try
        {
            this.life.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    protected abstract ValueTask SendFrameAsync(ReadOnlyMemory<byte> frame, CancellationToken cancellationToken);

    /// <summary>The next binary frame, or null when the socket closed. Text frames are no part of a stream and are passed over.</summary>
    protected abstract ValueTask<ReadOnlyMemory<byte>?> ReceiveFrameAsync(CancellationToken cancellationToken);

    protected abstract ValueTask CloseSocketAsync(CancellationToken cancellationToken);
}

/// <summary>The server's end: a socket Shiny's server accepted.</summary>
sealed class ServerLinkPipe(ShinySocket socket) : LinkPipe
{
    protected override async ValueTask SendFrameAsync(ReadOnlyMemory<byte> frame, CancellationToken cancellationToken)
        => await socket.SendAsync(frame, cancellationToken);

    protected override async ValueTask<ReadOnlyMemory<byte>?> ReceiveFrameAsync(CancellationToken cancellationToken)
    {
        while (await socket.ReceiveAsync(cancellationToken) is { } message)
        {
            if (message.Type == WebSocketOpcode.Binary)
                return message.Payload;
        }
        return null;
    }

    protected override async ValueTask CloseSocketAsync(CancellationToken cancellationToken)
        => await socket.CloseAsync(ShinyCloseStatus.NormalClosure, "", cancellationToken);
}

/// <summary>The opener's end: .NET's own client socket, showing this Notcho's certificate.</summary>
sealed class ClientLinkPipe(ClientWebSocket socket) : LinkPipe
{
    readonly byte[] buffer = new byte[16 * 1024];

    protected override async ValueTask SendFrameAsync(ReadOnlyMemory<byte> frame, CancellationToken cancellationToken)
        => await socket.SendAsync(frame, WebSocketMessageType.Binary, true, cancellationToken);

    protected override async ValueTask<ReadOnlyMemory<byte>?> ReceiveFrameAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            using var whole = new MemoryStream();
            ValueWebSocketReceiveResult result;
            do
            {
                result = await socket.ReceiveAsync(this.buffer.AsMemory(), cancellationToken);
                if (result.MessageType == WebSocketMessageType.Close)
                    return null;
                if (whole.Length + result.Count > LinkProtocol.MaxStreamFrameBytes)
                    return null;
                whole.Write(this.buffer, 0, result.Count);
            }
            while (!result.EndOfMessage);

            if (result.MessageType == WebSocketMessageType.Binary)
                return whole.ToArray();
        }
    }

    protected override async ValueTask CloseSocketAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (socket.State == WebSocketState.Open)
                await socket.CloseOutputAsync(System.Net.WebSockets.WebSocketCloseStatus.NormalClosure, "", cancellationToken);
        }
        finally
        {
            socket.Dispose();
        }
    }
}

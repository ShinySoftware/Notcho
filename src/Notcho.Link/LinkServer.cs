using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Notcho.Drop;
using Shiny.Net.HttpServer;
using Shiny.Net.HttpServer.WebSockets;

namespace Notcho.Link;

public sealed class LinkServerOptions
{
    /// <summary>Taken, the system picks one: the port is in the mDNS record, so the others still find it.</summary>
    public int Port { get; set; } = LinkProtocol.DefaultPort;

    public IPAddress Address { get; set; } = IPAddress.Any;

    /// <summary>This install's identity (Notcho Drop's): the server's certificate, which the others pin.</summary>
    public required DropIdentity Identity { get; set; }

    /// <summary>The name a Notcho pairing with this one records it by. Read at each pairing.</summary>
    public Func<string> Name { get; set; } = () => Environment.MachineName;

    /// <summary>The code shown while pairing. Nobody can pair while it has none.</summary>
    public required LinkPairingCode Code { get; set; }

    /// <summary>Whether a certificate fingerprint is one this Notcho is paired with. Called on network threads.</summary>
    public Func<string, bool> IsPaired { get; set; } = _ => false;

    /// <summary>A Notcho proved it knew the code. Called on a network thread.</summary>
    public Action<LinkPairedPeer> Paired { get; set; } = _ => { };

    /// <summary>A paired Notcho removed this one: its fingerprint. Called on a network thread.</summary>
    public Action<string> Unpaired { get; set; } = _ => { };

    /// <summary>
    /// The most a channel's message may be, in bytes; null for a channel nobody here listens on. Called on network
    /// threads, before the body is read.
    /// </summary>
    public Func<string, int?> MaxBytes { get; set; } = _ => null;

    /// <summary>
    /// Whether a paired Notcho (its fingerprint) may send on a channel: the channel's feature is on for it here. Called on
    /// network threads, before the body is read.
    /// </summary>
    public Func<string, string, bool> Allows { get; set; } = (_, _) => false;

    /// <summary>
    /// A paired, allowed Notcho's message: the reply's bytes, or null for none. Called on a network thread; a throw is a
    /// failed request, never a stopped server.
    /// </summary>
    public Func<LinkMessage, CancellationToken, Task<byte[]?>> Received { get; set; } = (_, _) => Task.FromResult<byte[]?>(null);

    /// <summary>
    /// Whether a paired Notcho (its fingerprint) may open a stream: some feature here listens on it, and that feature is on
    /// for it. Called on network threads, before the socket is accepted.
    /// </summary>
    public Func<string, string, bool> AllowsStream { get; set; } = (_, _) => false;

    /// <summary>
    /// A paired, allowed Notcho opened a stream: run it until it ends. The pipe closes when this returns, so it doesn't
    /// return until the feature is done with it. Called on a network thread; a throw closes the pipe, never the server.
    /// </summary>
    public Func<LinkPipe, string, CancellationToken, Task> Opened { get; set; } = (_, _, _) => Task.CompletedTask;

    public TimeProvider Time { get; set; } = TimeProvider.System;

    public ILogger Logger { get; set; } = NullLogger.Instance;
}

/// <summary>
/// Takes pairings and features' messages from other Notchos, over HTTPS with a certificate on both ends: the server's
/// (this install's identity) and the caller's, which says who it is. Pairing is two requests of SRP against the code
/// shown (see <see cref="LinkSrp"/>); after it, a message is taken only from a paired fingerprint, on a channel some
/// feature listens on, with that feature on for it, and no bigger than the channel allows.
/// </summary>
public sealed class LinkServer : IAsyncDisposable
{
    static readonly TimeSpan SessionLifetime = TimeSpan.FromSeconds(60);
    const int MaxSessions = 4;
    const int StartsPerMinute = 10;
    /// <summary>Far more than any feature sends (a copy, a burst of settings), but a ceiling on a peer gone wrong.</summary>
    const int MessagesPerMinute = 600;

    readonly LinkServerOptions options;
    readonly ILogger logger;
    readonly SemaphoreSlim lifecycle = new(1, 1);
    readonly Lock gate = new();
    readonly ConcurrentDictionary<string, Session> sessions = new();
    readonly Dictionary<string, Queue<DateTimeOffset>> starts = new();
    readonly Dictionary<string, Queue<DateTimeOffset>> messages = new();
    HttpServer? server;

    public LinkServer(LinkServerOptions options)
    {
        this.options = options;
        this.logger = options.Logger;
    }

    /// <summary>The port listened on while running.</summary>
    public int? Port { get; private set; }

    public bool IsRunning => this.server != null;

    /// <summary>The last start's failure, if it failed.</summary>
    public string? Error { get; private set; }

    sealed record Session(LinkSrp.Server Srp, string Fingerprint, string SenderId, string SenderName, DateTimeOffset Created);

    // ---------------------------------------------------------------------------------------------
    // Starting and stopping
    // ---------------------------------------------------------------------------------------------

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        await this.lifecycle.WaitAsync(cancellationToken);
        try
        {
            if (this.server != null)
                return;
            this.Error = null;
            int[] ports = this.options.Port == 0 ? [0] : [this.options.Port, 0];
            foreach (var port in ports.Where(_ => this.server == null))
            {
                var attempt = this.Build(port);
                try
                {
                    await attempt.StartAsync(cancellationToken);
                    this.server = attempt;
                }
                catch (Exception ex) when (ex is SocketException or IOException or InvalidOperationException)
                {
                    this.Error = ex.Message;
                    this.logger.LogWarning(ex, "Notcho pairing couldn't listen on port {Port}", port);
                    await attempt.DisposeAsync();
                }
            }

            if (this.server is not { } running)
                return;
            this.Error = null;
            this.Port = running.ListenUrls
                .Select(u => Uri.TryCreate(u, UriKind.Absolute, out var uri) ? uri.Port : (int?)null)
                .FirstOrDefault(p => p is > 0);
        }
        finally
        {
            this.lifecycle.Release();
        }
    }

    public async Task StopAsync()
    {
        await this.lifecycle.WaitAsync();
        try
        {
            var running = this.server;
            this.server = null;
            this.Port = null;
            this.sessions.Clear();
            if (running != null)
            {
                await running.StopAsync();
                await running.DisposeAsync();
            }
        }
        finally
        {
            this.lifecycle.Release();
        }
    }

    public async ValueTask DisposeAsync() => await this.StopAsync();

    HttpServer Build(int port)
    {
        var settings = new HttpServerOptions { HideExceptionDetails = true, RebindOnNetworkChange = true };
        settings.Listen(this.options.Address, port).Https = new HttpsOptions
        {
            Certificate = this.options.Identity.Certificate,
            // Every caller shows its own identity. Self-signed by design: who it is gets checked against the paired
            // list, by fingerprint, not against a chain.
            ClientCertificateMode = ClientCertificateMode.RequireCertificate,
            ClientCertificateValidation = (_, certificate, _, _) => certificate != null
        };
        var http = new HttpServer(settings);
        http.Use((Func<HttpContext, RequestDelegate, ValueTask>)this.HandleAsync);
        return http;
    }

    async ValueTask HandleAsync(HttpContext ctx, RequestDelegate next)
    {
        var path = ctx.Request.Path ?? "";
        var method = ctx.Request.Method;
        var certificate = ctx.Connection.ClientCertificate;
        if (certificate == null)
        {
            await Refuse(ctx, 403, LinkReasons.Bad);
            return;
        }
        var fingerprint = DropIdentity.FingerprintOf(certificate);

        if (path.StartsWith(LinkProtocol.ChannelPath, StringComparison.Ordinal) && HttpMethods.IsPost(method))
            await this.MessageAsync(ctx, fingerprint, path[LinkProtocol.ChannelPath.Length..]);
        else if (path.StartsWith(LinkProtocol.StreamPath, StringComparison.Ordinal) && HttpMethods.IsGet(method))
            await this.StreamAsync(ctx, fingerprint, path[LinkProtocol.StreamPath.Length..]);
        else if (path == LinkProtocol.PairStartPath && HttpMethods.IsPost(method))
            await this.PairStartAsync(ctx, fingerprint);
        else if (path == LinkProtocol.PairFinishPath && HttpMethods.IsPost(method))
            await this.PairFinishAsync(ctx, fingerprint);
        else if (path == LinkProtocol.PairPath && HttpMethods.IsDelete(method))
            this.Unpair(ctx, fingerprint);
        else
            ctx.Response.StatusCode = 404;
    }

    // ---------------------------------------------------------------------------------------------
    // Pairing
    // ---------------------------------------------------------------------------------------------

    async Task PairStartAsync(HttpContext ctx, string fingerprint)
    {
        if (!Allow(this.starts, ctx.Connection.RemoteIpAddress?.ToString() ?? "", StartsPerMinute))
        {
            await Refuse(ctx, 429, LinkReasons.Busy);
            return;
        }
        var start = await ReadAsync(ctx, LinkJson.Default.LinkPairStart);
        if (start == null)
        {
            await Refuse(ctx, 400, LinkReasons.Bad);
            return;
        }
        if (this.options.Code.Current() is not { } code)
        {
            await Refuse(ctx, 403, LinkReasons.NotPairing);
            return;
        }

        var now = this.options.Time.GetUtcNow();
        this.Sweep(now);
        if (this.sessions.Count >= MaxSessions)
        {
            await Refuse(ctx, 429, LinkReasons.Busy);
            return;
        }

        var srp = new LinkSrp.Server(LinkSrp.User(this.options.Identity.Fingerprint, fingerprint), code);
        var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();
        this.sessions[id] = new Session(srp, fingerprint, start.SenderId ?? "", CleanName(start.SenderName), now);
        await Send(ctx, 200, new LinkPairChallenge(id, Convert.ToBase64String(srp.Salt), Convert.ToBase64String(srp.B)), LinkJson.Default.LinkPairChallenge);
    }

    async Task PairFinishAsync(HttpContext ctx, string fingerprint)
    {
        var finish = await ReadAsync(ctx, LinkJson.Default.LinkPairFinish);
        // Each session is tried once, right or wrong, and only by the certificate that started it.
        if (finish == null || !this.sessions.TryRemove(finish.SessionId ?? "", out var session) || session.Fingerprint != fingerprint)
        {
            await Refuse(ctx, 400, LinkReasons.Bad);
            return;
        }
        if (this.options.Time.GetUtcNow() - session.Created > SessionLifetime || this.options.Code.Current() == null)
        {
            await Refuse(ctx, 403, LinkReasons.NotPairing);
            return;
        }

        byte[]? m2;
        try
        {
            m2 = session.Srp.Verify(Convert.FromBase64String(finish.A ?? ""), Convert.FromBase64String(finish.M1 ?? ""));
        }
        catch (FormatException)
        {
            m2 = null;
        }
        if (m2 == null)
        {
            this.options.Code.Failed();
            await Refuse(ctx, 403, LinkReasons.WrongCode);
            return;
        }

        this.options.Code.Used();
        this.options.Paired(new LinkPairedPeer(fingerprint, session.SenderId, session.SenderName));
        await Send(ctx, 200, new LinkPairDone(Convert.ToBase64String(m2), this.options.Identity.Id, CleanName(this.options.Name())), LinkJson.Default.LinkPairDone);
    }

    void Unpair(HttpContext ctx, string fingerprint)
    {
        if (this.options.IsPaired(fingerprint))
            this.options.Unpaired(fingerprint);
        ctx.Response.StatusCode = 204;
    }

    /// <summary>
    /// Whether one more request from <paramref name="key"/> fits in the last minute's allowance, counting it if so. Keys
    /// quiet for a minute are forgotten: otherwise one entry each, forever.
    /// </summary>
    bool Allow(Dictionary<string, Queue<DateTimeOffset>> counts, string key, int perMinute)
    {
        var now = this.options.Time.GetUtcNow();
        lock (this.gate)
        {
            if (!counts.TryGetValue(key, out var times))
            {
                times = new Queue<DateTimeOffset>();
                counts[key] = times;
            }
            while (times.Count > 0 && now - times.Peek() > TimeSpan.FromMinutes(1))
                times.Dequeue();
            if (times.Count >= perMinute)
                return false;
            times.Enqueue(now);
            var old = counts
                .Where(s => s.Value.Count == 0 || now - s.Value.Last() > TimeSpan.FromMinutes(1))
                .Select(s => s.Key)
                .ToList();
            foreach (var quiet in old)
                counts.Remove(quiet);
            return true;
        }
    }

    void Sweep(DateTimeOffset now)
    {
        foreach (var old in this.sessions.Where(s => now - s.Value.Created > SessionLifetime).ToList())
            this.sessions.TryRemove(old.Key, out _);
    }

    // ---------------------------------------------------------------------------------------------
    // Features' messages
    // ---------------------------------------------------------------------------------------------

    async Task MessageAsync(HttpContext ctx, string fingerprint, string channel)
    {
        if (!this.options.IsPaired(fingerprint))
        {
            await Refuse(ctx, 403, LinkReasons.NotPaired);
            return;
        }
        if (!LinkProtocol.IsChannelName(channel) || this.options.MaxBytes(channel) is not { } limit)
        {
            await Refuse(ctx, 404, LinkReasons.UnknownChannel);
            return;
        }
        if (!this.options.Allows(fingerprint, channel))
        {
            await Refuse(ctx, 403, LinkReasons.NotAllowed);
            return;
        }
        if (!Allow(this.messages, fingerprint, MessagesPerMinute))
        {
            await Refuse(ctx, 429, LinkReasons.Busy);
            return;
        }

        byte[] body;
        try
        {
            if (!ctx.Request.IsMaxBodySizeReadOnly)
                ctx.Request.MaxBodySize = limit;
            body = await ReadAllAsync(ctx.Request.Body, ctx.Request.Headers.ContentLength, limit, ctx.RequestAborted);
        }
        catch (InvalidDataException)
        {
            await Refuse(ctx, 413, LinkReasons.TooBig);
            return;
        }
        catch (EndOfStreamException)
        {
            // Shorter than the length it gave.
            await Refuse(ctx, 400, LinkReasons.Bad);
            return;
        }

        var name = CleanName(Uri.UnescapeDataString(ctx.Request.Headers.GetFirst(LinkProtocol.NameHeader) ?? ""));
        byte[]? reply;
        try
        {
            reply = await this.options.Received(new LinkMessage(fingerprint, name, channel, body), ctx.RequestAborted);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            this.logger.LogWarning(ex, "Notcho pairing: the {Channel} channel failed a message", channel);
            await Refuse(ctx, 500, LinkReasons.Failed);
            return;
        }

        if (reply == null)
        {
            ctx.Response.StatusCode = 204;
            return;
        }
        ctx.Response.StatusCode = 200;
        await ctx.Response.WriteBytesAsync(reply, LinkProtocol.BodyType, ctx.RequestAborted);
    }

    // ---------------------------------------------------------------------------------------------
    // Features' streams
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// A stream opened by a paired Notcho: checked as a message is, all before the upgrade, so a refusal is a status the
    /// opener can read. Then the feature has the pipe until either end closes it.
    /// </summary>
    async Task StreamAsync(HttpContext ctx, string fingerprint, string stream)
    {
        if (!this.options.IsPaired(fingerprint))
        {
            await Refuse(ctx, 403, LinkReasons.NotPaired);
            return;
        }
        if (!LinkProtocol.IsChannelName(stream) || !ctx.Request.IsWebSocketRequest())
        {
            await Refuse(ctx, 404, LinkReasons.UnknownChannel);
            return;
        }
        if (!this.options.AllowsStream(fingerprint, stream))
        {
            await Refuse(ctx, 403, LinkReasons.NotAllowed);
            return;
        }
        // Opening counts as a message: a peer gone wrong reopening in a loop meets the same ceiling.
        if (!Allow(this.messages, fingerprint, MessagesPerMinute))
        {
            await Refuse(ctx, 429, LinkReasons.Busy);
            return;
        }

        await using var socket = await ctx.AcceptWebSocketAsync(new WebSocketAcceptOptions
        {
            // Frames are a few bytes each: deflate would only add to them.
            EnablePerMessageDeflate = false,
            // A computer that's gone to sleep or off the network doesn't close; it goes quiet.
            KeepAliveInterval = TimeSpan.FromSeconds(5),
            MissedPingsBeforeClosing = 2,
            MaxMessageLength = LinkProtocol.MaxStreamFrameBytes
        }, ctx.RequestAborted);
        await using var pipe = new ServerLinkPipe(socket) { Stream = stream, Fingerprint = fingerprint };
        var name = CleanName(Uri.UnescapeDataString(ctx.Request.Headers.GetFirst(LinkProtocol.NameHeader) ?? ""));
        using var life = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted, pipe.Closed);
        try
        {
            await this.options.Opened(pipe, name, life.Token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            this.logger.LogWarning(ex, "Notcho pairing: the {Stream} stream failed", stream);
        }
        catch (OperationCanceledException)
        {
            // The other end went, or the server is stopping.
        }
    }

    /// <summary>
    /// The body, up to <paramref name="limit"/>. With its length given (as the client always does) it's read into an
    /// array of exactly that size; grown in a stream and copied out, a 50 MB image would briefly take three times that.
    /// </summary>
    static async Task<byte[]> ReadAllAsync(Stream body, long? length, int limit, CancellationToken cancellationToken)
    {
        if (length is { } known)
        {
            if (known > limit)
                throw new InvalidDataException("Too big");
            var exact = new byte[known];
            await body.ReadExactlyAsync(exact, cancellationToken);
            // Anything past the length it gave is more than it said.
            var past = new byte[1];
            if (await body.ReadAsync(past, cancellationToken) > 0)
                throw new InvalidDataException("Longer than it said");
            return exact;
        }

        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await body.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > limit)
                throw new InvalidDataException("Too big");
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    // ---------------------------------------------------------------------------------------------
    // Responses
    // ---------------------------------------------------------------------------------------------

    static string CleanName(string? name)
    {
        var trimmed = new string((name ?? "").Where(c => !Char.IsControl(c)).ToArray()).Trim();
        if (trimmed.Length > 63)
            trimmed = trimmed[..63];
        return trimmed.Length == 0 ? "Notcho" : trimmed;
    }

    static async Task<T?> ReadAsync<T>(HttpContext ctx, JsonTypeInfo<T> type) where T : class
    {
        try
        {
            return await JsonSerializer.DeserializeAsync(ctx.Request.Body, type, ctx.RequestAborted);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    static ValueTask Send<T>(HttpContext ctx, int status, T value, JsonTypeInfo<T> type)
    {
        ctx.Response.StatusCode = status;
        return ctx.Response.WriteBytesAsync(JsonSerializer.SerializeToUtf8Bytes(value, type), "application/json; charset=utf-8", ctx.RequestAborted);
    }

    static ValueTask Refuse(HttpContext ctx, int status, string reason)
        => Send(ctx, status, new LinkRefused(reason), LinkJson.Default.LinkRefused);
}

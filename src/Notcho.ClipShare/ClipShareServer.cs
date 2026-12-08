using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Notcho.Drop;
using Shiny.Net.HttpServer;

namespace Notcho.ClipShare;

public sealed class ClipShareServerOptions
{
    /// <summary>Taken, the system picks one: the port is in the mDNS record, so the others still find it.</summary>
    public int Port { get; set; } = ClipProtocol.DefaultPort;

    public IPAddress Address { get; set; } = IPAddress.Any;

    /// <summary>This install's identity (Notcho Drop's): the server's certificate, which the others pin.</summary>
    public required DropIdentity Identity { get; set; }

    /// <summary>The name a Notcho pairing with this one records it by. Read at each pairing.</summary>
    public Func<string> Name { get; set; } = () => Environment.MachineName;

    /// <summary>The code shown while pairing. Nobody can pair while it has none.</summary>
    public required ClipPairingCode Code { get; set; }

    /// <summary>Whether a certificate fingerprint is one this Notcho is paired with. Called on network threads.</summary>
    public Func<string, bool> IsPaired { get; set; } = _ => false;

    /// <summary>A Notcho proved it knew the code. Called on a network thread.</summary>
    public Action<ClipPairedPeer> Paired { get; set; } = _ => { };

    /// <summary>A paired Notcho stopped sharing with this one: its fingerprint. Called on a network thread.</summary>
    public Action<string> Unpaired { get; set; } = _ => { };

    /// <summary>A paired Notcho copied something. Called on a network thread.</summary>
    public Action<ClipReceived> Received { get; set; } = _ => { };

    public TimeProvider Time { get; set; } = TimeProvider.System;

    public ILogger Logger { get; set; } = NullLogger.Instance;
}

/// <summary>
/// Takes pairings and copies from other Notchos, over HTTPS with a certificate on both ends: the server's (this
/// install's identity) and the caller's, which says who it is. Pairing is two requests of SRP against the code shown
/// (see <see cref="ClipSrp"/>); after it, copies are taken only from paired fingerprints.
/// </summary>
public sealed class ClipShareServer : IAsyncDisposable
{
    static readonly TimeSpan SessionLifetime = TimeSpan.FromSeconds(60);
    const int MaxSessions = 4;
    const int StartsPerMinute = 10;

    readonly ClipShareServerOptions options;
    readonly ILogger logger;
    readonly SemaphoreSlim lifecycle = new(1, 1);
    readonly Lock gate = new();
    readonly ConcurrentDictionary<string, Session> sessions = new();
    readonly Dictionary<string, Queue<DateTimeOffset>> starts = new();
    HttpServer? server;

    public ClipShareServer(ClipShareServerOptions options)
    {
        this.options = options;
        this.logger = options.Logger;
    }

    /// <summary>The port listened on while running.</summary>
    public int? Port { get; private set; }

    public bool IsRunning => this.server != null;

    /// <summary>The last start's failure, if it failed.</summary>
    public string? Error { get; private set; }

    sealed record Session(ClipSrp.Server Srp, string Fingerprint, string SenderId, string SenderName, DateTimeOffset Created);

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
                    this.logger.LogWarning(ex, "Clipboard sharing couldn't listen on port {Port}", port);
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
            await Refuse(ctx, 403, ClipReasons.Bad);
            return;
        }
        var fingerprint = DropIdentity.FingerprintOf(certificate);

        if (path == ClipProtocol.ItemPath && HttpMethods.IsPost(method))
            await this.ItemAsync(ctx, fingerprint);
        else if (path == ClipProtocol.PairStartPath && HttpMethods.IsPost(method))
            await this.PairStartAsync(ctx, fingerprint);
        else if (path == ClipProtocol.PairFinishPath && HttpMethods.IsPost(method))
            await this.PairFinishAsync(ctx, fingerprint);
        else if (path == ClipProtocol.PairPath && HttpMethods.IsDelete(method))
            this.Unpair(ctx, fingerprint);
        else
            ctx.Response.StatusCode = 404;
    }

    // ---------------------------------------------------------------------------------------------
    // Pairing
    // ---------------------------------------------------------------------------------------------

    async Task PairStartAsync(HttpContext ctx, string fingerprint)
    {
        if (!this.MayStart(ctx.Connection.RemoteIpAddress))
        {
            await Refuse(ctx, 429, ClipReasons.Busy);
            return;
        }
        var start = await ReadAsync(ctx, ClipJson.Default.ClipPairStart);
        if (start == null)
        {
            await Refuse(ctx, 400, ClipReasons.Bad);
            return;
        }
        if (this.options.Code.Current() is not { } code)
        {
            await Refuse(ctx, 403, ClipReasons.NotPairing);
            return;
        }

        var now = this.options.Time.GetUtcNow();
        this.Sweep(now);
        if (this.sessions.Count >= MaxSessions)
        {
            await Refuse(ctx, 429, ClipReasons.Busy);
            return;
        }

        var srp = new ClipSrp.Server(ClipSrp.User(this.options.Identity.Fingerprint, fingerprint), code);
        var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();
        this.sessions[id] = new Session(srp, fingerprint, start.SenderId ?? "", CleanName(start.SenderName), now);
        await Send(ctx, 200, new ClipPairChallenge(id, Convert.ToBase64String(srp.Salt), Convert.ToBase64String(srp.B)), ClipJson.Default.ClipPairChallenge);
    }

    async Task PairFinishAsync(HttpContext ctx, string fingerprint)
    {
        var finish = await ReadAsync(ctx, ClipJson.Default.ClipPairFinish);
        // Each session is tried once, right or wrong, and only by the certificate that started it.
        if (finish == null || !this.sessions.TryRemove(finish.SessionId ?? "", out var session) || session.Fingerprint != fingerprint)
        {
            await Refuse(ctx, 400, ClipReasons.Bad);
            return;
        }
        if (this.options.Time.GetUtcNow() - session.Created > SessionLifetime || this.options.Code.Current() == null)
        {
            await Refuse(ctx, 403, ClipReasons.NotPairing);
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
            await Refuse(ctx, 403, ClipReasons.WrongCode);
            return;
        }

        this.options.Code.Used();
        this.options.Paired(new ClipPairedPeer(fingerprint, session.SenderId, session.SenderName));
        await Send(ctx, 200, new ClipPairDone(Convert.ToBase64String(m2), this.options.Identity.Id, CleanName(this.options.Name())), ClipJson.Default.ClipPairDone);
    }

    void Unpair(HttpContext ctx, string fingerprint)
    {
        if (this.options.IsPaired(fingerprint))
            this.options.Unpaired(fingerprint);
        ctx.Response.StatusCode = 204;
    }

    bool MayStart(IPAddress? address)
    {
        var key = address?.ToString() ?? "";
        var now = this.options.Time.GetUtcNow();
        lock (this.gate)
        {
            if (!this.starts.TryGetValue(key, out var times))
            {
                times = new Queue<DateTimeOffset>();
                this.starts[key] = times;
            }
            while (times.Count > 0 && now - times.Peek() > TimeSpan.FromMinutes(1))
                times.Dequeue();
            if (times.Count >= StartsPerMinute)
                return false;
            times.Enqueue(now);
            // Addresses quiet for a minute are forgotten: otherwise one entry each, forever.
            var old = this.starts
                .Where(s => s.Value.Count == 0 || now - s.Value.Last() > TimeSpan.FromMinutes(1))
                .Select(s => s.Key)
                .ToList();
            foreach (var quiet in old)
                this.starts.Remove(quiet);
            return true;
        }
    }

    void Sweep(DateTimeOffset now)
    {
        foreach (var old in this.sessions.Where(s => now - s.Value.Created > SessionLifetime).ToList())
            this.sessions.TryRemove(old.Key, out _);
    }

    // ---------------------------------------------------------------------------------------------
    // Copies
    // ---------------------------------------------------------------------------------------------

    async Task ItemAsync(HttpContext ctx, string fingerprint)
    {
        if (!this.options.IsPaired(fingerprint))
        {
            await Refuse(ctx, 403, ClipReasons.NotPaired);
            return;
        }

        var type = (ctx.Request.Headers.GetFirst("Content-Type") ?? "").Split(';')[0].Trim().ToLowerInvariant();
        var image = type == ClipProtocol.ImageType;
        if (!image && type != ClipProtocol.TextType)
        {
            await Refuse(ctx, 415, ClipReasons.Bad);
            return;
        }

        var limit = image ? ClipProtocol.MaxImageBytes : ClipProtocol.MaxTextBytes;
        byte[] body;
        try
        {
            if (!ctx.Request.IsMaxBodySizeReadOnly)
                ctx.Request.MaxBodySize = limit;
            body = await ReadAllAsync(ctx.Request.Body, ctx.Request.Headers.ContentLength, limit, ctx.RequestAborted);
        }
        catch (InvalidDataException)
        {
            await Refuse(ctx, 413, ClipReasons.TooBig);
            return;
        }
        catch (EndOfStreamException)
        {
            // Shorter than the length it gave.
            await Refuse(ctx, 400, ClipReasons.Bad);
            return;
        }
        if (body.Length == 0)
        {
            await Refuse(ctx, 400, ClipReasons.Bad);
            return;
        }

        var name = CleanName(Uri.UnescapeDataString(ctx.Request.Headers.GetFirst(ClipProtocol.NameHeader) ?? ""));
        var content = image ? ClipContent.OfImage(body) : ClipContent.OfText(Encoding.UTF8.GetString(body));
        ctx.Response.StatusCode = 204;
        this.options.Received(new ClipReceived(fingerprint, name, content));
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
        => Send(ctx, status, new ClipRefused(reason), ClipJson.Default.ClipRefused);
}

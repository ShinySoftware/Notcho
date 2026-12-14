using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Notcho.Deck.Modules;
using Shiny.Net.HttpServer;
using Shiny.Net.HttpServer.Sse;

namespace Notcho.Deck.Server;

// A socket module's conversation over plain HTTP, for a phone that can't open the module's WebSocket: iOS, with the Deck's
// certificate accepted for the page ("visit this website") but not installed and trusted, loads the page and its fetches
// and event streams, yet refuses a WebSocket to the same host. The module never knows: it gets the same IDeckPeer, with the
// same inbox, outbox and limits, and the same RunAsync. POST /open (with the token, as every other API call) starts a
// session; GET /stream?s= carries the module's frames down, one per event; POST /send?s= brings the phone's up, a JSON
// array at a time, in order; DELETE /stream?s= ends it when the page goes. The same checks as the socket (paired, shown, allowed, the Origin), and the same ends: a
// revoke, a hidden page or a grant taken away end the stream with a close event carrying the socket's close code.
public sealed partial class DeckServer
{
    /// <summary>
    /// How long a session lives without a stream: after the open, before its first stream, and after a stream ends, so a
    /// phone whose stream dropped picks up where it was rather than starting over.
    /// </summary>
    internal static readonly TimeSpan SessionIdle = TimeSpan.FromSeconds(15);

    /// <summary>The most sessions one phone may hold open at once: a page or two, opened again a few times.</summary>
    const int MaxSessionsPerDevice = 8;

    readonly ConcurrentDictionary<string, HttpPeer> sessions = new(StringComparer.Ordinal);

    /// <summary>The sessions open now, every phone's (for tests).</summary>
    internal int FallbackSessions => this.sessions.Count;

    /// <summary>A socket module over plain HTTP: <c>/open</c>, <c>/stream</c> or <c>/send</c>, from a phone whose token checked out.</summary>
    async Task ModuleFallbackAsync(HttpContext ctx, string moduleId, string what, DeckDevice device)
    {
        var get = String.Equals(ctx.Request.Method, "GET", StringComparison.OrdinalIgnoreCase);
        var post = String.Equals(ctx.Request.Method, "POST", StringComparison.OrdinalIgnoreCase);
        // A browser sends the page's Origin on every POST; a GET from the page may come without one, but one that names
        // another site is refused. The token is in a header, which a cross-site page can't send without a preflight.
        var origin = ctx.Request.Headers.GetFirst("Origin");
        if ((origin != null || !get) && !InputOrigin.IsSameOrigin(origin, ctx.Request.Host))
        {
            await SendError(ctx, 403, L.OnlyDeckPage);
            return;
        }

        if (what == DeckRoutes.OpenSegment && post)
            await this.OpenSessionAsync(ctx, moduleId, device);
        else if (what == DeckRoutes.StreamSegment && get)
            await this.StreamSessionAsync(ctx, moduleId, device);
        else if (what == DeckRoutes.SendSegment && post)
            await this.SendSessionAsync(ctx, moduleId, device);
        else if (what == DeckRoutes.StreamSegment && String.Equals(ctx.Request.Method, "DELETE", StringComparison.OrdinalIgnoreCase))
            await this.EndSessionAsync(ctx, moduleId, device);
        else
            await SendError(ctx, 405, L.NothingHere);
    }

    /// <summary>
    /// Starts a session, with the socket's checks: 404 for a module that isn't a socket's or isn't shown (the phone takes it
    /// as gone), 403 for a phone without its grant; then the module runs for it, as for a socket, until it ends.
    /// </summary>
    async Task OpenSessionAsync(HttpContext ctx, string moduleId, DeckDevice device)
    {
        if (!this.modules.TryGetValue(moduleId, out var found) || found is not IDeckSocketModule module || !this.IsShown(moduleId))
        {
            await SendError(ctx, 404, L.NothingHere);
            return;
        }
        if (!this.Allowed(module, device.Id))
        {
            await SendError(ctx, 403, L.NotAllowed);
            return;
        }
        if (this.sessions.Values.Count(s => s.DeviceId == device.Id) >= MaxSessionsPerDevice)
        {
            await SendError(ctx, 429, L.TooManyTries);
            return;
        }

        var peer = new HttpPeer(moduleId, device, module.Socket, new CancellationTokenSource(), this.options.Time);
        this.sessions[peer.Session] = peer;
        _ = Task.Run(() => this.RunSessionAsync(module, peer), CancellationToken.None);
        await SendJson(ctx, 200, new ModuleSession(peer.Session), DeckJson.Default.ModuleSession);
    }

    async Task RunSessionAsync(IDeckSocketModule module, HttpPeer peer)
    {
        try
        {
            await this.RunPeerAsync(module, peer);
        }
        finally
        {
            this.sessions.TryRemove(peer.Session, out _);
            peer.Dispose();
            this.Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>The session a request names, for this phone on this module: null (and 410 answered) for one that's gone, or never was.</summary>
    async Task<HttpPeer?> FindSessionAsync(HttpContext ctx, string moduleId, DeckDevice device)
    {
        var id = Query(ctx.Request.QueryString, DeckRoutes.SessionQuery);
        if (id != null && this.sessions.TryGetValue(id, out var peer) && peer.DeviceId == device.Id && peer.ModuleId == moduleId)
            return peer;
        await SendError(ctx, 410, L.NothingHere);
        return null;
    }

    async Task StreamSessionAsync(HttpContext ctx, string moduleId, DeckDevice device)
    {
        if (await this.FindSessionAsync(ctx, moduleId, device) is { } peer)
            await peer.StreamAsync(ctx);
    }

    /// <summary>The page went: the session ends now, rather than once it's gone <see cref="SessionIdle"/> without a stream.</summary>
    async Task EndSessionAsync(HttpContext ctx, string moduleId, DeckDevice device)
    {
        if (await this.FindSessionAsync(ctx, moduleId, device) is not { } peer)
            return;
        peer.Close();
        ctx.Response.StatusCode = 204;
    }

    /// <summary>
    /// The phone's frames, a JSON array, into the module's inbox in order: 204 once they're in. A frame over the module's
    /// limit ends the session (as it closes the socket) with 413; more than <see cref="DeckSockets.MaxBatch"/> frames, or a
    /// body that isn't an array, is 400.
    /// </summary>
    async Task SendSessionAsync(HttpContext ctx, string moduleId, DeckDevice device)
    {
        if (await this.FindSessionAsync(ctx, moduleId, device) is not { } peer)
            return;

        var max = (peer.Limits.MaxFrame + 16) * DeckSockets.MaxBatch;
        if (!ctx.Request.IsMaxBodySizeReadOnly)
            ctx.Request.MaxBodySize = max;
        if (ctx.Request.ContentLength > max)
        {
            await SendError(ctx, 413, L.NothingHere);
            return;
        }

        List<string>? frames;
        try
        {
            var body = await ReadBodyAsync(ctx.Request.Body, max, ctx.RequestAborted);
            frames = Frames(body);
        }
        catch (InvalidDataException)
        {
            await SendError(ctx, 413, L.NothingHere);
            return;
        }

        if (frames == null)
        {
            await SendError(ctx, 400, L.NothingHere);
            return;
        }
        if (frames.Any(f => Encoding.UTF8.GetByteCount(f) > peer.Limits.MaxFrame))
        {
            peer.Close(DeckSockets.TooBigCode);
            await SendError(ctx, 413, L.NothingHere);
            return;
        }

        if (await peer.DeliverAsync(frames))
            ctx.Response.StatusCode = 204;
        else
            await SendError(ctx, 410, L.NothingHere);
    }

    /// <summary>The frames in a body: each element of a JSON array, as its own JSON text; null for anything else, or too many.</summary>
    internal static List<string>? Frames(byte[] body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind != JsonValueKind.Array || document.RootElement.GetArrayLength() > DeckSockets.MaxBatch)
                return null;
            return document.RootElement.EnumerateArray().Select(e => e.GetRawText()).ToList();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    static async Task<byte[]> ReadBodyAsync(Stream body, int max, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = await body.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > max)
                throw new InvalidDataException("The body is too large.");
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    /// <summary>A query string's first value for a key, unescaped; null when it isn't there.</summary>
    internal static string? Query(string? query, string key)
    {
        if (String.IsNullOrEmpty(query))
            return null;
        return query.TrimStart('?')
            .Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2))
            .Where(p => Uri.UnescapeDataString(p[0]) == key)
            .Select(p => p.Length > 1 ? Uri.UnescapeDataString(p[1].Replace('+', ' ')) : "")
            .FirstOrDefault();
    }

    /// <summary>
    /// One phone on one module over plain HTTP. Its frames for the phone wait in the outbox (the oldest dropped for a slow
    /// phone, as on the socket) until a stream takes them; a newer stream takes over from an older one. With no stream for
    /// <see cref="SessionIdle"/>, it ends. However it ends, the stream (if there is one) is told why with
    /// <see cref="DeckSockets.CloseEvent"/>.
    /// </summary>
    sealed class HttpPeer : Peer, IDisposable
    {
        readonly TimeProvider time;
        readonly Lock gate = new();
        readonly SemaphoreSlim delivering = new(1, 1);
        /// <summary>Cancelled when the phone is told its line is ending (gone, denied): a stream stops and says so at once.</summary>
        readonly CancellationTokenSource told = new();
        CancellationTokenSource? stream;
        ITimer? idle;
        int code;

        public HttpPeer(string moduleId, DeckDevice device, DeckSocketOptions limits, CancellationTokenSource life, TimeProvider time) : base(moduleId, device, limits, life)
        {
            this.time = time;
            this.Session = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
            lock (this.gate)
                this.ArmIdle();
        }

        public string Session { get; }

        /// <summary>The close code it ended (or is ending) with; 0 while it's going.</summary>
        int Code => Volatile.Read(ref this.code);

        /// <summary>Under <see cref="gate"/>: ends the session if no stream comes within <see cref="SessionIdle"/>.</summary>
        void ArmIdle()
        {
            this.idle?.Dispose();
            this.idle = this.time.CreateTimer(_ => this.Close(1001), null, SessionIdle, Timeout.InfiniteTimeSpan);
        }

        /// <summary>
        /// The module's frames down an event stream, one per event, with a comment every so often to keep the line open, until
        /// the phone goes, a newer stream takes over, or the session ends (then a close event says why).
        /// </summary>
        public async Task StreamAsync(HttpContext ctx)
        {
            var mine = new CancellationTokenSource();
            CancellationTokenSource? before;
            lock (this.gate)
            {
                before = this.stream;
                this.stream = mine;
                this.idle?.Dispose();
                this.idle = null;
            }
            Stop(before);

            try
            {
                await ctx.SendEventsAsync(async events =>
                {
                    using var reading = CancellationTokenSource.CreateLinkedTokenSource(events.Aborted, mine.Token, this.told.Token);
                    try
                    {
                        // Ends by itself once the session has closed and everything queued has gone down.
                        await foreach (var text in this.Outbox.Reader.ReadAllAsync(reading.Token))
                            await events.SendAsync(text, events.Aborted);
                    }
                    catch (OperationCanceledException)
                    {
                        // The phone went, a newer stream took over, or the phone is being told its line is ending.
                    }
                    if (this.Code != 0 && !events.Aborted.IsCancellationRequested && !mine.IsCancellationRequested)
                        await events.SendAsync(DeckSockets.CloseEvent, this.Code.ToString(CultureInfo.InvariantCulture), events.Aborted);
                }, Heartbeat);
            }
            catch (OperationCanceledException)
            {
                // The phone went.
            }
            catch (IOException)
            {
                // The phone went mid-write.
            }
            finally
            {
                lock (this.gate)
                {
                    if (this.stream == mine)
                    {
                        this.stream = null;
                        // Still going: kept a while for the phone's next stream.
                        if (this.Code == 0)
                            this.ArmIdle();
                    }
                }
                mine.Dispose();
            }
        }

        static void Stop(CancellationTokenSource? stream)
        {
            try
            {
                stream?.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // That stream had already ended.
            }
        }

        /// <summary>The phone's frames into the inbox, in order, one POST's after another's: false once the session has ended.</summary>
        public async Task<bool> DeliverAsync(IReadOnlyList<string> frames)
        {
            try
            {
                await this.delivering.WaitAsync(this.Closed);
                try
                {
                    foreach (var frame in frames)
                        await this.Inbox.Writer.WriteAsync(frame, this.Closed);
                    return true;
                }
                finally
                {
                    this.delivering.Release();
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or ChannelClosedException or ObjectDisposedException)
            {
                return false;
            }
        }

        protected override void Tell(int code, string reason)
        {
            Interlocked.CompareExchange(ref this.code, code, 0);
            try
            {
                this.told.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Already over.
            }
        }

        public override void Close(int code = 1000)
        {
            Interlocked.CompareExchange(ref this.code, code, 0);
            this.Inbox.Writer.TryComplete();
            lock (this.gate)
            {
                this.idle?.Dispose();
                this.idle = null;
            }
            base.Close(code);
        }

        public void Dispose()
        {
            lock (this.gate)
            {
                this.idle?.Dispose();
                this.idle = null;
            }
            this.Life.Dispose();
        }
    }
}

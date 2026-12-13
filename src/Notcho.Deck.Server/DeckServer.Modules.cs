using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Notcho.Deck.Modules;
using Shiny.Net.HttpServer;
using Shiny.Net.HttpServer.WebSockets;

namespace Notcho.Deck.Server;

// The phone pages' modules: every module's socket (or hub, DeckServer.Hubs.cs) at /api/p/{id} and its files at
// /api/p/{id}/f/{name}, behind the same checks (the upgrade, the Origin, the token, the frame limit), and closed on revoke,
// stop, or the page being hidden. A module only ever meets a paired phone, through IDeckPeer or its hub; it never sees the
// HttpContext, so it can't skip a check.
public sealed partial class DeckServer
{
    static readonly TimeSpan SocketAuthTimeout = TimeSpan.FromSeconds(10);
    /// <summary>A phone told its page is gone gets this long to answer the close before its socket is torn down.</summary>
    static readonly TimeSpan GoneGrace = TimeSpan.FromSeconds(5);
    /// <summary>The largest file a module may hand a phone: thumbnails are tens of KB.</summary>
    const int MaxModuleFile = 8 * 1024 * 1024;
    const int MaxFileName = 200;
    /// <summary>The phone's frames waiting for the module: past this, the server stops reading until it catches up.</summary>
    const int Inbox = 64;

    readonly Lock pagesGate = new();
    /// <summary>The modules from <see cref="DeckServerOptions.Pages"/> as the server last started, by id.</summary>
    IReadOnlyDictionary<string, IDeckPageModule> modules = new Dictionary<string, IDeckPageModule>();
    /// <summary>Which modules phones see, by id, as last worked out. Only under <see cref="pagesGate"/>.</summary>
    Dictionary<string, bool> shown = [];

    /// <summary>
    /// Works out again which modules phones see: after the user hid or showed one (<see cref="DeckServerOptions.HiddenPages"/>),
    /// or a module's <see cref="IDeckPageModule.IsShown"/> changed. The phones hear it as a <c>pages</c> event, and a
    /// module that's gone has its sockets closed with <see cref="DeckSockets.GoneCode"/>.
    /// </summary>
    public void RefreshPages()
    {
        List<string> hidden;
        bool changed;
        lock (this.pagesGate)
        {
            var now = this.WorkOutShown();
            hidden = now.Where(p => !p.Value && this.shown.GetValueOrDefault(p.Key)).Select(p => p.Key).ToList();
            changed = now.Count != this.shown.Count || now.Any(p => this.shown.GetValueOrDefault(p.Key) != p.Value);
            this.shown = now;
        }
        if (!changed)
            return;

        foreach (var peer in this.peers.Values.Where(p => hidden.Contains(p.ModuleId)))
            peer.Gone();
        this.HideHubs(hidden);
        var data = JsonSerializer.Serialize(this.PageStates(), DeckJson.Default.PageStateArray);
        foreach (var connection in this.connections.Values)
            connection.Channel.Writer.TryWrite((DeckEvents.Pages, data));
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Every module, and whether phones see its page: the deck's own keys always, then each module's.</summary>
    PageState[] PageStates()
    {
        lock (this.pagesGate)
            return [new PageState("deck", true), .. this.shown.Select(p => new PageState(p.Key, p.Value))];
    }

    bool IsShown(string moduleId)
    {
        lock (this.pagesGate)
            return this.shown.GetValueOrDefault(moduleId);
    }

    /// <summary>Shown when the module says this computer can do it and the user hasn't hidden it. Its chip running is why it's here at all.</summary>
    Dictionary<string, bool> WorkOutShown()
    {
        var hidden = this.options.HiddenPages;
        return this.modules.Values.ToDictionary(m => m.Id, m => !hidden.Contains(m.Id) && ShownSafely(m));
    }

    bool ShownSafely(IDeckPageModule module)
    {
        try
        {
            return module.IsShown;
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "The {Module} module couldn't say whether it's shown", module.Id);
            return false;
        }
    }

    void StartModules()
    {
        // Two with one id would share a route: the first registered keeps it.
        var byId = new Dictionary<string, IDeckPageModule>(StringComparer.Ordinal);
        foreach (var module in this.options.Pages.Where(m => !byId.ContainsKey(m.Id)))
            byId[module.Id] = module;
        foreach (var twice in this.options.Pages.Where(m => byId[m.Id] != m))
            this.logger.LogWarning("Two deck page modules have the id {Module}; only the first is served", twice.Id);

        this.modules = byId;
        foreach (var module in byId.Values)
            module.Changed += this.OnModuleChanged;
        lock (this.pagesGate)
            this.shown = this.WorkOutShown();
    }

    void StopModules()
    {
        foreach (var module in this.modules.Values)
            module.Changed -= this.OnModuleChanged;
        this.modules = new Dictionary<string, IDeckPageModule>();
        lock (this.pagesGate)
            this.shown = [];
    }

    void OnModuleChanged(object? sender, EventArgs e) => this.RefreshPages();

    /// <summary>
    /// The module a path names, and what of it: the file it asks for, its uploads (the tus endpoint or one upload under
    /// it), or else its socket; null for a path that isn't a module's.
    /// </summary>
    static ModuleTarget? ModuleRoute(string path)
    {
        if (!path.StartsWith(DeckRoutes.ModulePrefix, StringComparison.Ordinal))
            return null;
        var rest = path[DeckRoutes.ModulePrefix.Length..];
        var slash = rest.IndexOf('/');
        if (slash < 0)
            return rest.Length == 0 ? null : new ModuleTarget(rest, null, false);
        if (slash == 0)
            return null;

        var tail = rest[slash..];
        if (tail == DeckRoutes.UploadSegment || tail.StartsWith(DeckRoutes.UploadSegment + "/", StringComparison.Ordinal))
            return new ModuleTarget(rest[..slash], null, true);
        if (!tail.StartsWith(DeckRoutes.FileSegment, StringComparison.Ordinal))
            return null;
        return new ModuleTarget(rest[..slash], Uri.UnescapeDataString(tail[DeckRoutes.FileSegment.Length..]), false);
    }

    readonly record struct ModuleTarget(string Id, string? File, bool Upload);

    /// <summary>
    /// One phone's socket on a module, from the upgrade to the close: the module's own socket, or its hub. The token is the
    /// first frame (in a hub, the handshake). Only once the phone is known, and its page is shown, does the module hear of it.
    /// </summary>
    async Task ModuleSocketAsync(HttpContext ctx, string moduleId)
    {
        this.modules.TryGetValue(moduleId, out var found);
        if (found is IDeckHubModule hubModule)
        {
            await this.HubSocketAsync(ctx, hubModule);
            return;
        }
        if (found is not IDeckSocketModule module)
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

        var limits = module.Socket;
        var aborted = ctx.RequestAborted;
        await using var socket = await ctx.AcceptWebSocketAsync(new WebSocketAcceptOptions
        {
            EnablePerMessageDeflate = limits.Deflate,
            KeepAliveInterval = limits.KeepAlive,
            // The token frame too: a phone can't send anything bigger before it's known either.
            MaxMessageLength = limits.MaxFrame
        }, aborted);

        var device = await this.ReadSocketAuthAsync(socket, aborted);
        if (device == null)
        {
            await CloseQuietly(socket, WebSocketCloseStatus.PolicyViolation, "Not paired.");
            return;
        }
        if (!this.IsShown(moduleId))
        {
            await CloseQuietly(socket, (WebSocketCloseStatus)DeckSockets.GoneCode, "Not shown.");
            return;
        }
        if (!this.Allowed(module, device.Id))
        {
            await CloseQuietly(socket, (WebSocketCloseStatus)DeckSockets.DeniedCode, "Not allowed.");
            return;
        }

        using var life = CancellationTokenSource.CreateLinkedTokenSource(aborted);
        var peer = new Peer(moduleId, device, socket, limits, life);
        this.peers[peer.Key] = peer;
        // Revoked, or hidden, between the token and being in the table: closed as if it had been there already.
        if (!this.IsPaired(device.Id))
            peer.Close();
        else if (!this.IsShown(moduleId))
            peer.Gone();
        this.Changed?.Invoke(this, EventArgs.Empty);

        var reader = Task.Run(peer.ReadAsync, CancellationToken.None);
        var pump = Task.Run(peer.PumpAsync, CancellationToken.None);
        try
        {
            await module.RunAsync(peer, life.Token);
        }
        catch (OperationCanceledException)
        {
            // The phone went away, slept, or was revoked.
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "The {Module} module failed for a phone", moduleId);
        }
        finally
        {
            this.peers.TryRemove(peer.Key, out _);
            peer.Close();
            await Task.WhenAll(reader, pump);
            this.Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Whether a phone has the grant a page needs, if it needs one.</summary>
    bool Allowed(IDeckPageModule module, string deviceId) => module.Grant is not { } grant || this.options.Allows(deviceId, grant);

    /// <summary>
    /// A phone's grants changed (Settings ▸ Paired Devices): the connections of every phone no longer allowed a page are closed, with
    /// <see cref="DeckSockets.DeniedCode"/> or <see cref="DeckHubs.Denied"/>, so its page says why.
    /// </summary>
    public void RefreshGrants()
    {
        foreach (var peer in this.peers.Values.Where(p => this.modules.TryGetValue(p.ModuleId, out var m) && !this.Allowed(m, p.DeviceId)))
            peer.Denied();
        foreach (var module in this.hubModules.Where(m => m.Grant != null))
            this.DisconnectHubs(module, c => c.UserId is not { } id || !this.Allowed(module, id), DeckHubs.Denied);
    }

    bool IsPaired(string deviceId)
    {
        lock (this.gate)
            return this.LoadedDevices.Any(d => d.Id == deviceId);
    }

    async Task<DeckDevice?> ReadSocketAuthAsync(Shiny.Net.HttpServer.WebSockets.WebSocket socket, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(SocketAuthTimeout);
        try
        {
            var first = await socket.ReceiveAsync(timeout.Token);
            var frame = first?.Type == WebSocketOpcode.Text ? Parse(first.Text, DeckJson.Default.SocketAuth) : null;
            return frame?.T == DeckSockets.Auth ? this.AuthenticateToken(frame.Token) : null;
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or WebSocketProtocolException)
        {
            return null;
        }
    }

    static T? Parse<T>(string text, JsonTypeInfo<T> type) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize(text, type);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// A module's file for a paired phone (<see cref="IDeckFiles"/>): only a module that's shown, only a plain name, and
    /// only up to <see cref="MaxModuleFile"/>. Kept a few minutes by the phone, never by anything between.
    /// </summary>
    async Task ModuleFileAsync(HttpContext ctx, string moduleId, string name, DeckDevice device)
    {
        if (!this.modules.TryGetValue(moduleId, out var module) || module is not IDeckFiles files || !this.IsShown(moduleId))
        {
            await SendError(ctx, 404, L.NothingHere);
            return;
        }
        if (!this.Allowed(module, device.Id))
        {
            await SendError(ctx, 403, L.NotAllowed);
            return;
        }
        if (!IsPlainName(name))
        {
            await SendError(ctx, 400, L.NothingHere);
            return;
        }

        DeckFile? file;
        try
        {
            file = await files.GetAsync(device.Id, name, ctx.RequestAborted);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            this.logger.LogWarning(ex, "The {Module} module couldn't give a phone {File}", moduleId, name);
            await SendError(ctx, 500, L.DidntWork);
            return;
        }

        if (file == null)
        {
            await SendError(ctx, 404, L.NothingHere);
            return;
        }
        if (file.Content.Length > MaxModuleFile)
        {
            this.logger.LogWarning("The {Module} module's {File} is too big for a phone ({Bytes} bytes)", moduleId, name, file.Content.Length);
            await SendError(ctx, 500, L.DidntWork);
            return;
        }
        ctx.Response.Headers.Set("Cache-Control", "private, max-age=300");
        await ctx.Response.WriteBytesAsync(file.Content, file.ContentType, ctx.RequestAborted);
    }

    /// <summary>A file name with no way out of wherever the module looks: no separators, no <c>..</c>, nothing unprintable.</summary>
    internal static bool IsPlainName(string name)
        => name.Length is > 0 and <= MaxFileName
            && !name.Contains('/')
            && !name.Contains('\\')
            && !name.Contains("..", StringComparison.Ordinal)
            && !name.Any(Char.IsControl);

    /// <summary>
    /// One phone on one module's socket: the server reads the socket into an inbox the module takes frames from, and sends
    /// from a bounded outbox, so a slow phone never holds the module up. However it ends, <c>life</c> is cancelled.
    /// </summary>
    sealed class Peer(string moduleId, DeckDevice device, Shiny.Net.HttpServer.WebSockets.WebSocket socket, DeckSocketOptions limits, CancellationTokenSource life) : IDeckPeer
    {
        readonly Channel<string> inbox = Channel.CreateBounded<string>(new BoundedChannelOptions(Inbox) { SingleReader = true, SingleWriter = true, FullMode = BoundedChannelFullMode.Wait });
        readonly Channel<string> outbox = Channel.CreateBounded<string>(new BoundedChannelOptions(Math.Max(1, limits.Outbox)) { SingleReader = true, FullMode = BoundedChannelFullMode.DropOldest });
        int gone;

        public Guid Key { get; } = Guid.NewGuid();

        public string ModuleId => moduleId;

        public string DeviceId => device.Id;

        public string DeviceName => device.Name;

        public ValueTask SendAsync<T>(T frame, JsonTypeInfo<T> type)
        {
            this.outbox.Writer.TryWrite(JsonSerializer.Serialize(frame, type));
            return ValueTask.CompletedTask;
        }

        public async IAsyncEnumerable<T> ReceiveAsync<T>(JsonTypeInfo<T> type)
        {
            while (await this.WaitAsync())
            {
                while (this.inbox.Reader.TryRead(out var text))
                {
                    var frame = Read(text, type);
                    if (frame is { } parsed)
                        yield return parsed;
                }
            }
        }

        /// <summary>Whether there's more to read: false once the socket has ended (and everything it sent is read) or it's closed.</summary>
        async ValueTask<bool> WaitAsync()
        {
            try
            {
                return await this.inbox.Reader.WaitToReadAsync(life.Token);
            }
            catch (OperationCanceledException)
            {
                return false;
            }
        }

        static T? Read<T>(string text, JsonTypeInfo<T> type)
        {
            try
            {
                return JsonSerializer.Deserialize(text, type);
            }
            catch (JsonException)
            {
                return default;
            }
        }

        /// <summary>The socket into the inbox, until it closes; then the module is told, through <c>life</c>.</summary>
        public async Task ReadAsync()
        {
            try
            {
                var texts = this.ReadSocketAsync();
                await foreach (var text in texts)
                    await this.inbox.Writer.WriteAsync(text, life.Token);
            }
            catch (Exception)
            {
                // The phone went away, slept, sent a frame over the limit, or was closed from here. Never thrown on: the
                // socket's end is awaited in a finally.
            }
            finally
            {
                this.inbox.Writer.TryComplete();
                this.Cancel();
            }
        }

        async IAsyncEnumerable<string> ReadSocketAsync()
        {
            while (await socket.ReceiveAsync(life.Token) is { } message)
            {
                if (message.Type == WebSocketOpcode.Text)
                    yield return message.Text;
            }
        }

        /// <summary>The outbox onto the socket, until it closes.</summary>
        public async Task PumpAsync()
        {
            try
            {
                await foreach (var text in this.outbox.Reader.ReadAllAsync(life.Token))
                    await socket.SendAsync(text, life.Token);
            }
            catch (Exception)
            {
                // A send into a socket that was going anyway.
            }
        }

        /// <summary>
        /// Its page is gone (hidden, or its chip off): the phone is told with <see cref="DeckSockets.GoneCode"/>, so it
        /// doesn't try again, and the socket is torn down if it doesn't answer soon.
        /// </summary>
        public void Gone()
        {
            if (Interlocked.Exchange(ref this.gone, 1) == 1)
                return;
            _ = CloseQuietly(socket, (WebSocketCloseStatus)DeckSockets.GoneCode, "Not shown.");
            try
            {
                life.CancelAfter(GoneGrace);
            }
            catch (ObjectDisposedException)
            {
                // Already closed.
            }
        }

        /// <summary>
        /// The phone isn't allowed the page any more: told with <see cref="DeckSockets.DeniedCode"/>, and torn down if it
        /// doesn't answer soon.
        /// </summary>
        public void Denied()
        {
            if (Interlocked.Exchange(ref this.gone, 1) == 1)
                return;
            _ = CloseQuietly(socket, (WebSocketCloseStatus)DeckSockets.DeniedCode, "Not allowed.");
            try
            {
                life.CancelAfter(GoneGrace);
            }
            catch (ObjectDisposedException)
            {
                // Already closed.
            }
        }

        /// <summary>Ends the socket from here: the phone was revoked, the server is stopping, or the module let go.</summary>
        public void Close()
        {
            this.outbox.Writer.TryComplete();
            this.Cancel();
        }

        void Cancel()
        {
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

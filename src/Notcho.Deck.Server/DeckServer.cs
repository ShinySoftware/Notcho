using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Shiny.Net.HttpServer;
using Shiny.Net.HttpServer.Localization;
using Shiny.Net.HttpServer.Security;
using Shiny.Net.HttpServer.Sse;
using Shiny.Net.HttpServer.StaticFiles;
using Shiny.Net.HttpServer.WebSockets;

namespace Notcho.Deck.Server;

public sealed class DeckServerOptions
{
    /// <summary>The port to listen on. Taken by something else, the server falls back to one the system picks.</summary>
    public int Port { get; set; } = DefaultPort;

    public const int DefaultPort = 47800;

    /// <summary>Every interface by default: the deck is for phones on the local network.</summary>
    public IPAddress Address { get; set; } = IPAddress.Any;

    /// <summary>What the phone calls this computer.</summary>
    public string ComputerName { get; set; } = Environment.MachineName;

    public TimeProvider Time { get; set; } = TimeProvider.System;

    public ILogger Logger { get; set; } = NullLogger.Instance;

    /// <summary>
    /// Asked after a right code, with the device's name, when set: true lets it pair. For "Ask before pairing".
    /// </summary>
    public Func<string, CancellationToken, Task<bool>>? ApprovePairing { get; set; }

    /// <summary>Pairing attempts allowed per address per minute.</summary>
    public int PairAttemptsPerMinute { get; set; } = 5;

    /// <summary>
    /// Serves over HTTPS with this certificate (see <see cref="DeckCertificate"/>); plain HTTP when null.
    /// Read each time the server starts.
    /// </summary>
    public X509Certificate2? Certificate { get; set; }

    /// <summary>
    /// Mouse and keyboard from paired phones, through the input socket; none when null. Who may drive is
    /// decided there, per device, every time.
    /// </summary>
    public IDeckInput? Input { get; set; }

    /// <summary>
    /// Game controllers from paired phones, through the gamepad socket; none when null. Whether phones may be controllers
    /// is decided there, every time.
    /// </summary>
    public IDeckGamepads? Gamepads { get; set; }

    /// <summary>
    /// The teleprompter, read and driven by paired phones through the teleprompter socket; that socket isn't there when
    /// null (the Teleprompter chip is off).
    /// </summary>
    public IDeckTeleprompter? Teleprompter { get; set; }
}

public enum DeckServerStatus
{
    Stopped,
    Starting,
    Running,
    Failed
}

/// <summary>
/// The deck on the local network: Shiny.Net.HttpServer serving the phone app, an API to read the deck and
/// press its keys, and a stream of changes. Started and stopped as often as the user likes.
/// </summary>
/// <remarks>
/// <para>
/// A phone can only press keys and turn dials that are on the deck, by id. What a key does, and every
/// parameter it runs with, comes from the deck; the one value a phone sends is a dial's position, which
/// the host clamps to the dial's range.
/// </para>
/// <para>
/// Every <c>/api</c> request but pairing carries a device token. Only a SHA-256 of each token is kept.
/// </para>
/// </remarks>
public sealed partial class DeckServer : IAsyncDisposable
{
    /// <summary>Self only: the phone app loads nothing from anywhere else. WebAssembly needs wasm-unsafe-eval.</summary>
    const string ContentSecurityPolicy =
        "default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; style-src 'self' 'unsafe-inline'; " +
        "img-src 'self' data: blob:; connect-src 'self' ws: wss:; font-src 'self' data:; manifest-src 'self'; " +
        "base-uri 'self'; frame-ancestors 'none'; form-action 'self'";

    const string WebAppResource = "Notcho.Deck.zip";
    const int MaxDeviceName = 40;
    static readonly TimeSpan LastSeenSaveEvery = TimeSpan.FromMinutes(1);
    static readonly TimeSpan Heartbeat = TimeSpan.FromSeconds(15);
    /// <summary>
    /// What a phone reads in its own language (from the request's Accept-Language, see <see cref="Build"/>), and
    /// the status the computer shows in its own. Read when used, so one copy serves both.
    /// </summary>
    static readonly DeckServerLocalized L = new(Strings.For<DeckServer>());

    readonly IDeckHost host;
    readonly IDeckDeviceStore store;
    readonly DeckServerOptions options;
    readonly ILogger logger;
    readonly SemaphoreSlim lifecycle = new(1, 1);
    readonly Lock gate = new();
    readonly ConcurrentDictionary<Guid, Connection> connections = new();
    readonly ConcurrentDictionary<string, DialSlot> dials = new();
    readonly ConcurrentDictionary<Guid, InputConnection> inputs = new();
    readonly ConcurrentDictionary<Guid, GamepadConnection> gamepads = new();
    readonly ConcurrentDictionary<Guid, TeleprompterConnection> teleprompters = new();
    readonly Dictionary<IPAddress, Queue<DateTimeOffset>> pairAttempts = new();
    /// <summary>
    /// The paired devices, read from the store the first time they're needed, not when Notcho starts: the
    /// store may be the system keychain, which shouldn't be touched by someone who never uses Remote.
    /// </summary>
    List<DeckDevice>? devices;
    HttpServer? server;

    public DeckServer(IDeckHost host, IDeckDeviceStore store, DeckServerOptions options)
    {
        this.host = host;
        this.store = store;
        this.options = options;
        this.logger = options.Logger;
        this.Pairing = new DeckPairing(options.Time);
    }

    public DeckPairing Pairing { get; }

    /// <summary>The devices, read on first use. Only under <see cref="gate"/>.</summary>
    List<DeckDevice> LoadedDevices => this.devices ??= this.store.Load().ToList();

    public DeckServerStatus Status { get; private set; } = DeckServerStatus.Stopped;

    /// <summary>Why it couldn't start, or stopped on its own.</summary>
    public string? Error { get; private set; }

    /// <summary>The port plain HTTP listens on, while running. With HTTPS on, it only redirects to <see cref="HttpsPort"/>.</summary>
    public int? Port { get; private set; }

    /// <summary>The port HTTPS listens on, while running with a certificate: the next one after <see cref="Port"/>.</summary>
    public int? HttpsPort { get; private set; }

    /// <summary>The port phones should use: HTTPS's when it's on.</summary>
    public int? PhonePort => this.HttpsPort ?? this.Port;

    /// <summary>Whether it's serving over HTTPS, while running.</summary>
    public bool IsHttps { get; private set; }

    /// <summary>Where a phone downloads the certificate to trust it, while serving over HTTPS.</summary>
    public const string CertificatePath = "/notcho-deck.cer";

    public DeckServerOptions Options => this.options;

    public IReadOnlyList<DeckDevice> Devices
    {
        get
        {
            lock (this.gate)
                return this.LoadedDevices.ToList();
        }
    }

    /// <summary>The paired devices with the deck open now.</summary>
    public IReadOnlyCollection<string> ConnectedDeviceIds => this.connections.Values.Select(c => c.DeviceId).Distinct().ToList();

    /// <summary>The paired devices driving the mouse and keyboard now: connected, and allowed to.</summary>
    public IReadOnlyCollection<string> InputDeviceIds => this.inputs.Values.Where(i => i.Access == InputAccess.Allowed).Select(i => i.DeviceId).Distinct().ToList();

    /// <summary>Whether the phone app is built into this server (it isn't in a build that skipped it).</summary>
    public static bool HasWebApp => typeof(DeckServer).Assembly.GetManifestResourceInfo(WebAppResource) != null;

    /// <summary>The status, the devices or the connections changed. May be raised on any thread.</summary>
    public event EventHandler? Changed;

    /// <summary>A device paired. May be raised on any thread.</summary>
    public event EventHandler<DeckDevice>? Paired;

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        await this.lifecycle.WaitAsync(cancellationToken);
        try
        {
            if (this.server != null)
                return;

            this.SetStatus(DeckServerStatus.Starting, null);
            HttpServer? started = null;
            Exception? failure = null;
            int[] ports = this.options.Port == 0 ? [0] : [this.options.Port, 0];
            foreach (var port in ports)
            {
                var attempt = this.Build(port);
                try
                {
                    await attempt.StartAsync(cancellationToken);
                    started = attempt;
                    break;
                }
                catch (Exception ex) when (ex is SocketException or IOException or InvalidOperationException)
                {
                    failure = ex;
                    this.logger.LogWarning(ex, "The deck couldn't listen on port {Port}", port);
                    await attempt.DisposeAsync();
                }
            }

            if (started == null)
            {
                this.SetStatus(DeckServerStatus.Failed, L.CouldntStartFormat(failure?.Message ?? L.NoPortFree));
                return;
            }

            this.server = started;
            this.Port = ReadPort(started.ListenUrls, "http");
            this.HttpsPort = ReadPort(started.ListenUrls, "https");
            this.IsHttps = this.HttpsPort != null;
            started.StateTransitioned += this.OnServerState;
            this.host.Changed += this.OnHostChanged;
            if (this.options.Input is { } input)
                input.AccessChanged += this.OnInputAccessChanged;
            if (this.options.Gamepads is { } pads)
                pads.AccessChanged += this.OnGamepadAccessChanged;
            if (this.options.Teleprompter is { } prompter)
            {
                prompter.Changed += this.OnTeleprompterChanged;
                prompter.Moved += this.OnTeleprompterMoved;
            }
            this.Pairing.Start();
            this.SetStatus(DeckServerStatus.Running, null);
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
            await this.StopCoreAsync();
            this.SetStatus(DeckServerStatus.Stopped, null);
        }
        finally
        {
            this.lifecycle.Release();
        }
    }

    async Task StopCoreAsync()
    {
        this.host.Changed -= this.OnHostChanged;
        if (this.options.Input is { } input)
            input.AccessChanged -= this.OnInputAccessChanged;
        if (this.options.Gamepads is { } pads)
            pads.AccessChanged -= this.OnGamepadAccessChanged;
        if (this.options.Teleprompter is { } prompter)
        {
            prompter.Changed -= this.OnTeleprompterChanged;
            prompter.Moved -= this.OnTeleprompterMoved;
        }
        this.StopTeleprompterFlush();
        this.Pairing.Stop();
        foreach (var connection in this.connections.Values)
            connection.Channel.Writer.TryComplete();
        foreach (var socket in this.inputs.Values)
            socket.Close();
        foreach (var pad in this.gamepads.Values)
            pad.Close();
        foreach (var reader in this.teleprompters.Values)
            reader.Close();

        var running = this.server;
        this.server = null;
        this.Port = null;
        this.HttpsPort = null;
        this.IsHttps = false;
        if (running == null)
            return;
        running.StateTransitioned -= this.OnServerState;
        try
        {
            await running.StopAsync(CancellationToken.None);
        }
        finally
        {
            await running.DisposeAsync();
        }
    }

    /// <summary>Forgets a device: its token stops working and its open deck goes back to pairing.</summary>
    public void Revoke(string deviceId)
    {
        lock (this.gate)
        {
            this.LoadedDevices.RemoveAll(d => d.Id == deviceId);
            this.store.Save(this.LoadedDevices.ToList());
        }
        foreach (var connection in this.connections.Values.Where(c => c.DeviceId == deviceId))
        {
            connection.Channel.Writer.TryWrite((DeckEvents.Revoked, "{}"));
            connection.Channel.Writer.TryComplete();
        }
        foreach (var input in this.inputs.Values.Where(i => i.DeviceId == deviceId))
            input.Close();
        foreach (var pad in this.gamepads.Values.Where(p => p.DeviceId == deviceId))
            pad.Close();
        foreach (var reader in this.teleprompters.Values.Where(r => r.DeviceId == deviceId))
            reader.Close();
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public void RevokeAll()
    {
        foreach (var device in this.Devices)
            this.Revoke(device.Id);
    }

    void SetStatus(DeckServerStatus status, string? error)
    {
        this.Status = status;
        this.Error = error;
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    void OnServerState(object? sender, HttpServerStateChange change)
    {
        if (change.State != HttpServerState.Stopped || change.Reason is HttpServerStateReason.Requested or HttpServerStateReason.Restarting or HttpServerStateReason.Disposed)
            return;
        this.logger.LogError(change.Exception, "The deck server went down: {Reason}", change.Reason);
        this.SetStatus(DeckServerStatus.Failed, L.StoppedFormat(change.Exception?.Message ?? change.Reason.ToString()));
    }

    static int? ReadPort(IEnumerable<string> urls, string scheme)
        => urls.Select(u => Uri.TryCreate(u, UriKind.Absolute, out var uri) ? uri : null).FirstOrDefault(u => u?.Scheme == scheme)?.Port;

    // ---------------------------------------------------------------------------------------------
    // The HTTP server
    // ---------------------------------------------------------------------------------------------

    HttpServer Build(int port)
    {
        var settings = new HttpServerOptions
        {
            HideExceptionDetails = true,
            // A laptop moves between networks; bound to every interface, the server keeps answering.
            RebindOnNetworkChange = true
        };
        if (this.options.Certificate is { } certificate)
        {
            // HTTPS on the next port up; plain HTTP stays where it was and sends phones there, so an address
            // or bookmark from before HTTPS was turned on still works instead of getting an empty response.
            settings.Listen(this.options.Address, port);
            settings.Listen(this.options.Address, port == 0 ? 0 : port + 1).Https = new HttpsOptions { Certificate = certificate };
        }
        else
        {
            settings.Address = this.options.Address;
            settings.Port = port;
        }
        var http = new HttpServer(settings);

        // A browser can only reach this by IP, by this computer's .local name, or on loopback.
        http.UseHostFiltering(o => o.AllowedHosts.Add("*.local"));
        http.UseSecurityHeaders(o =>
        {
            o.ContentSecurityPolicy = ContentSecurityPolicy;
            o.FrameOptions = "DENY";
            o.ReferrerPolicy = "no-referrer";
        });
        // The phone's language for what it's told (French, Spanish, else English), for the length of each
        // request. Only the UI culture: numbers and dates stay formatted as this computer's.
        http.UseRequestLocalization(o =>
        {
            o.AddSupportedUICultures("en", "fr", "es");
            o.DefaultRequestCulture = new RequestCulture(CultureInfo.CurrentCulture, CultureInfo.GetCultureInfo("en"));
        });
        http.Use((Func<HttpContext, RequestDelegate, ValueTask>)this.ApiAsync);

        if (HasWebApp)
        {
            var source = new ZipFileSource(typeof(DeckServer).Assembly, WebAppResource, null!) { PrecompressedEncodings = ["gzip"] };
            http.UseBlazorWebAssembly(source, o => o.FallbackFile = "index.html");
        }
        else
        {
            http.OnRequest(ctx => ctx.Response.WriteTextAsync($"<!doctype html><title>Notcho Deck</title><p>{L.NoPhoneApp}</p>", "text/html; charset=utf-8", ctx.RequestAborted));
        }
        return http;
    }

    async ValueTask ApiAsync(HttpContext ctx, RequestDelegate next)
    {
        var path = ctx.Request.Path ?? "";
        // The certificate itself, for a phone to download and trust: public, it's what the phone is shown
        // anyway. Over plain HTTP too, so a phone can get it before it trusts it.
        if (path == CertificatePath && this.options.Certificate is { } certificate)
        {
            ctx.Response.Headers.Set("Content-Disposition", "attachment; filename=\"Notcho Deck.cer\"");
            ctx.Response.Headers.Set("Cache-Control", "no-store");
            await ctx.Response.WriteBytesAsync(certificate.Export(X509ContentType.Cert), "application/x-x509-ca-cert", ctx.RequestAborted);
            return;
        }

        // With HTTPS on, plain HTTP only redirects to it. Temporary (302/307), so turning HTTPS off again
        // doesn't leave phones remembering a redirect to a port that's gone.
        if (!ctx.Request.IsHttps && this.HttpsPort is { } httpsPort)
        {
            var host = (ctx.Request.Host ?? "").Split(':')[0];
            ctx.Response.StatusCode = String.Equals(ctx.Request.Method, "GET", StringComparison.OrdinalIgnoreCase) ? 302 : 307;
            ctx.Response.Headers.Set("Location", $"https://{host}:{httpsPort}{ctx.Request.RawTarget}");
            ctx.Response.Headers.Set("Cache-Control", "no-store");
            return;
        }

        if (!path.StartsWith("/api/", StringComparison.Ordinal))
        {
            // The phone app's files keep their names from one Notcho to the next (no fingerprints), so a
            // phone must check back every time: with the year-long cache Blazor's files usually get, an
            // update left it running old files against a new boot manifest, and the integrity checks
            // failed. Set as the response starts, over whatever the static files chose; the ETags make
            // each check a cheap 304.
            ctx.Response.OnStarting(() =>
            {
                ctx.Response.Headers.Set("Cache-Control", "no-cache");
                return ValueTask.CompletedTask;
            });
            await next(ctx);
            return;
        }

        ctx.Response.Headers.Set("Cache-Control", "no-store");
        var post = String.Equals(ctx.Request.Method, "POST", StringComparison.OrdinalIgnoreCase);
        var get = String.Equals(ctx.Request.Method, "GET", StringComparison.OrdinalIgnoreCase);

        // A WebSocket can't carry the token in a header: it comes as the socket's first frame instead.
        if (path == InputRoutes.Socket)
        {
            await this.InputAsync(ctx);
            return;
        }
        if (path == GamepadRoutes.Socket)
        {
            await this.GamepadAsync(ctx);
            return;
        }
        if (path == TeleprompterRoutes.Socket)
        {
            await this.TeleprompterAsync(ctx);
            return;
        }

        if (path == DeckRoutes.Pair)
        {
            if (post)
                await this.PairAsync(ctx);
            else
                await SendError(ctx, 405, "Pair with POST.");
            return;
        }

        var device = this.Authenticate(ctx);
        if (device == null)
        {
            await SendError(ctx, 401, L.NotPaired);
            return;
        }

        if (get && path == DeckRoutes.Deck)
            await SendJson(ctx, 200, this.host.Snapshot(), DeckJson.Default.DeckView);
        else if (get && path == DeckRoutes.Events)
            await this.EventsAsync(ctx, device);
        else if (post && Tail(path, DeckRoutes.PressPrefix) is { } keyId)
            await Respond(ctx, await this.host.PressAsync(keyId, device.Id, ctx.RequestAborted));
        else if (post && Tail(path, DeckRoutes.DialPrefix) is { } dialId)
            await this.DialAsync(ctx, dialId, device);
        else if (get && Tail(path, DeckRoutes.ImagePrefix) is { } imageId)
            await this.ImageAsync(ctx, imageId);
        else
            await SendError(ctx, 404, L.NothingHere);
    }

    static string? Tail(string path, string prefix)
        => path.StartsWith(prefix, StringComparison.Ordinal) && path.Length > prefix.Length ? Uri.UnescapeDataString(path[prefix.Length..]) : null;

    // ---------------------------------------------------------------------------------------------
    // Pairing and devices
    // ---------------------------------------------------------------------------------------------

    async Task PairAsync(HttpContext ctx)
    {
        if (!this.AllowPairAttempt(ctx.Connection.RemoteIpAddress))
        {
            await SendError(ctx, 429, L.TooManyTries);
            return;
        }

        var request = await ReadAsync(ctx, DeckJson.Default.PairRequest);
        if (request == null)
        {
            await SendError(ctx, 400, L.SendCodeAndName);
            return;
        }
        if (!this.Pairing.TryUse(request.Code))
        {
            await SendError(ctx, 403, L.WrongCode);
            return;
        }

        var name = String.IsNullOrWhiteSpace(request.DeviceName) ? "Phone" : request.DeviceName.Trim();
        if (name.Length > MaxDeviceName)
            name = name[..MaxDeviceName];

        if (this.options.ApprovePairing is { } approve && !await approve(name, ctx.RequestAborted))
        {
            await SendError(ctx, 403, L.Declined);
            return;
        }

        var token = Base64Url(RandomNumberGenerator.GetBytes(32));
        var now = this.options.Time.GetUtcNow();
        var device = new DeckDevice("d" + Convert.ToHexString(RandomNumberGenerator.GetBytes(5)).ToLowerInvariant(), name, now, now, Hash(token));
        lock (this.gate)
        {
            this.LoadedDevices.Add(device);
            this.store.Save(this.LoadedDevices.ToList());
        }
        this.logger.LogInformation("Paired {Device}", name);
        this.Changed?.Invoke(this, EventArgs.Empty);
        this.Paired?.Invoke(this, device);
        await SendJson(ctx, 200, new PairResponse(token, device.Id, this.options.ComputerName), DeckJson.Default.PairResponse);
    }

    bool AllowPairAttempt(IPAddress? address)
    {
        var key = address ?? IPAddress.None;
        var now = this.options.Time.GetUtcNow();
        lock (this.gate)
        {
            if (!this.pairAttempts.TryGetValue(key, out var attempts))
                this.pairAttempts[key] = attempts = new Queue<DateTimeOffset>();
            while (attempts.Count > 0 && now - attempts.Peek() > TimeSpan.FromMinutes(1))
                attempts.Dequeue();
            if (attempts.Count >= this.options.PairAttemptsPerMinute)
                return false;
            attempts.Enqueue(now);
            // Addresses with no attempt in the last minute are forgotten: otherwise one entry each, forever.
            var quiet = this.pairAttempts.Where(p => p.Value.Count == 0 || now - p.Value.Last() > TimeSpan.FromMinutes(1)).Select(p => p.Key).ToList();
            foreach (var old in quiet)
                this.pairAttempts.Remove(old);
            return true;
        }
    }

    DeckDevice? Authenticate(HttpContext ctx)
    {
        var header = ctx.Request.Headers.GetFirst("Authorization");
        if (header == null || !header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return null;
        return this.AuthenticateToken(header[7..].Trim());
    }

    DeckDevice? AuthenticateToken(string? token)
    {
        if (String.IsNullOrEmpty(token))
            return null;
        var hash = Convert.FromHexString(Hash(token));

        lock (this.gate)
        {
            var index = this.LoadedDevices.FindIndex(d => CryptographicOperations.FixedTimeEquals(Convert.FromHexString(d.TokenHash), hash));
            if (index < 0)
                return null;

            var device = this.LoadedDevices[index];
            var now = this.options.Time.GetUtcNow();
            if (now - device.LastSeen >= LastSeenSaveEvery)
            {
                device = device with { LastSeen = now };
                this.LoadedDevices[index] = device;
                this.store.Save(this.LoadedDevices.ToList());
            }
            return device;
        }
    }

    internal static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    // ---------------------------------------------------------------------------------------------
    // Dials
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// A drag sends many values. One set runs at a time per dial; values arriving meanwhile replace each
    /// other, and the newest is set when the running one finishes, so a burst becomes a few sets.
    /// </summary>
    async Task DialAsync(HttpContext ctx, string dialId, DeckDevice device)
    {
        var request = await ReadAsync(ctx, DeckJson.Default.DialRequest);
        if (request == null || !Double.IsFinite(request.Value))
        {
            await SendError(ctx, 400, L.DialValue);
            return;
        }

        var slot = this.dials.GetOrAdd(dialId, _ => new DialSlot());
        lock (slot)
        {
            slot.Pending = request.Value;
            slot.DeviceId = device.Id;
            if (slot.Running)
            {
                ctx.Response.StatusCode = 204;
                return;
            }
            slot.Running = true;
        }

        PressResult first = PressResult.Ok;
        var isFirst = true;
        while (true)
        {
            double value;
            string deviceId;
            lock (slot)
            {
                if (slot.Pending is not { } pending)
                {
                    slot.Running = false;
                    break;
                }
                value = pending;
                deviceId = slot.DeviceId!;
                slot.Pending = null;
            }

            PressResult result;
            try
            {
                result = await this.host.SetDialAsync(dialId, value, deviceId, CancellationToken.None);
            }
            catch
            {
                // Let the next value through: left running, the dial would take every later one and set none.
                lock (slot)
                    slot.Running = false;
                throw;
            }
            if (isFirst)
                first = result;
            isFirst = false;
        }
        await Respond(ctx, first);
    }

    sealed class DialSlot
    {
        public double? Pending;
        public string? DeviceId;
        public bool Running;
    }

    async Task ImageAsync(HttpContext ctx, string imageId)
    {
        if (this.host.Image(imageId) is { } image)
            await SendJson(ctx, 200, image, DeckJson.Default.ImageResponse);
        else
            await SendError(ctx, 404, L.NoImage);
    }

    // ---------------------------------------------------------------------------------------------
    // Events
    // ---------------------------------------------------------------------------------------------

    sealed record Connection(string DeviceId, Channel<(string Event, string Data)> Channel);

    async Task EventsAsync(HttpContext ctx, DeckDevice device)
    {
        var id = Guid.NewGuid();
        // A slow phone never holds anyone else up: past this many waiting, the oldest are dropped, and a
        // layout event makes the phone fetch the whole deck again anyway.
        var channel = Channel.CreateBounded<(string, string)>(new BoundedChannelOptions(256) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
        this.connections[id] = new Connection(device.Id, channel);
        this.Changed?.Invoke(this, EventArgs.Empty);
        try
        {
            await ctx.SendEventsAsync(async stream =>
            {
                await stream.SendAsync(DeckEvents.Hello, "{}", stream.Aborted);
                await foreach (var (name, data) in channel.Reader.ReadAllAsync(stream.Aborted))
                    await stream.SendAsync(name, data, stream.Aborted);
            }, Heartbeat);
        }
        catch (OperationCanceledException)
        {
            // The phone went away.
        }
        finally
        {
            this.connections.TryRemove(id, out _);
            this.Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    void OnHostChanged(object? sender, DeckHostEvent e)
    {
        var (name, data) = e switch
        {
            { State: { } state } => (DeckEvents.State, JsonSerializer.Serialize(state, DeckJson.Default.StateEvent)),
            { Dial: { } dial } => (DeckEvents.Dial, JsonSerializer.Serialize(dial, DeckJson.Default.DialEvent)),
            _ => (DeckEvents.Layout, "{}")
        };
        foreach (var connection in this.connections.Values)
            connection.Channel.Writer.TryWrite((name, data));
    }

    // ---------------------------------------------------------------------------------------------
    // Mouse and keyboard
    // ---------------------------------------------------------------------------------------------

    static readonly TimeSpan InputAuthTimeout = TimeSpan.FromSeconds(10);
    const int MaxInputFrame = 16 * 1024;

    /// <summary>
    /// One phone's input socket, from the upgrade to the close. The token is the first frame. The socket
    /// stays open while it's refused, saying why, so it goes live the moment the computer allows it.
    /// </summary>
    async Task InputAsync(HttpContext ctx)
    {
        if (this.options.Input is not { } input)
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
            // Frames are tens of bytes: deflate would make them bigger and slow every finger movement.
            EnablePerMessageDeflate = false,
            KeepAliveInterval = TimeSpan.FromSeconds(15),
            MaxMessageLength = MaxInputFrame
        }, aborted);

        var device = await this.ReadInputAuthAsync(socket, aborted);
        if (device == null)
        {
            await CloseQuietly(socket, WebSocketCloseStatus.PolicyViolation, "Not paired.");
            return;
        }

        using var life = CancellationTokenSource.CreateLinkedTokenSource(aborted);
        var connection = new InputConnection(device.Id, life);
        var id = Guid.NewGuid();
        this.inputs[id] = connection;
        this.UpdateInputAccess(connection, input);

        var pump = Task.Run(async () =>
        {
            await foreach (var text in connection.Outbox.Reader.ReadAllAsync(life.Token))
                await socket.SendAsync(text, life.Token);
        }, life.Token);

        try
        {
            while (await socket.ReceiveAsync(life.Token) is { } message)
            {
                var command = message.Type == WebSocketOpcode.Text ? ParseInput(message.Text) : null;
                if (command != null)
                    this.ApplyInput(connection, input, command);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or WebSocketProtocolException or ObjectDisposedException)
        {
            // The phone went away, slept, or was revoked.
        }
        finally
        {
            this.inputs.TryRemove(id, out _);
            this.ReleaseInput(connection, input);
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

    async Task<DeckDevice?> ReadInputAuthAsync(Shiny.Net.HttpServer.WebSockets.WebSocket socket, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(InputAuthTimeout);
        try
        {
            var first = await socket.ReceiveAsync(timeout.Token);
            var frame = first?.Type == WebSocketOpcode.Text ? ReadFrame(first.Text) : null;
            return frame?.T == InputMessages.Auth ? this.AuthenticateToken(frame.Token) : null;
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or WebSocketProtocolException)
        {
            return null;
        }
    }

    static InputFrame? ReadFrame(string text)
    {
        try
        {
            return JsonSerializer.Deserialize(text, InputJson.Default.InputFrame);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    static InputCommand? ParseInput(string text) => ReadFrame(text) is { } frame ? InputParser.Parse(frame) : null;

    void ApplyInput(InputConnection connection, IDeckInput input, InputCommand command)
    {
        lock (connection)
        {
            if (connection.Access != InputAccess.Allowed || !connection.Latch.Track(command))
                return;
        }
        try
        {
            input.Apply(connection.DeviceId, command);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Couldn't apply {Command} from a phone", command.GetType().Name);
        }
    }

    /// <summary>Lets go of whatever the socket held: it's closing, or it was just refused.</summary>
    void ReleaseInput(InputConnection connection, IDeckInput input)
    {
        IReadOnlyList<InputCommand> ups;
        lock (connection)
            ups = connection.Latch.Release();
        foreach (var up in ups)
        {
            try
            {
                input.Apply(connection.DeviceId, up);
            }
            catch (Exception ex)
            {
                this.logger.LogWarning(ex, "Couldn't let go of a button a phone held");
            }
        }
    }

    void OnInputAccessChanged(object? sender, EventArgs e)
    {
        if (this.options.Input is not { } input)
            return;
        foreach (var connection in this.inputs.Values)
            this.UpdateInputAccess(connection, input);
    }

    /// <summary>Tells the phone where it stands, when that's changed (and the first time).</summary>
    void UpdateInputAccess(InputConnection connection, IDeckInput input)
    {
        var access = input.Access(connection.DeviceId);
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
            this.ReleaseInput(connection, input);

        var frame = access == InputAccess.Allowed
            ? new InputFrame(InputMessages.Ready, Os: input.System)
            : new InputFrame(InputMessages.Denied, Os: input.System, Why: InputParser.Denial(access), Message: input.Explain(access));
        connection.Outbox.Writer.TryWrite(JsonSerializer.Serialize(frame, InputJson.Default.InputFrame));
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    static async Task CloseQuietly(Shiny.Net.HttpServer.WebSockets.WebSocket socket, WebSocketCloseStatus status, string reason)
    {
        try
        {
            await socket.CloseAsync(status, reason, CancellationToken.None);
        }
        catch (Exception)
        {
            // Already gone.
        }
    }

    sealed class InputConnection(string deviceId, CancellationTokenSource life)
    {
        public string DeviceId { get; } = deviceId;

        public Channel<string> Outbox { get; } = Channel.CreateBounded<string>(new BoundedChannelOptions(16) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });

        public InputLatch Latch { get; } = new();

        /// <summary>Under the connection's lock.</summary>
        public InputAccess Access { get; set; } = InputAccess.Off;

        /// <summary>Whether the phone has been told where it stands yet. Under the connection's lock.</summary>
        public bool Told { get; set; }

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

    // ---------------------------------------------------------------------------------------------
    // Responses
    // ---------------------------------------------------------------------------------------------

    static async Task<T?> ReadAsync<T>(HttpContext ctx, JsonTypeInfo<T> type) where T : class
    {
        try
        {
            return await ctx.Request.ReadJsonAsync(type, ctx.RequestAborted);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    static async Task SendJson<T>(HttpContext ctx, int status, T value, JsonTypeInfo<T> type)
    {
        ctx.Response.StatusCode = status;
        await ctx.Response.WriteTextAsync(JsonSerializer.Serialize(value, type), "application/json; charset=utf-8", ctx.RequestAborted);
    }

    static Task SendError(HttpContext ctx, int status, string message) => SendJson(ctx, status, new ErrorResponse(message), DeckJson.Default.ErrorResponse);

    static Task Respond(HttpContext ctx, PressResult result)
    {
        switch (result.Status)
        {
            case PressStatus.Ok:
                ctx.Response.StatusCode = 204;
                return Task.CompletedTask;
            case PressStatus.NotFound:
                return SendError(ctx, 404, result.Message ?? L.NoSuchKey);
            case PressStatus.Disabled:
                return SendError(ctx, 409, result.Message ?? L.KeyOff);
            default:
                return SendError(ctx, 500, result.Message ?? L.DidntWork);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await this.StopAsync();
        this.Pairing.Dispose();
        this.lifecycle.Dispose();
    }
}

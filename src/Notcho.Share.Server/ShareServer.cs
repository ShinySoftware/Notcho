using System.Collections.Concurrent;
using System.ComponentModel;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Shiny.Net.HttpServer;
using Shiny.Net.HttpServer.Files;
using Shiny.Net.HttpServer.Localization;
using Shiny.Net.HttpServer.Security;
using Shiny.Net.HttpServer.Ssh;
using Shiny.Net.HttpServer.Tus;

namespace Notcho.Share.Server;

public sealed class ShareServerOptions
{
    public const int DefaultPort = 47900;

    /// <summary>Plain HTTP's port; HTTPS is on the next one up. Taken, the system picks both.</summary>
    public int Port { get; set; } = DefaultPort;

    /// <summary>Every interface: the share is for other computers and phones.</summary>
    public IPAddress Address { get; set; } = IPAddress.Any;

    /// <summary>The folder shared. Read on every request, so it can change while the share is up.</summary>
    public string Folder { get; set; } = "";

    /// <summary>Uploading, making folders and deleting are allowed. Read on every request. Never while a set of files or the photo library is shared.</summary>
    public bool AllowWrite { get; set; }

    /// <summary>
    /// A set of files shared in place of the folder, or null to share the folder. Read on every request, so the share
    /// can move between the two while it's up. While it's set, nothing in the folder can be reached and nothing can be
    /// written: the page lists the set, downloads each file by its id, and all of them as one zip.
    /// </summary>
    public ShareFileSet? Files { get; set; }

    /// <summary>
    /// The photo library shared in place of the folder and the set, or null. Read on every request; while it's set it's
    /// all that can be reached, and nothing can be written, whatever <see cref="AllowWrite"/> says.
    /// </summary>
    public SharePhotos? Photos { get; set; }

    /// <summary>Where unfinished uploads are kept until they're whole and moved into the folder. Not inside it.</summary>
    public string UploadsDirectory { get; set; } = Path.Combine(Path.GetTempPath(), "Notcho Share Uploads");

    /// <summary>Serves the local network over HTTPS with this certificate (plain HTTP then only redirects); HTTP alone when null.</summary>
    public X509Certificate2? Certificate { get; set; }

    public TimeProvider Time { get; set; } = TimeProvider.System;

    public ILogger Logger { get; set; } = NullLogger.Instance;

    public ILoggerFactory? LoggerFactory { get; set; }
}

public enum ShareServerStatus
{
    Stopped,
    Starting,
    Running,
    Failed
}

/// <summary>
/// A folder shared from this computer. Shiny.Net.HttpServer serves a page of its own - an entry page that
/// asks for the access code when one is set, then the folder: browse, download (ranged, so a browser
/// resumes a dropped download) and, when writing is allowed, upload over tus (so the page resumes a dropped
/// upload), make folders and delete. A tunnel gives it a public HTTPS address. What happens is kept in
/// <see cref="Activity"/> for the notch. In place of the folder it can share a set of files
/// (<see cref="ShareServerOptions.Files"/>) or the photo library (<see cref="ShareServerOptions.Photos"/>).
/// </summary>
/// <remarks>
/// <para>
/// No Basic auth: the access code is typed into the page once, and the session is an HttpOnly, Secure,
/// SameSite=Strict cookie holding a random token that's only ever compared, never decoded. Codes are tried
/// at most a few times a minute from one address, and a few dozen times a minute in all. Changing or
/// turning off the code signs everyone out.
/// </para>
/// <para>
/// Anything that changes the folder needs the <c>X-Notcho-Share</c> header as well as the cookie: a page on
/// another site can make a browser send the cookie, but can't add a header without asking first (CORS),
/// and this server never says yes.
/// </para>
/// <para>
/// The photo library is a third case beside the folder and the set, rather than one source the routes all go through:
/// the three differ in what the routes do (a folder is written to, a set is reached by ids and zipped, the library by
/// names it gave out and read through thumbnails), so an abstraction over them would be as wide as the routes themselves.
/// The library takes the folder's shape for the page (albums as folders, photos as files, <c>/_/api/list</c> and
/// <c>/_/dl</c> by path), so the page, the viewer and its <c>#/f/</c> addresses need nothing of their own for it; it adds
/// only <c>/_/thumb</c>. Each case is decided once per request: the library first, then the set, then the folder.
/// </para>
/// </remarks>
public sealed class ShareServer : IAsyncDisposable
{
    public const string RequestHeader = "X-Notcho-Share";
    const string SessionCookie = "notcho_share";
    const string TusPath = "/_/tus";
    const int CodeTriesPerMinute = 5;
    const int CodeTriesPerMinuteInAll = 30;
    const long LargeDownload = 1024 * 1024;
    const long MaxUpload = 1024L * 1024 * 1024 * 1024;
    /// <summary>
    /// What a visitor reads in their own language (from the request's Accept-Language, see <see cref="Build"/>),
    /// and the status the computer shows in its own. Read when used, so one copy serves both.
    /// </summary>
    static readonly ShareServerLocalized L = new(Strings.For<ShareServer>());
    static readonly TimeSpan SessionIdle = TimeSpan.FromHours(12);

    const string ContentSecurityPolicy =
        "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; " +
        "font-src 'self'; base-uri 'none'; frame-ancestors 'none'; form-action 'self'";

    readonly ShareServerOptions options;
    readonly ILogger logger;
    readonly SemaphoreSlim lifecycle = new(1, 1);
    readonly Lock gate = new();
    readonly ConcurrentDictionary<string, DateTimeOffset> sessions = new();
    readonly Dictionary<string, Queue<DateTimeOffset>> codeTries = new();
    readonly Queue<DateTimeOffset> allCodeTries = new();
    readonly ShareThumbnails thumbnails = new();
    HttpServer? server;
    QuickTunnel? tunnel;
    TrackingTusStore? store;
    ITimer? sampler;
    byte[]? code;

    public ShareServer(ShareServerOptions options)
    {
        this.options = options;
        this.logger = options.Logger;
        this.Activity = new ShareActivity(options.Time);
    }

    /// <summary>The status, the addresses or the tunnel changed. Raised on any thread.</summary>
    public event EventHandler? Changed;

    public ShareActivity Activity { get; }

    public ShareServerStatus Status { get; private set; } = ShareServerStatus.Stopped;

    /// <summary>Why it couldn't start, or stopped on its own.</summary>
    public string? Error { get; private set; }

    /// <summary>The port the local network uses: HTTPS's while there's a certificate.</summary>
    public int? Port { get; private set; }

    public bool IsHttps { get; private set; }

    /// <summary>The public address, while the tunnel has one. A free tunnel's address changes when it reconnects.</summary>
    public string? PublicUrl => this.tunnel?.PublicUrl;

    public QuickTunnelState TunnelState => this.tunnel?.State ?? QuickTunnelState.Stopped;

    public string? TunnelError => this.tunnel?.LastError;

    public bool HasCode
    {
        get
        {
            lock (this.gate)
                return this.code != null;
        }
    }

    /// <summary>The access code people must type, or null for none. A new one (or none) signs everyone out.</summary>
    public void SetAccessCode(string? accessCode)
    {
        var normalized = Normalize(accessCode);
        lock (this.gate)
            this.code = normalized.Length == 0 ? null : Encoding.UTF8.GetBytes(normalized);
        this.sessions.Clear();
    }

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

            this.SetStatus(ShareServerStatus.Starting, null);
            this.Activity.Clear();
            this.sessions.Clear();
            Directory.CreateDirectory(this.options.UploadsDirectory);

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
                    this.logger.LogWarning(ex, "The share couldn't listen on port {Port}", port);
                    await attempt.DisposeAsync();
                }
            }

            if (started == null)
            {
                this.SetStatus(ShareServerStatus.Failed, L.CouldntStartFormat(failure?.Message ?? L.NoPortFree));
                return;
            }

            this.server = started;
            var https = ReadPort(started.ListenUrls, "https");
            this.IsHttps = https != null;
            this.Port = https ?? ReadPort(started.ListenUrls, "http");
            started.StateTransitioned += this.OnServerState;
            this.sampler = this.options.Time.CreateTimer(_ => this.Activity.Sample(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
            this.SetStatus(ShareServerStatus.Running, null);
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
            await this.StopTunnelCoreAsync();
            this.sampler?.Dispose();
            this.sampler = null;
            var running = this.server;
            this.server = null;
            this.store = null;
            this.Port = null;
            this.IsHttps = false;
            this.sessions.Clear();
            if (running != null)
            {
                running.StateTransitioned -= this.OnServerState;
                await running.StopAsync();
                await running.DisposeAsync();
            }
            this.SetStatus(ShareServerStatus.Stopped, null);
        }
        finally
        {
            this.lifecycle.Release();
        }
    }

    /// <summary>Opens the public address. Null when the tunnel came up without one; <see cref="TunnelError"/> says why.</summary>
    public async Task<string?> StartTunnelAsync(CancellationToken cancellationToken = default)
    {
        await this.lifecycle.WaitAsync(cancellationToken);
        QuickTunnel tunnel;
        try
        {
            if (this.server is not { } running)
                return null;
            if (this.tunnel != null)
                return this.tunnel.PublicUrl;
            tunnel = QuickTunnel.For(running, QuickTunnelHost.Pinggy, null!, null!, this.options.LoggerFactory!);
            tunnel.PropertyChanged += this.OnTunnelChanged;
            this.tunnel = tunnel;
        }
        finally
        {
            this.lifecycle.Release();
        }

        this.Changed?.Invoke(this, EventArgs.Empty);
        try
        {
            return await tunnel.StartAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            this.logger.LogError(ex, "The share's tunnel couldn't open");
            return null;
        }
        finally
        {
            this.Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public async Task StopTunnelAsync()
    {
        await this.lifecycle.WaitAsync();
        try
        {
            await this.StopTunnelCoreAsync();
        }
        finally
        {
            this.lifecycle.Release();
        }
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    async Task StopTunnelCoreAsync()
    {
        var open = this.tunnel;
        this.tunnel = null;
        if (open == null)
            return;
        open.PropertyChanged -= this.OnTunnelChanged;
        try
        {
            await open.StopAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "The share's tunnel didn't close cleanly");
        }
        await open.DisposeAsync();
    }

    void OnTunnelChanged(object? sender, PropertyChangedEventArgs e) => this.Changed?.Invoke(this, EventArgs.Empty);

    void OnServerState(object? sender, HttpServerStateChange change)
    {
        // A rebind (the network changed) is the stop half of a start; only a real stop is news.
        if (change.State != HttpServerState.Stopped || change.Reason is HttpServerStateReason.Requested or HttpServerStateReason.Restarting or HttpServerStateReason.NetworkChanged)
            return;
        this.logger.LogError(change.Exception, "The share stopped on its own: {Reason}", change.Reason);
        this.SetStatus(ShareServerStatus.Failed, L.StoppedFormat(change.Exception?.Message ?? change.Reason.ToString()));
    }

    void SetStatus(ShareServerStatus status, string? error)
    {
        this.Status = status;
        this.Error = error;
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public async ValueTask DisposeAsync() => await this.StopAsync();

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
            RebindOnNetworkChange = true
        };
        if (this.options.Certificate is { } certificate)
        {
            // Plain HTTP stays on the port asked for and only sends browsers to HTTPS on the next one.
            settings.Listen(this.options.Address, port);
            settings.Listen(this.options.Address, port == 0 ? 0 : port + 1).Https = new HttpsOptions { Certificate = certificate };
        }
        else
        {
            settings.Address = this.options.Address;
            settings.Port = port;
        }
        var http = new HttpServer(settings);

        http.UseHostFiltering(o => o.AllowedHosts.Add("*.local"));
        http.UseSecurityHeaders(o =>
        {
            o.ContentSecurityPolicy = ContentSecurityPolicy;
            o.FrameOptions = "DENY";
            o.ReferrerPolicy = "no-referrer";
        });
        // The visitor's language for the pages and what they're told (French, Spanish, else English), for the
        // length of each request. Only the UI culture: numbers and dates stay formatted as this computer's.
        http.UseRequestLocalization(o =>
        {
            o.AddSupportedUICultures("en", "fr", "es");
            o.DefaultRequestCulture = new RequestCulture(CultureInfo.CurrentCulture, CultureInfo.GetCultureInfo("en"));
        });
        http.Use((Func<HttpContext, RequestDelegate, ValueTask>)this.GateAsync);

        var disk = new DiskTusStore(this.options.UploadsDirectory);
        this.store = new TrackingTusStore(disk, this.Activity);
        http.MapTus(TusPath, o =>
        {
            o.Store = this.store;
            o.MaxSize = MaxUpload;
            o.Expiration = TimeSpan.FromDays(2);
            o.AllowTermination = true;
            o.AllowConcatenation = false;
            o.AllowDeferredLength = false;
            // Tied to the session that started it, when there's a code: another visitor can't take it over.
            o.OwnerSelector = ctx => ctx.Items.TryGetValue(SessionCookie, out var session) ? session as string : null;
            o.OnBeforeCreateAsync = this.OnUploadCreating;
            o.OnUploadCompleteAsync = this.OnUploadCompleteAsync;
        });
        return http;
    }

    /// <summary>
    /// In front of everything: HTTPS, the page's own files, the access code, then the folder. tus requests are
    /// let through to the tus mount once they've passed the same checks.
    /// </summary>
    async ValueTask GateAsync(HttpContext ctx, RequestDelegate next)
    {
        var path = ctx.Request.Path ?? "/";
        var method = ctx.Request.Method;
        var client = ShareActivity.ClientName(ctx.Connection.RemoteIpAddress, ctx.Connection.IsTunneled, ctx.Connection.IsTunneled ? ctx.GetClientIpAddress(true)?.ToString() : null);

        // The local network is sent to HTTPS. The tunnel is HTTPS at its far end, and loopback never leaves the computer.
        var local = ctx.Connection.RemoteIpAddress is { } remote && IPAddress.IsLoopback(remote);
        if (!ctx.Request.IsHttps && !ctx.Connection.IsTunneled && !local && this.IsHttps && this.Port is { } httpsPort)
        {
            var host = (ctx.Request.Host ?? "").Split(':')[0];
            ctx.Response.StatusCode = HttpMethods.IsGet(method) ? 302 : 307;
            ctx.Response.Headers.Set("Location", $"https://{host}:{httpsPort}{ctx.Request.RawTarget}");
            ctx.Response.Headers.Set("Cache-Control", "no-store");
            return;
        }

        // The page's own files hold nothing of the folder's, so they're served to anyone.
        if (HttpMethods.IsGet(method) && ShareWeb.Find(path) is { } asset)
        {
            ctx.Response.Headers.Set("Cache-Control", "no-cache");
            await ctx.Response.WriteBytesAsync(asset.Bytes, asset.ContentType, ctx.RequestAborted);
            return;
        }

        // Every change needs the page's own header, which a page on another site can't add.
        var changes = !HttpMethods.IsGet(method) && !HttpMethods.IsHead(method) && !HttpMethods.IsOptions(method);
        if (changes && String.IsNullOrEmpty(ctx.Request.Headers.GetFirst(RequestHeader)))
        {
            this.Activity.Log(client, ShareRequestKind.Refused, "Missing the page's header", 403);
            await WriteErrorAsync(ctx, 403, L.NotFromPage);
            return;
        }

        if (path == "/_/enter" && HttpMethods.IsPost(method))
        {
            await this.EnterAsync(ctx, client);
            return;
        }

        if (!this.IsSignedIn(ctx))
        {
            await this.RefuseAsync(ctx, path, client);
            return;
        }

        // The media viewer: its page and its WebAssembly, only once signed in, and only read.
        if (ShareViewer.Owns(path) && (HttpMethods.IsGet(method) || HttpMethods.IsHead(method)))
        {
            await this.ViewerAsync(ctx, path, client);
            return;
        }

        switch (path)
        {
            case "/":
            case "/index.html":
                this.Activity.Log(client, ShareRequestKind.Opened, "", 200);
                await ctx.Response.WriteBytesAsync(SharePage.Render(ShareWeb.Page, this.Set != null, this.options.Photos != null), ShareWeb.Page.ContentType, ctx.RequestAborted);
                return;

            case "/_/leave" when HttpMethods.IsPost(method):
                this.SignOut(ctx);
                ctx.Response.StatusCode = 204;
                return;

            case "/_/api/list" when HttpMethods.IsGet(method):
                if (this.options.Photos is { } library)
                    await this.ListPhotosAsync(ctx, client, library);
                else if (this.Set is { } listed)
                    await this.ListSetAsync(ctx, client, listed);
                else
                    await this.ListAsync(ctx, client);
                return;

            case "/_/dl" when HttpMethods.IsGet(method) || HttpMethods.IsHead(method):
                if (this.options.Photos is { } photos)
                    await this.DownloadPhotoAsync(ctx, client, photos);
                else
                    await this.DownloadAsync(ctx, client);
                return;

            case "/_/thumb" when HttpMethods.IsGet(method) || HttpMethods.IsHead(method):
                await this.ThumbnailAsync(ctx);
                return;

            case "/_/get" when HttpMethods.IsGet(method) || HttpMethods.IsHead(method):
                await this.GetFromSetAsync(ctx, client);
                return;

            case "/_/zip" when HttpMethods.IsGet(method) || HttpMethods.IsHead(method):
                await this.ZipSetAsync(ctx, client);
                return;

            case "/_/api/folder" when HttpMethods.IsPost(method):
                await this.MakeFolderAsync(ctx, client);
                return;

            case "/_/api/delete" when HttpMethods.IsPost(method):
                await this.DeleteAsync(ctx, client);
                return;
        }

        if (path.StartsWith(TusPath, StringComparison.Ordinal))
        {
            if (changes && !this.CanWrite)
            {
                this.Activity.Log(client, ShareRequestKind.Refused, "Upload to a read-only share", 403);
                await WriteErrorAsync(ctx, 403, L.ReadOnly);
                return;
            }
            // The store isn't told who's sending: noted here, by upload id, for the notch.
            var id = path.Length > TusPath.Length + 1 ? path[(TusPath.Length + 1)..] : null;
            if (id != null && this.store is { } tracking)
                tracking.NoteClient(id, client);
            if (HttpMethods.IsPost(method))
                ctx.Items["client"] = client;
            await next(ctx);
            return;
        }

        await WriteErrorAsync(ctx, 404, L.NotFound);
    }

    // ---------------------------------------------------------------------------------------------
    // The access code
    // ---------------------------------------------------------------------------------------------

    bool IsSignedIn(HttpContext ctx)
    {
        if (!this.HasCode)
            return true;
        if (!ctx.Request.Cookies.TryGetValue(SessionCookie, out var token) || String.IsNullOrEmpty(token))
            return false;
        var now = this.options.Time.GetUtcNow();
        if (!this.sessions.TryGetValue(token, out var seen) || now - seen > SessionIdle)
        {
            this.ForgetIdleSessions(now);
            return false;
        }
        this.sessions[token] = now;
        ctx.Items[SessionCookie] = token;
        return true;
    }

    /// <summary>Sessions idle past <see cref="SessionIdle"/> are dropped: they're never used again, only kept.</summary>
    void ForgetIdleSessions(DateTimeOffset now)
    {
        foreach (var idle in this.sessions.Where(s => now - s.Value > SessionIdle).Select(s => s.Key).ToList())
            this.sessions.TryRemove(idle, out _);
    }

    async Task RefuseAsync(HttpContext ctx, string path, string client)
    {
        // The page and anything else a browser navigates to get the entry page; the page's calls get a 401 to act on.
        // The viewer's page is one too: a link to a picture, opened before signing in, asks for the code and then shows it.
        var navigation = HttpMethods.IsGet(ctx.Request.Method)
            && (!path.StartsWith("/_/", StringComparison.Ordinal) || path == ShareViewer.Prefix || ShareViewer.IsPage(path));
        if (navigation)
        {
            ctx.Response.Headers.Set("Cache-Control", "no-store");
            await ctx.Response.WriteBytesAsync(SharePage.Render(ShareWeb.Entry, this.Set != null, this.options.Photos != null), ShareWeb.Entry.ContentType, ctx.RequestAborted);
            return;
        }
        if (!HttpMethods.IsOptions(ctx.Request.Method))
            this.Activity.Log(client, ShareRequestKind.Refused, "Not signed in", 401);
        await WriteErrorAsync(ctx, 401, L.EnterCodeFirst);
    }

    async Task EnterAsync(HttpContext ctx, string client)
    {
        if (!this.HasCode)
        {
            ctx.Response.StatusCode = 204;
            return;
        }

        // A visitor through the tunnel is named by the address the tunnel saw (its forwarded header), so one
        // visitor's wrong tries don't lock out the others.
        var key = client;
        if (!this.MayTryCode(key))
        {
            this.Activity.Log(client, ShareRequestKind.Refused, "Too many code attempts", 429);
            ctx.Response.Headers.Set("Retry-After", "60");
            await WriteErrorAsync(ctx, 429, L.TooManyTries);
            return;
        }

        var request = await ReadJsonAsync(ctx, ShareJson.Default.ShareEnterRequest);
        var typed = Encoding.UTF8.GetBytes(Normalize(request?.Code));
        byte[]? expected;
        lock (this.gate)
            expected = this.code;
        if (expected == null || !CryptographicOperations.FixedTimeEquals(typed, expected))
        {
            this.Activity.Log(client, ShareRequestKind.WrongCode, "", 401);
            await WriteErrorAsync(ctx, 401, L.WrongCode);
            return;
        }

        var token = Base64Url(RandomNumberGenerator.GetBytes(32));
        var signedIn = this.options.Time.GetUtcNow();
        this.ForgetIdleSessions(signedIn);
        this.sessions[token] = signedIn;
        ctx.Response.Cookies.Append(SessionCookie, token, new CookieOptions
        {
            HttpOnly = true,
            // Over plain HTTP on loopback a Secure cookie wouldn't come back; everywhere else the browser sees HTTPS.
            Secure = ctx.Request.IsHttps || ctx.Connection.IsTunneled,
            SameSite = SameSiteMode.Strict,
            Path = "/"
        });
        this.Activity.Log(client, ShareRequestKind.Entered, "", 204);
        ctx.Response.StatusCode = 204;
    }

    void SignOut(HttpContext ctx)
    {
        if (ctx.Request.Cookies.TryGetValue(SessionCookie, out var token) && token != null)
            this.sessions.TryRemove(token, out _);
        ctx.Response.Cookies.Delete(SessionCookie, new CookieOptions { Path = "/" });
    }

    /// <summary>A few tries a minute from one address, a few dozen in all (the tunnel's visitors all share one address).</summary>
    bool MayTryCode(string key)
    {
        var now = this.options.Time.GetUtcNow();
        var minuteAgo = now.AddMinutes(-1);
        lock (this.gate)
        {
            if (!this.codeTries.TryGetValue(key, out var tries))
            {
                tries = new Queue<DateTimeOffset>();
                this.codeTries[key] = tries;
            }
            while (tries.Count > 0 && tries.Peek() < minuteAgo)
                tries.Dequeue();
            while (this.allCodeTries.Count > 0 && this.allCodeTries.Peek() < minuteAgo)
                this.allCodeTries.Dequeue();
            if (tries.Count >= CodeTriesPerMinute || this.allCodeTries.Count >= CodeTriesPerMinuteInAll)
                return false;
            tries.Enqueue(now);
            this.allCodeTries.Enqueue(now);
            // Addresses with no tries in the last minute are forgotten: otherwise one entry each, forever.
            var quiet = this.codeTries.Where(t => t.Value.Count == 0 || t.Value.Last() < minuteAgo).Select(t => t.Key).ToList();
            foreach (var old in quiet)
                this.codeTries.Remove(old);
            return true;
        }
    }

    /// <summary>Codes are compared without dashes, spaces or case, so "k7qm 3xpa" is "K7QM-3XPA".</summary>
    static string Normalize(string? value)
        => new string((value ?? "").Where(Char.IsLetterOrDigit).Select(Char.ToUpperInvariant).ToArray());

    static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    // ---------------------------------------------------------------------------------------------
    // The folder
    // ---------------------------------------------------------------------------------------------

    string Root => this.options.Folder;

    /// <summary>Uploading, making folders and deleting: only in a folder shared read and write, never in a set of files or the photo library.</summary>
    bool CanWrite => this.options.AllowWrite && this.options.Files == null && this.options.Photos == null;

    /// <summary>The set of files, while it's what's shared: never while the photo library is.</summary>
    ShareFileSet? Set => this.options.Photos == null ? this.options.Files : null;

    async Task ListAsync(HttpContext ctx, string client)
    {
        var relative = ctx.Request.Query["path"].ToString();
        var full = SharePaths.Resolve(this.Root, relative);
        if (full == null || !Directory.Exists(full))
        {
            this.Activity.Log(client, ShareRequestKind.Refused, relative, 404);
            await WriteErrorAsync(ctx, 404, L.NoFolder);
            return;
        }

        var timer = System.Diagnostics.Stopwatch.StartNew();
        var top = Path.GetFullPath(this.Root);
        var entries = new DirectoryInfo(full).EnumerateFileSystemInfos()
            .Where(i => SharePaths.IsListable(top, i))
            .Select(i => i is FileInfo f
                ? new ShareEntry(f.Name, false, f.Length, f.LastWriteTimeUtc, Kind: ShareMedia.KindOf(f.Name), Thumbnail: ShareThumbnails.CanMake(f.Name))
                : new ShareEntry(i.Name, true, 0, i.LastWriteTimeUtc))
            .OrderByDescending(e => e.IsFolder)
            .ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        var shown = SharePaths.Relative(this.Root, full);
        this.Activity.Log(client, ShareRequestKind.Browsed, "/" + shown, 200);
        var listing = new ShareListing(shown, Path.GetFileName(Path.GetFullPath(this.Root).TrimEnd(Path.DirectorySeparatorChar)), this.CanWrite, this.HasCode, entries, CanView: ShareViewer.IsAvailable);
        ctx.Response.Headers.Set("Cache-Control", "no-store");
        // How long the folder took to read here, for the browser's network tools: a slow listing is either this, or the way there.
        var took = timer.Elapsed;
        ctx.Response.Headers.Set("Server-Timing", $"list;dur={took.TotalMilliseconds.ToString("0", System.Globalization.CultureInfo.InvariantCulture)};desc=\"{entries.Count} entries\"");
        if (took > TimeSpan.FromSeconds(2))
            this.logger.LogWarning("Listing {Folder} ({Count} entries) took {Seconds:0.0}s", "/" + shown, entries.Count, took.TotalSeconds);
        await WriteJsonAsync(ctx, 200, listing, ShareJson.Default.ShareListing);
    }

    async Task DownloadAsync(HttpContext ctx, string client)
    {
        var relative = ctx.Request.Query["path"].ToString();
        // While a set of files is shared, nothing in the folder can be reached.
        var full = this.Set == null ? SharePaths.Resolve(this.Root, relative) : null;
        var file = full == null ? null : new FileInfo(full);
        if (file == null || !file.Exists || SharePaths.IsHidden(file))
        {
            this.Activity.Log(client, ShareRequestKind.Refused, relative, 404);
            await WriteErrorAsync(ctx, 404, L.NoFile);
            return;
        }

        await this.SendFileAsync(ctx, client, file, SharePaths.Relative(this.Root, file.FullName), IsPreview(ctx, file.Name));
    }

    /// <summary>
    /// The page's grid reading a video for its first frame (<c>preview=1</c>), which the browser fetches a piece of
    /// for every tile it shows: kept out of the activity, as thumbnails are, or a screenful of tiles would bury
    /// everything else and fill the notch with downloads. Only ever a video: anything else asked for so is a download.
    /// </summary>
    static bool IsPreview(HttpContext ctx, string name)
        => ctx.Request.Query["preview"].ToString() == "1" && ShareMedia.KindOf(name) == ShareMedia.Video;

    /// <summary>
    /// One file, ranged so a browser can resume it, with its progress on the notch when it's big. <paramref name="shown"/>
    /// is how the activity names it.
    /// </summary>
    Task SendFileAsync(HttpContext ctx, string client, FileInfo file, string shown, bool quiet = false)
    {
        var path = file.FullName;
        return this.SendAsync(
            ctx,
            client,
            () => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan),
            file.Length,
            ContentTypes.For(file.Name),
            file.Name,
            $"\"{file.Length:x}-{file.LastWriteTimeUtc.Ticks:x}\"",
            file.LastWriteTimeUtc,
            shown,
            quiet);
    }

    /// <summary>
    /// What <paramref name="open"/> opens, sent as <paramref name="name"/>: ranged, so a browser can resume it, with its
    /// progress on the notch when it's big. <paramref name="shown"/> is how the activity names it; a
    /// <paramref name="quiet"/> one (a video's first frame for the grid) isn't in it at all.
    /// </summary>
    async Task SendAsync(HttpContext ctx, string client, Func<Stream> open, long length, string contentType, string name, string etag, DateTimeOffset modified, string shown, bool quiet = false)
    {
        var start = RangeStart(ctx.Request.Headers.GetFirst("Range"), length);
        var unrecorded = HttpMethods.IsHead(ctx.Request.Method) || quiet;
        if (!unrecorded)
            this.Activity.Log(client, ShareRequestKind.Downloaded, start > 0 ? $"{shown} (resumed)" : shown, 200);

        // Big files show on the notch with their progress; small ones are only in the list of requests.
        var transfer = !unrecorded && length >= LargeDownload
            ? this.Activity.Begin(Guid.NewGuid().ToString("N"), ShareTransferDirection.Download, shown, client, length, start)
            : null;
        var result = FileDownloadResult.FromOpener(
            _ =>
            {
                var opened = open();
                return ValueTask.FromResult(transfer == null ? opened : new CountingStream(opened, bytes => transfer.Add(bytes, this.Activity.Now)));
            },
            length,
            contentType,
            name,
            etag,
            modified);

        try
        {
            await result.ExecuteAsync(ctx);
            if (transfer != null)
                this.Activity.Finish(transfer, transfer.Transferred >= length ? ShareTransferState.Done : ShareTransferState.Interrupted);
        }
        catch (Exception ex) when (transfer != null && ex is IOException or OperationCanceledException)
        {
            this.Activity.Finish(transfer, ShareTransferState.Interrupted);
        }
        catch (Exception) when (transfer != null)
        {
            // Anything else: not left "active" on the notch for ever.
            this.Activity.Finish(transfer, ShareTransferState.Failed);
            throw;
        }
    }

    // ---------------------------------------------------------------------------------------------
    // The media viewer
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// The viewer's page (with the visitor's strings, as the folder page has them) or one of its files. Its own
    /// policy, which lets WebAssembly start; everything it shows it reads through the routes above.
    /// </summary>
    async Task ViewerAsync(HttpContext ctx, string path, string client)
    {
        ctx.Response.Headers.Set("Content-Security-Policy", ShareViewer.ContentSecurityPolicy);
        if (path == ShareViewer.Prefix)
        {
            // Its files are found from its base, /_/view/, so the page is only ever there.
            ctx.Response.StatusCode = 302;
            ctx.Response.Headers.Set("Location", ShareViewer.Prefix + "/");
            ctx.Response.Headers.Set("Cache-Control", "no-store");
            return;
        }
        if (ShareViewer.IsPage(path))
        {
            if (!ShareViewer.IsAvailable)
            {
                await WriteErrorAsync(ctx, 404, L.NotFound);
                return;
            }
            if (HttpMethods.IsGet(ctx.Request.Method))
                this.Activity.Log(client, ShareRequestKind.Opened, ShareViewer.Prefix + "/", 200);
            ctx.Response.Headers.Set("Cache-Control", "no-cache");
            await ctx.Response.WriteBytesAsync(SharePage.Render(ShareViewer.Page, this.Set != null, this.options.Photos != null), ShareViewer.Page.ContentType, ctx.RequestAborted);
            return;
        }
        await ShareViewer.ServeFileAsync(ctx, notFound => WriteErrorAsync(notFound, 404, L.NotFound));
    }

    // ---------------------------------------------------------------------------------------------
    // A set of files
    // ---------------------------------------------------------------------------------------------

    async Task ListSetAsync(HttpContext ctx, string client, ShareFileSet set)
    {
        var entries = set.List();
        this.Activity.Log(client, ShareRequestKind.Browsed, "/", 200);
        var listing = new ShareListing("", L.SharedFiles, false, this.HasCode, entries, IsSet: true, CanView: ShareViewer.IsAvailable);
        ctx.Response.Headers.Set("Cache-Control", "no-store");
        await WriteJsonAsync(ctx, 200, listing, ShareJson.Default.ShareListing);
    }

    /// <summary>
    /// A file in the set, by the id the listing gave it; a folder in it, as a zip of what's in it. An id that isn't in
    /// the set, or whose file has gone, is a plain 404: there's no path to try, so nothing else can be reached.
    /// </summary>
    async Task GetFromSetAsync(HttpContext ctx, string client)
    {
        var id = ctx.Request.Query["id"].ToString();
        var item = this.Set?.Find(id);
        if (item == null)
        {
            this.Activity.Log(client, ShareRequestKind.Refused, "Not in the shared files", 404);
            await WriteErrorAsync(ctx, 404, L.NoFile);
            return;
        }
        if (item.IsFolder)
            await this.ZipAsync(ctx, client, [item], item.Name + ".zip");
        else
            await this.SendFileAsync(ctx, client, new FileInfo(item.Path), item.Name, IsPreview(ctx, item.Name));
    }

    /// <summary>Every file in the set as one zip, streamed as it's written.</summary>
    async Task ZipSetAsync(HttpContext ctx, string client)
    {
        var present = this.Set?.Present() ?? [];
        if (present.Count == 0)
        {
            this.Activity.Log(client, ShareRequestKind.Refused, "No shared files to zip", 404);
            await WriteErrorAsync(ctx, 404, L.NoFile);
            return;
        }
        await this.ZipAsync(ctx, client, present, L.SharedFiles + ".zip");
    }

    /// <summary>
    /// A zip of <paramref name="items"/>, written straight to the response (chunked: its length isn't known until it's
    /// done). Not ranged, so a dropped zip starts again; each file alone resumes. Its progress on the notch counts the
    /// files' bytes as they're read.
    /// </summary>
    async Task ZipAsync(HttpContext ctx, string client, IReadOnlyList<ShareSetItem> items, string name)
    {
        var entries = ShareZip.Entries(items);
        ctx.Response.StatusCode = 200;
        ctx.Response.Headers.Set("Content-Type", "application/zip");
        ctx.Response.Headers.Set("Content-Disposition", Attachment(name));
        ctx.Response.Headers.Set("Cache-Control", "no-store");
        if (HttpMethods.IsHead(ctx.Request.Method))
            return;

        this.Activity.Log(client, ShareRequestKind.Downloaded, name, 200);
        var total = entries.Sum(e => e.Size);
        var transfer = total >= LargeDownload
            ? this.Activity.Begin(Guid.NewGuid().ToString("N"), ShareTransferDirection.Download, name, client, total, 0)
            : null;
        Func<Stream, Stream>? counting = transfer == null ? null : source => new CountingStream(source, bytes => transfer.Add(bytes, this.Activity.Now));
        try
        {
            await ShareZip.WriteAsync(ctx.Response.Body, entries, counting, ctx.RequestAborted);
            if (transfer != null)
                this.Activity.Finish(transfer, ShareTransferState.Done);
        }
        catch (Exception ex) when (transfer != null && ex is IOException or OperationCanceledException)
        {
            this.Activity.Finish(transfer, ShareTransferState.Interrupted);
        }
        catch (Exception) when (transfer != null)
        {
            this.Activity.Finish(transfer, ShareTransferState.Failed);
            throw;
        }
    }

    /// <summary>
    /// "attachment" with the name twice: plain for old browsers (anything outside ASCII, and quotes, made "_"), and
    /// UTF-8 for the rest.
    /// </summary>
    static string Attachment(string name)
    {
        var plain = new string(name.Select(c => c is < ' ' or > '~' or '"' or '\\' ? '_' : c).ToArray());
        return $"attachment; filename=\"{plain}\"; filename*=UTF-8''{Uri.EscapeDataString(name)}";
    }

    // ---------------------------------------------------------------------------------------------
    // The photo library
    // ---------------------------------------------------------------------------------------------

    /// <summary>The smallest and largest thumbnail asked for, in pixels a side, and the size when none is asked for.</summary>
    const int ThumbnailMin = 32;
    const int ThumbnailMax = 1024;
    const int ThumbnailDefault = 160;

    /// <summary>
    /// The library's albums at the top (each a folder, with how many it holds), or an album's photos and videos (each a
    /// file with its kind, so the viewer opens it, and a thumbnail). Never deeper: an album has no folders in it.
    /// </summary>
    async Task ListPhotosAsync(HttpContext ctx, string client, SharePhotos photos)
    {
        var relative = ctx.Request.Query["path"].ToString().Trim('/');
        List<ShareEntry>? entries;
        try
        {
            if (relative.Length == 0)
            {
                var folders = await photos.FoldersAsync(ctx.RequestAborted);
                entries = folders.Select(f => new ShareEntry(f.Name, true, 0, default, Count: f.Album.Count)).ToList();
            }
            else
            {
                var folder = await photos.FolderAsync(relative, ctx.RequestAborted);
                entries = folder == null ? null : (await photos.FilesAsync(folder, ctx.RequestAborted)).Select(Entry).ToList();
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            this.logger.LogWarning(ex, "The photo library couldn't be listed");
            await WriteErrorAsync(ctx, 503, L.PhotosUnreadable);
            return;
        }

        if (entries == null)
        {
            this.Activity.Log(client, ShareRequestKind.Refused, relative, 404);
            await WriteErrorAsync(ctx, 404, L.NoFolder);
            return;
        }
        this.Activity.Log(client, ShareRequestKind.Browsed, "/" + relative, 200);
        var listing = new ShareListing(relative, photos.Name, false, this.HasCode, entries, CanView: ShareViewer.IsAvailable, IsPhotos: true);
        ctx.Response.Headers.Set("Cache-Control", "no-store");
        await WriteJsonAsync(ctx, 200, listing, ShareJson.Default.ShareListing);

        static ShareEntry Entry(SharePhotoFile file) => new(
            file.Name,
            false,
            file.Item.Size ?? -1,
            file.Item.Taken ?? default,
            Kind: ShareMedia.KindOf(file.Name),
            Thumbnail: true,
            Original: file.Original);
    }

    /// <summary>
    /// A photo or a video by the path the listing gave it: a photo as browsers show it (a JPEG, for a HEIC), or with
    /// <c>original=1</c> the file as it was taken. Read out of the library (from iCloud, when it's only there) before
    /// anything is sent, then ranged as a file is.
    /// </summary>
    async Task DownloadPhotoAsync(HttpContext ctx, string client, SharePhotos photos)
    {
        var relative = ctx.Request.Query["path"].ToString();
        SharePhotoFile? file;
        SharePhotoContent? content = null;
        try
        {
            file = await photos.FindAsync(relative, ctx.RequestAborted);
            var original = file?.Original != null && ctx.Request.Query["original"].ToString() == "1";
            if (file != null)
                content = await photos.Source.OpenAsync(file.Item.Id, original, ctx.RequestAborted);
            if (file != null && content != null)
            {
                var name = original ? file.Original! : file.Name;
                var shown = original ? $"{relative} ({file.Original})" : relative;
                var stream = content.Content;
                var etag = $"\"{stream.Length:x}-{content.Modified.UtcTicks:x}-{(original ? "o" : "s")}\"";
                await this.SendAsync(ctx, client, () => stream, stream.Length, content.ContentType, name, etag, content.Modified, shown);
                return;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not IOException)
        {
            this.logger.LogWarning(ex, "A photo couldn't be read from the library");
            await WriteErrorAsync(ctx, 503, L.PhotosUnreadable);
            return;
        }
        finally
        {
            // A HEAD, or a browser's copy still good, sends nothing: the item read is let go of all the same.
            if (content != null)
                await content.Content.DisposeAsync();
        }

        this.Activity.Log(client, ShareRequestKind.Refused, relative, 404);
        await WriteErrorAsync(ctx, 404, L.NoFile);
    }

    /// <summary>
    /// A thumbnail the listing offered (<see cref="ShareEntry.Thumbnail"/>): a photo's or a video's of the library by
    /// its path, a set's picture by its id, or the folder's by its path, made here (<see cref="ShareThumbnails"/>). Not
    /// in the activity: a page of thumbnails would bury everything else, and the listing that named them is there.
    /// </summary>
    async Task ThumbnailAsync(HttpContext ctx)
    {
        var size = Int32.TryParse(ctx.Request.Query["size"].ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var asked)
            ? Math.Clamp(asked, ThumbnailMin, ThumbnailMax)
            : ThumbnailDefault;
        if (this.options.Photos is not { } photos)
        {
            await this.PictureThumbnailAsync(ctx, size);
            return;
        }
        var relative = ctx.Request.Query["path"].ToString();
        byte[]? jpeg = null;
        try
        {
            var file = await photos.FindAsync(relative, ctx.RequestAborted);
            if (file != null)
                jpeg = await photos.Source.ThumbnailAsync(file.Item.Id, size, ctx.RequestAborted);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            this.logger.LogDebug(ex, "A thumbnail couldn't be made");
        }
        if (jpeg == null)
        {
            await WriteErrorAsync(ctx, 404, L.NoFile);
            return;
        }
        // Kept by this browser alone for a while: a thumbnail doesn't change, and the list asks for many.
        ctx.Response.Headers.Set("Cache-Control", "private, max-age=3600");
        await ctx.Response.WriteBytesAsync(jpeg, "image/jpeg", ctx.RequestAborted);
    }

    /// <summary>
    /// A picture's thumbnail in the set (by <c>id</c>) or the folder (by <c>path</c>), reached by the same rules as
    /// its download: only what's in the set, or inside the folder and not hidden. A browser's copy still good is a 304.
    /// </summary>
    async Task PictureThumbnailAsync(HttpContext ctx, int size)
    {
        FileInfo? file = null;
        if (this.Set is { } set)
        {
            var item = set.Find(ctx.Request.Query["id"].ToString());
            file = item == null || item.IsFolder ? null : new FileInfo(item.Path);
        }
        else
        {
            var full = SharePaths.Resolve(this.Root, ctx.Request.Query["path"].ToString());
            var found = full == null ? null : new FileInfo(full);
            file = found == null || SharePaths.IsHidden(found) ? null : found;
        }
        if (file == null || !file.Exists || !ShareThumbnails.CanMake(file.Name))
        {
            await WriteErrorAsync(ctx, 404, L.NoFile);
            return;
        }

        var etag = ShareThumbnails.ETagOf(file, size);
        ctx.Response.Headers.Set("Cache-Control", "private, max-age=3600");
        ctx.Response.Headers.Set("ETag", etag);
        if (ctx.Request.Headers.GetFirst("If-None-Match") == etag)
        {
            ctx.Response.StatusCode = 304;
            return;
        }
        var made = await this.thumbnails.MakeAsync(file, size, ctx.RequestAborted);
        if (made == null)
        {
            ctx.Response.Headers.Set("Cache-Control", "no-store");
            await WriteErrorAsync(ctx, 404, L.NoFile);
            return;
        }
        await ctx.Response.WriteBytesAsync(made.Bytes, made.ContentType, ctx.RequestAborted);
    }

    // ---------------------------------------------------------------------------------------------
    // Changing the folder
    // ---------------------------------------------------------------------------------------------

    async Task MakeFolderAsync(HttpContext ctx, string client)
    {
        if (!this.CanWrite)
        {
            this.Activity.Log(client, ShareRequestKind.Refused, "New folder in a read-only share", 403);
            await WriteErrorAsync(ctx, 403, L.ReadOnly);
            return;
        }
        var request = await ReadJsonAsync(ctx, ShareJson.Default.ShareFolderRequest);
        var parent = SharePaths.Resolve(this.Root, request?.Path);
        var name = SharePaths.SafeName(request?.Name);
        if (parent == null || name == null || !Directory.Exists(parent))
        {
            await WriteErrorAsync(ctx, 400, L.BadFolderName);
            return;
        }
        var made = SharePaths.Unique(parent, name);
        Directory.CreateDirectory(made);
        this.Activity.Log(client, ShareRequestKind.FolderCreated, SharePaths.Relative(this.Root, made), 201);
        ctx.Response.StatusCode = 201;
    }

    async Task DeleteAsync(HttpContext ctx, string client)
    {
        if (!this.CanWrite)
        {
            this.Activity.Log(client, ShareRequestKind.Refused, "Delete in a read-only share", 403);
            await WriteErrorAsync(ctx, 403, L.ReadOnly);
            return;
        }
        var request = await ReadJsonAsync(ctx, ShareJson.Default.SharePathRequest);
        var full = SharePaths.Resolve(this.Root, request?.Path);
        // The shared folder itself is never deleted, only what's in it.
        var isRoot = full != null && SharePaths.Relative(this.Root, full).Length == 0;
        if (full == null || isRoot)
        {
            await WriteErrorAsync(ctx, 400, L.CantDelete);
            return;
        }
        var shown = SharePaths.Relative(this.Root, full);
        try
        {
            if (Directory.Exists(full))
                Directory.Delete(full, recursive: true);
            else if (File.Exists(full))
                File.Delete(full);
            else
            {
                await WriteErrorAsync(ctx, 404, L.Gone);
                return;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            this.Activity.Log(client, ShareRequestKind.Refused, $"Couldn't delete {shown}", 409);
            await WriteErrorAsync(ctx, 409, L.CouldntDeleteFormat(ex.Message));
            return;
        }
        this.Activity.Log(client, ShareRequestKind.Deleted, shown, 204);
        ctx.Response.StatusCode = 204;
    }

    // ---------------------------------------------------------------------------------------------
    // Uploads
    // ---------------------------------------------------------------------------------------------

    ValueTask OnUploadCreating(TusCreateContext ctx)
    {
        var client = ctx.HttpContext.Items.TryGetValue("client", out var c) ? c as string ?? "Unknown" : "Unknown";
        var name = SharePaths.SafeName(Meta.Get(ctx.Metadata, "filename"));
        var folder = SharePaths.Resolve(this.Root, Meta.Get(ctx.Metadata, "dir"));
        if (!this.CanWrite)
            ctx.Reject(403, L.ReadOnly);
        else if (name == null)
            ctx.Reject(400, L.NeedsFileName);
        else if (folder == null || !Directory.Exists(folder))
            ctx.Reject(400, L.NoFolder);
        else
            this.Activity.Log(client, ShareRequestKind.UploadStarted, Join(Meta.Get(ctx.Metadata, "dir"), name), 201);
        return ValueTask.CompletedTask;
    }

    /// <summary>Whole: moved from the uploads directory into the folder, under a name that's free.</summary>
    async ValueTask OnUploadCompleteAsync(TusCompleteContext ctx)
    {
        var upload = ctx.Upload;
        var transfer = this.Activity.FindUpload(upload.Id);
        var client = transfer?.Client ?? "Unknown";
        var name = SharePaths.SafeName(Meta.Get(upload.Metadata, "filename")) ?? upload.Id;
        var folder = SharePaths.Resolve(this.Root, Meta.Get(upload.Metadata, "dir"));
        try
        {
            if (folder == null || !Directory.Exists(folder) || this.store == null)
                throw new IOException("The folder it was going to isn't there any more.");
            var destination = MoveToFree(this.store.Disk.GetFilePath(upload.Id), folder, name);
            this.Activity.Log(client, ShareRequestKind.Uploaded, SharePaths.Relative(this.Root, destination), 201);
            if (transfer != null)
                this.Activity.Finish(transfer, ShareTransferState.Done);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            this.logger.LogError(ex, "An upload couldn't be put in the shared folder");
            this.Activity.Log(client, ShareRequestKind.Refused, $"Couldn't save {name}", 500);
            if (transfer != null)
                this.Activity.Finish(transfer, ShareTransferState.Failed);
        }

        // Its bookkeeping goes; the file has already moved (or couldn't be kept).
        try
        {
            if (this.store is { } tracking)
            {
                tracking.Forget(upload.Id);
                await tracking.Disk.DeleteAsync(upload.Id, CancellationToken.None);
            }
        }
        catch (Exception ex) when (ex is IOException or TusException)
        {
            this.logger.LogDebug(ex, "An upload's leftovers weren't removed");
        }
    }

    /// <summary>
    /// Moves a file in under a name that's free. Two uploads of the same name finishing together can both find
    /// "name.ext" free; the one that loses takes the next free name instead of failing.
    /// </summary>
    static string MoveToFree(string source, string folder, string name)
    {
        for (var attempt = 1; ; attempt++)
        {
            var destination = SharePaths.Unique(folder, name);
            try
            {
                File.Move(source, destination);
                return destination;
            }
            catch (IOException) when (attempt < 5 && (File.Exists(destination) || Directory.Exists(destination)))
            {
                // Taken since it was found free: another go.
            }
        }
    }

    static string Join(string? directory, string name)
        => String.IsNullOrWhiteSpace(directory) ? name : $"{directory.Trim('/')}/{name}";

    // ---------------------------------------------------------------------------------------------

    /// <summary>Where a "bytes=N-" range starts, for showing a resumed download's progress from where it took up.</summary>
    static long RangeStart(string? range, long length)
    {
        if (String.IsNullOrEmpty(range) || !range.StartsWith("bytes=", StringComparison.OrdinalIgnoreCase))
            return 0;
        var first = range[6..].Split(',')[0].Split('-')[0].Trim();
        return Int64.TryParse(first, out var start) && start >= 0 && start < length ? start : 0;
    }

    static async Task<T?> ReadJsonAsync<T>(HttpContext ctx, JsonTypeInfo<T> type) where T : class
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

    static ValueTask WriteJsonAsync<T>(HttpContext ctx, int status, T value, JsonTypeInfo<T> type)
    {
        ctx.Response.StatusCode = status;
        return ctx.Response.WriteBytesAsync(JsonSerializer.SerializeToUtf8Bytes(value, type), "application/json; charset=utf-8", ctx.RequestAborted);
    }

    static ValueTask WriteErrorAsync(HttpContext ctx, int status, string message)
        => WriteJsonAsync(ctx, status, new ShareError(message), ShareJson.Default.ShareError);
}

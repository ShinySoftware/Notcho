using System.ComponentModel;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Notcho.Chips;
using Shiny.Net.HttpServer;
using Shiny.Net.HttpServer.Localization;
using Shiny.Net.HttpServer.Security;
using Shiny.Net.HttpServer.Ssh;

namespace Notcho.Services;

/// <summary>
/// The audience view's own small web server: anyone who scans the code gets the audience page, the slide on screen as it
/// changes, a box to send a question and the poll to vote in. Nothing else is served from it, and it shares nothing with
/// the Deck's server: no pairing, no device tokens, no keys, no notes, no next slide, nothing of the computer's. It runs
/// only while the audience view is on, on a port of its own, and optionally through a public tunnel (as Share's public
/// link does).
/// </summary>
/// <remarks>
/// <para>
/// Plain HTTP on the local network: the audience's phones would each be shown a certificate warning for HTTPS, and nothing
/// here is secret. The public link is HTTPS at the tunnel.
/// </para>
/// <para>
/// The page follows the show by asking for the state after the version it has; the server holds that request until
/// something changes (or <see cref="Wait"/> passes), so slides change on phones as they change on screen without a crowd
/// asking every second. At most <see cref="MaxWaiting"/> wait at once; past that they're answered straight away.
/// </para>
/// <para>
/// The questions the room upvotes are followed the same way at <c>/api/questions</c>, with a version of their own that
/// moves at most once every <see cref="QuestionsEvery"/>: an upvote never sends anyone the state again, and a room
/// upvoting at once sends each phone the list a second at most, as it is by then. The list is the same for every phone
/// but for its own upvotes, so it's made once a version.
/// </para>
/// <para>
/// Anything sent needs the page's own header (a page on another site can't add one without asking first, and this
/// server never says yes), a JSON body of at most <see cref="MaxBody"/> bytes, and passes <see cref="AudienceRoom"/>'s
/// rules. Every response carries a strict Content-Security-Policy; the page writes all text with textContent.
/// </para>
/// </remarks>
sealed class AudienceServer : IAsyncDisposable
{
    /// <summary>The port asked for first; taken, the system picks one.</summary>
    public const int DefaultPort = 47920;

    /// <summary>The header the page adds to everything it sends.</summary>
    public const string RequestHeader = "X-Notcho-Audience";

    /// <summary>The largest body a question or a vote may have.</summary>
    public const int MaxBody = 2048;

    /// <summary>The most pages waiting for a change at once.</summary>
    public const int MaxWaiting = 2000;

    /// <summary>The width the slide's picture is drawn at for phones.</summary>
    public const int PictureWidth = 960;

    /// <summary>The most questions sent to a phone: the most upvoted, which is all a phone's screen has room for.</summary>
    public const int ListedQuestions = 50;

    /// <summary>How long a page's request for the state waits for a change before it's answered anyway.</summary>
    public static readonly TimeSpan Wait = TimeSpan.FromSeconds(20);

    const string ContentSecurityPolicy =
        "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; " +
        "font-src 'self'; manifest-src 'none'; base-uri 'none'; frame-ancestors 'none'; form-action 'none'";

    readonly AudienceRoom room;
    readonly IAudienceShow show;
    readonly AudiencePage page;
    readonly ILoggerFactory loggers;
    readonly ILogger logger;
    readonly SemaphoreSlim lifecycle = new(1, 1);
    readonly AudienceSignal state = new(TimeSpan.Zero);
    readonly AudienceSignal questions = new(TimeSpan.FromSeconds(1));
    /// <summary>The captions' version: their words grow many times a second, so the phones are answered a few times a second, with the latest.</summary>
    readonly AudienceSignal captionsSignal = new(TimeSpan.FromMilliseconds(300));
    readonly AudienceCaptions? captions;
    readonly Lock listGate = new();
    /// <summary>The question list as every phone is sent it, made once for <see cref="listVersion"/>.</summary>
    IReadOnlyList<AudienceQuestionWire> list = [];
    long listVersion = -1;
    HttpServer? server;
    QuickTunnel? tunnel;

    /// <param name="captions">Live captions for the phones; none, and the page never shows them.</param>
    public AudienceServer(AudienceRoom room, IAudienceShow show, AudiencePage page, ILoggerFactory? loggers = null, AudienceCaptions? captions = null)
    {
        this.captions = captions;
        this.captions?.Changed += this.OnChanged;
        this.captions?.Updated += this.OnCaptionsUpdated;
        this.room = room;
        this.show = show;
        this.page = page;
        this.loggers = loggers ?? NullLoggerFactory.Instance;
        this.logger = this.loggers.CreateLogger<AudienceServer>();
        this.room.StateChanged += this.OnChanged;
        this.room.QuestionsChanged += this.OnQuestionsChanged;
        this.show.Changed += this.OnChanged;
    }

    /// <summary>The least time between two answers to the pages following the questions: a second, or less in the tests.</summary>
    public TimeSpan QuestionsEvery
    {
        get => this.questions.Every;
        set => this.questions.Every = value;
    }

    /// <summary>The port asked for: <see cref="DefaultPort"/>, or 0 for any (the tests').</summary>
    public int Port { get; set; } = DefaultPort;

    /// <summary>Listening, or not; the port, or the tunnel changed. Any thread.</summary>
    public event EventHandler? Changed;

    public bool IsRunning => this.server != null;

    /// <summary>The port it listens on, while it does.</summary>
    public int? ListeningPort { get; private set; }

    /// <summary>Why it couldn't start, or null.</summary>
    public string? Error { get; private set; }

    /// <summary>The public address, while the tunnel has one. A free tunnel's address changes when it reconnects.</summary>
    public string? PublicUrl => this.tunnel?.PublicUrl;

    public QuickTunnelState TunnelState => this.tunnel?.State ?? QuickTunnelState.Stopped;

    /// <summary>The tunnel's trouble, in its own words.</summary>
    public string? TunnelError => this.tunnel?.LastError;

    /// <summary>The version the page is told; grows with every change to the room's state or the show.</summary>
    public long Version => this.state.Version;

    /// <summary>The least time between two answers to the pages following the captions.</summary>
    public TimeSpan CaptionsEvery
    {
        get => this.captionsSignal.Every;
        set => this.captionsSignal.Every = value;
    }

    /// <summary>The captions' version; grows with their words and translations, gathered up.</summary>
    public long CaptionsVersion => this.captionsSignal.Version;

    /// <summary>The question list's version; grows with the questions' changes, gathered up.</summary>
    public long QuestionsVersion => this.questions.Version;

    // ---------------------------------------------------------------------------------------------
    // Starting and stopping
    // ---------------------------------------------------------------------------------------------

    /// <summary>Listens on every interface, on <see cref="Port"/> or, if it's taken, any free port. False when it couldn't.</summary>
    public async Task<bool> StartAsync(CancellationToken cancellationToken = default)
    {
        await this.lifecycle.WaitAsync(cancellationToken);
        try
        {
            if (this.server != null)
                return true;
            this.Error = null;
            int[] ports = this.Port == 0 ? [0] : [this.Port, 0];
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
                    this.logger.LogWarning(ex, "The audience view couldn't listen on port {Port}", port);
                    await attempt.DisposeAsync();
                }
            }
            if (this.server is not { } started)
                return false;
            this.Error = null;
            this.ListeningPort = started.ListenUrls
                .Select(u => Uri.TryCreate(u, UriKind.Absolute, out var uri) ? uri.Port : (int?)null)
                .FirstOrDefault(p => p != null);
        }
        finally
        {
            this.lifecycle.Release();
        }
        this.Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public async Task StopAsync()
    {
        await this.lifecycle.WaitAsync();
        try
        {
            await this.StopTunnelCoreAsync();
            var running = this.server;
            this.server = null;
            this.ListeningPort = null;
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
        // Pages still waiting are answered, and find the server gone on their next ask.
        this.state.Bump();
        this.questions.Bump();
        this.captionsSignal.Bump();
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Opens the public address (pinggy, as Share's public link). Null when it came up without one.</summary>
    public async Task<string?> StartTunnelAsync(CancellationToken cancellationToken = default)
    {
        await this.lifecycle.WaitAsync(cancellationToken);
        QuickTunnel opening;
        try
        {
            if (this.server is not { } running)
                return null;
            if (this.tunnel != null)
                return this.tunnel.PublicUrl;
            opening = QuickTunnel.For(running, QuickTunnelHost.Pinggy, null!, null!, this.loggers);
            opening.PropertyChanged += this.OnTunnelChanged;
            this.tunnel = opening;
        }
        finally
        {
            this.lifecycle.Release();
        }

        this.Changed?.Invoke(this, EventArgs.Empty);
        try
        {
            return await opening.StartAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            this.logger.LogError(ex, "The audience view's tunnel couldn't open");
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
            this.logger.LogWarning(ex, "The audience view's tunnel didn't close cleanly");
        }
        await open.DisposeAsync();
    }

    void OnTunnelChanged(object? sender, PropertyChangedEventArgs e) => this.Changed?.Invoke(this, EventArgs.Empty);

    public async ValueTask DisposeAsync()
    {
        this.room.StateChanged -= this.OnChanged;
        this.room.QuestionsChanged -= this.OnQuestionsChanged;
        this.captions?.Changed -= this.OnChanged;
        this.captions?.Updated -= this.OnCaptionsUpdated;
        this.show.Changed -= this.OnChanged;
        await this.StopAsync();
    }

    HttpServer Build(int port)
    {
        var http = new HttpServer(new HttpServerOptions
        {
            Address = IPAddress.Any,
            Port = port,
            HideExceptionDetails = true,
            RebindOnNetworkChange = true
        });
        this.Configure(http);
        return http;
    }

    /// <summary>Everything the server does, on any <see cref="HttpServer"/>: a real one, or the tests' in memory.</summary>
    internal void Configure(HttpServer http)
    {
        http.UseHostFiltering(o => o.AllowedHosts.Add("*.local"));
        http.UseSecurityHeaders(o =>
        {
            o.ContentSecurityPolicy = ContentSecurityPolicy;
            o.FrameOptions = "DENY";
            o.ReferrerPolicy = "no-referrer";
        });
        // The visitor's language for the page (French, Spanish, else English), for the length of each request.
        http.UseRequestLocalization(o =>
        {
            o.AddSupportedUICultures("en", "fr", "es");
            o.DefaultRequestCulture = new RequestCulture(CultureInfo.CurrentCulture, CultureInfo.GetCultureInfo("en"));
        });
        http.Use((Func<HttpContext, RequestDelegate, ValueTask>)this.HandleAsync);
    }

    // ---------------------------------------------------------------------------------------------
    // Requests
    // ---------------------------------------------------------------------------------------------

    /// <summary>The whole of what's served: the page and its files, the state, the slide's picture, questions and votes.</summary>
    async ValueTask HandleAsync(HttpContext ctx, RequestDelegate next)
    {
        var path = ctx.Request.Path ?? "/";
        var method = ctx.Request.Method;
        var reads = HttpMethods.IsGet(method) || HttpMethods.IsHead(method);

        if (reads && AudiencePage.Find(path) is { } asset)
        {
            ctx.Response.Headers.Set("Cache-Control", "public, max-age=3600");
            await ctx.Response.WriteBytesAsync(asset.Bytes, asset.ContentType, ctx.RequestAborted);
            return;
        }
        if (reads && path is "/" or "/index.html")
        {
            ctx.Response.Headers.Set("Cache-Control", "no-cache");
            await ctx.Response.WriteBytesAsync(this.page.Render(), "text/html; charset=utf-8", ctx.RequestAborted);
            return;
        }
        if (reads && path == "/api/state")
        {
            await this.StateAsync(ctx);
            return;
        }
        if (reads && path == "/api/questions")
        {
            await this.QuestionsAsync(ctx);
            return;
        }
        if (reads && path == "/api/captions")
        {
            await this.CaptionsAsync(ctx);
            return;
        }
        if (reads && path == "/api/languages")
        {
            ctx.Response.Headers.Set("Cache-Control", "no-cache");
            await WriteAsync(ctx, 200, this.Languages(), AudienceJson.Default.AudienceLanguagesWire);
            return;
        }
        if (reads && path.StartsWith("/api/slide/", StringComparison.Ordinal))
        {
            await this.PictureAsync(ctx, path["/api/slide/".Length..]);
            return;
        }
        if (HttpMethods.IsPost(method) && path is "/api/question" or "/api/vote" or "/api/react" or "/api/upvote")
        {
            await this.SendAsync(ctx, path);
            return;
        }
        ctx.Response.Headers.Set("Cache-Control", "no-store");
        await WriteAsync(ctx, reads ? 404 : 405, new AudienceRefusal(reads ? "notFound" : "method"), AudienceJson.Default.AudienceRefusal);
    }

    /// <summary>
    /// The state, once it's newer than <c>since</c>: straight away when it already is (or the page has none), else when
    /// something changes or <see cref="Wait"/> passes.
    /// </summary>
    async Task StateAsync(HttpContext ctx)
    {
        if (!await this.state.WaitAsync(Since(ctx), Wait, MaxWaiting, ctx.RequestAborted))
            return;
        ctx.Response.Headers.Set("Cache-Control", "no-store");
        await WriteAsync(ctx, 200, this.State(ctx.Request.Query["client"].ToString()), AudienceJson.Default.AudienceState);
    }

    /// <summary>The questions, once their version is newer than <c>since</c>, as <see cref="StateAsync"/> waits for the state.</summary>
    async Task QuestionsAsync(HttpContext ctx)
    {
        if (!await this.questions.WaitAsync(Since(ctx), Wait, MaxWaiting, ctx.RequestAborted))
            return;
        ctx.Response.Headers.Set("Cache-Control", "no-store");
        await WriteAsync(ctx, 200, this.Questions(ctx.Request.Query["client"].ToString()), AudienceJson.Default.AudienceQuestionsWire);
    }

    /// <summary>
    /// The captions in the phone's language (<c>lang</c>, or as spoken), once their version is newer than <c>since</c>:
    /// whatever they are by then, so a phone that's slow to ask skips straight to the newest words.
    /// </summary>
    async Task CaptionsAsync(HttpContext ctx)
    {
        if (!await this.captionsSignal.WaitAsync(Since(ctx), Wait, MaxWaiting, ctx.RequestAborted))
            return;
        ctx.Response.Headers.Set("Cache-Control", "no-store");
        await WriteAsync(ctx, 200, this.Captions(ctx.Request.Query["lang"].ToString()), AudienceJson.Default.AudienceCaptionsWire);
    }

    /// <summary>The captions as a phone reading <paramref name="language"/> sees them; off without any.</summary>
    internal AudienceCaptionsWire Captions(string? language)
    {
        var version = this.captionsSignal.Version;
        return this.captions?.View(version, language) ?? new AudienceCaptionsWire(version, false, null, false, [], "", false);
    }

    /// <summary>The languages a phone may read captions in, by their own names; none without a translator.</summary>
    internal AudienceLanguagesWire Languages()
        => new((this.captions?.Languages ?? []).Select(l => new AudienceLanguageWire(l.Code, l.Name)).ToList());

    /// <summary>The version a page has, from its <c>since</c>; 0 (older than any) when it has none.</summary>
    static long Since(HttpContext ctx)
        => Int64.TryParse(ctx.Request.Query["since"].ToString(), NumberStyles.None, CultureInfo.InvariantCulture, out var since) ? since : 0;

    /// <summary>
    /// The questions as the room sees them, with this phone's own upvotes: none while they aren't listed. The list is made
    /// once a version and shared by every phone; only the upvotes are each phone's.
    /// </summary>
    internal AudienceQuestionsWire Questions(string? client)
    {
        var version = this.questions.Version;
        if (!this.room.QuestionListOn || !this.room.IsOpen)
            return new AudienceQuestionsWire(version, false, false, [], []);
        IReadOnlyList<AudienceQuestionWire> listed;
        lock (this.listGate)
        {
            if (this.listVersion != version)
            {
                this.list = this.room.Ranked.Take(ListedQuestions)
                    .Select(q => new AudienceQuestionWire(q.Id, q.Text, q.Name, q.Votes, q.State == QuestionState.Answered))
                    .ToList();
                this.listVersion = version;
            }
            listed = this.list;
        }
        var mine = this.room.UpvotedBy(client);
        var upvoted = mine.Count == 0 ? [] : listed.Select(q => q.Id).Where(mine.Contains).ToList();
        return new AudienceQuestionsWire(version, true, this.room.QuestionsOn, listed, upvoted);
    }

    /// <summary>The state now, with this phone's own vote.</summary>
    internal AudienceState State(string? client)
    {
        var version = this.Version;
        var now = this.show.Now();
        var questions = this.room.QuestionsOn;
        var list = this.room.QuestionListOn;
        var captioned = this.captions?.IsOn == true;
        // The poll is the audience's once it opens; a poll still being got ready isn't shown.
        var poll = this.room.Poll is { State: not PollState.Ready } p ? Wire(p, this.room.VotedFor(client), this.room.Now) : null;
        if (now == null)
            return new AudienceState(version, false, null, null, 0, 0, 0, "slide", questions, poll, this.room.ReactionsOn, list, captioned);
        var screen = now.AtEnd ? "end" : now.Screen switch { ShowScreen.Black => "black", ShowScreen.White => "white", _ => "slide" };
        return new AudienceState(version, true, now.Title, now.DeckId, now.Slide, now.Position, now.Count, screen, questions, poll, this.room.ReactionsOn, list, captioned);
    }

    /// <summary>
    /// The poll as a phone may see it: the counts only once they may be shown, and the right answer only once it's closed,
    /// so nothing in the page's answer gives either away early.
    /// </summary>
    internal static AudiencePollWire Wire(AudiencePollView poll, IReadOnlyList<int>? voted, DateTimeOffset now)
    {
        var closed = poll.State == PollState.Closed;
        return new AudiencePollWire(
            poll.Id,
            poll.Question,
            poll.Options,
            poll.ShowsResults ? poll.Counts : null,
            poll.Total,
            poll.State == PollState.Open,
            voted,
            poll.Rules.MostPicks,
            poll.Rules.ChangeVote,
            poll.State == PollState.Open && poll.Left(now) is { } left ? Math.Round(left.TotalSeconds, 1) : null,
            closed ? poll.Rules.Correct : null,
            poll.Rules.IsQuiz);
    }

    /// <summary>
    /// The picture of the slide on screen, and only that one: never a slide ahead, never one of another deck, and nothing
    /// while the screen is black or white. <c>{deck}/{slide}</c>, as the state names them.
    /// </summary>
    async Task PictureAsync(HttpContext ctx, string rest)
    {
        var parts = rest.Split('/');
        var now = this.show.Now();
        var asked = parts.Length == 2 && Int32.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var slide) ? slide : -1;
        var current = now != null && !now.AtEnd && now.Screen == ShowScreen.Slide && parts[0] == now.DeckId && asked == now.Slide;
        var bytes = current ? await this.show.PictureAsync(now!.DeckId, asked, ctx.RequestAborted) : null;
        if (bytes == null)
        {
            ctx.Response.Headers.Set("Cache-Control", "no-store");
            await WriteAsync(ctx, 404, new AudienceRefusal("notFound"), AudienceJson.Default.AudienceRefusal);
            return;
        }
        // A deck's id changes when the file does, so a slide's picture under it never changes.
        ctx.Response.Headers.Set("Cache-Control", "private, max-age=86400");
        await ctx.Response.WriteBytesAsync(bytes, IsWebp(bytes) ? "image/webp" : "image/png", ctx.RequestAborted);
    }

    /// <summary>A question, a vote or a reaction: the page's header, a small JSON body, then the room's rules.</summary>
    async Task SendAsync(HttpContext ctx, string path)
    {
        ctx.Response.Headers.Set("Cache-Control", "no-store");
        if (String.IsNullOrEmpty(ctx.Request.Headers.GetFirst(RequestHeader)))
        {
            await WriteAsync(ctx, 403, new AudienceRefusal("notFromPage"), AudienceJson.Default.AudienceRefusal);
            return;
        }
        var body = await ReadBodyAsync(ctx);
        if (body == null)
        {
            await WriteAsync(ctx, 413, new AudienceRefusal("tooLong"), AudienceJson.Default.AudienceRefusal);
            return;
        }

        var sender = Sender(ctx);
        var (status, error) = path switch
        {
            "/api/question" => this.Ask(body, sender),
            "/api/react" => this.React(body, sender),
            "/api/upvote" => this.Upvote(body, sender),
            _ => this.Vote(body, sender)
        };
        if (error == null)
        {
            ctx.Response.StatusCode = status;
            return;
        }
        if (status == 429)
            ctx.Response.Headers.Set("Retry-After", path is "/api/react" ? "1" : "60");
        await WriteAsync(ctx, status, new AudienceRefusal(error), AudienceJson.Default.AudienceRefusal);
    }

    (int Status, string? Error) Ask(byte[] body, string sender)
    {
        var ask = Read(body, AudienceJson.Default.AudienceAsk);
        if (ask == null)
            return (400, "bad");
        return this.room.Ask(ask.Client, sender, ask.Name, ask.Text) switch
        {
            AskResult.Sent => (204, null),
            AskResult.Off => (403, "off"),
            AskResult.Empty => (400, "empty"),
            AskResult.TooLong => (400, "tooLong"),
            AskResult.TooSoon => (429, "tooSoon"),
            AskResult.Full => (409, "full"),
            _ => (400, "bad")
        };
    }

    (int Status, string? Error) React(byte[] body, string sender)
    {
        var react = Read(body, AudienceJson.Default.AudienceReact);
        if (react == null || AudienceReactions.FromWire(react.Reaction) is not { } reaction)
            return (400, "bad");
        return this.room.React(react.Client, sender, reaction) switch
        {
            ReactResult.Sent => (204, null),
            ReactResult.Off => (403, "off"),
            ReactResult.TooMany => (429, "tooMany"),
            _ => (400, "bad")
        };
    }

    (int Status, string? Error) Upvote(byte[] body, string sender)
    {
        var upvote = Read(body, AudienceJson.Default.AudienceUpvote);
        if (upvote == null)
            return (400, "bad");
        return this.room.Upvote(upvote.Client, sender, upvote.Question, upvote.Up) switch
        {
            UpvoteResult.Counted => (204, null),
            UpvoteResult.Off => (403, "off"),
            UpvoteResult.NoSuchQuestion => (404, "gone"),
            UpvoteResult.Answered => (409, "answered"),
            UpvoteResult.TooMany => (429, "tooMany"),
            _ => (400, "bad")
        };
    }

    (int Status, string? Error) Vote(byte[] body, string sender)
    {
        var vote = Read(body, AudienceJson.Default.AudienceVote);
        if (vote == null)
            return (400, "bad");
        var picks = vote.Options is { Count: > 0 } options ? options.Take(AudienceRoom.MaxOptions + 1).ToList() : [vote.Option];
        return this.room.Vote(vote.Client, sender, vote.Poll, picks) switch
        {
            VoteResult.Counted => (204, null),
            VoteResult.AlreadyVoted => (409, "already"),
            VoteResult.NotOpen => (409, "closed"),
            VoteResult.NoSuchOption => (400, "option"),
            VoteResult.TooManyPicks => (400, "picks"),
            VoteResult.TooMany => (429, "tooMany"),
            _ => (400, "bad")
        };
    }

    /// <summary>
    /// Who sent it, for the room's limits: the address the request came from, or through the tunnel, the address the
    /// tunnel saw (its forwarded header, which only the tunnel can set on a tunnelled connection).
    /// </summary>
    static string Sender(HttpContext ctx)
    {
        var address = ctx.Connection.IsTunneled ? ctx.GetClientIpAddress(true) : ctx.Connection.RemoteIpAddress;
        return address?.ToString() ?? "unknown";
    }

    /// <summary>The body, or null when it's larger than <see cref="MaxBody"/> (said, or found while reading).</summary>
    static async Task<byte[]?> ReadBodyAsync(HttpContext ctx)
    {
        if (ctx.Request.ContentLength is > MaxBody)
            return null;
        var buffer = new byte[MaxBody + 1];
        var read = 0;
        var stream = ctx.Request.Body;
        var more = true;
        while (more && read < buffer.Length)
        {
            var got = await stream.ReadAsync(buffer.AsMemory(read), ctx.RequestAborted);
            read += got;
            more = got > 0;
        }
        return read > MaxBody ? null : buffer.AsSpan(0, read).ToArray();
    }

    static T? Read<T>(byte[] body, JsonTypeInfo<T> type) where T : class
    {
        try
        {
            return JsonSerializer.Deserialize(body, type);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    static ValueTask WriteAsync<T>(HttpContext ctx, int status, T value, JsonTypeInfo<T> type)
    {
        ctx.Response.StatusCode = status;
        return ctx.Response.WriteBytesAsync(JsonSerializer.SerializeToUtf8Bytes(value, type), "application/json; charset=utf-8", ctx.RequestAborted);
    }

    static bool IsWebp(byte[] bytes) => bytes.Length > 12 && bytes[0] == 'R' && bytes[1] == 'I' && bytes[2] == 'F' && bytes[3] == 'F' && bytes[8] == 'W' && bytes[9] == 'E';

    // ---------------------------------------------------------------------------------------------
    // Changes
    // ---------------------------------------------------------------------------------------------

    void OnChanged(object? sender, EventArgs e) => this.state.Bump();

    void OnQuestionsChanged(object? sender, EventArgs e) => this.questions.Bump();

    void OnCaptionsUpdated(object? sender, EventArgs e) => this.captionsSignal.Bump();
}

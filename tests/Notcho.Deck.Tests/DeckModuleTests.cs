using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using Notcho.Deck.Modules;
using Notcho.Deck.Server;

namespace Notcho.Deck.Tests;

/// <summary>
/// A module that says hello, echoes every frame back, and keeps count of the phones it meets and lets go of. Its frames are
/// the token frame's shape (<see cref="SocketAuth"/>), so the tests need no contract of their own.
/// </summary>
sealed class FakeModule(string id) : IDeckSocketModule, IDeckFiles
{
    readonly List<string> met = [];
    bool shown = true;
    int closed;

    public string Id => id;

    public DeckPageInfo Info => new("Fake", "star");

    public bool IsShown
    {
        get => this.shown;
        set
        {
            this.shown = value;
            this.Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public event EventHandler? Changed;

    public DeckSocketOptions Socket { get; } = new() { MaxFrame = 1024 };

    /// <summary>What a phone must be allowed for it; none unless a test says.</summary>
    public string? Grant { get; set; }

    /// <summary>The devices it ran for, in order.</summary>
    public IReadOnlyList<string> Met
    {
        get
        {
            lock (this.met)
                return this.met.ToList();
        }
    }

    /// <summary>How many phones it has let go of.</summary>
    public int Closed => Volatile.Read(ref this.closed);

    public async Task RunAsync(IDeckPeer peer, CancellationToken closed)
    {
        lock (this.met)
            this.met.Add(peer.DeviceId);
        try
        {
            await peer.SendAsync(new SocketAuth("hello", peer.DeviceName), DeckJson.Default.SocketAuth);
            await foreach (var frame in peer.ReceiveAsync(DeckJson.Default.SocketAuth))
                await peer.SendAsync(new SocketAuth("echo", frame.T), DeckJson.Default.SocketAuth);
        }
        finally
        {
            Interlocked.Increment(ref this.closed);
        }
    }

    public ValueTask<DeckFile?> GetAsync(string deviceId, string name, CancellationToken ct)
        => ValueTask.FromResult(name == "thumb.png" ? new DeckFile("image/png", Encoding.UTF8.GetBytes(deviceId)) : null);
}

public sealed class DeckModuleTests : IAsyncLifetime
{
    readonly FakeHost host = new();
    readonly FakeModule fake = new("fake");
    readonly FakeModule other = new("other");
    readonly MemoryDeviceStore store = new();
    readonly FakeTimeProvider time = new(DateTimeOffset.Parse("2026-12-08T12:00:00Z"));
    /// <summary>The grants phones have, by phone and grant, as Settings ▸ Paired Devices would give them.</summary>
    readonly HashSet<(string Phone, string Grant)> allowed = [];
    DeckServer server = null!;
    HttpClient http = null!;
    string origin = "";

    public async ValueTask InitializeAsync()
    {
        this.server = new DeckServer(this.host, this.store, new DeckServerOptions
        {
            Port = 0,
            Address = IPAddress.Loopback,
            ComputerName = "Test",
            Time = this.time,
            PairAttemptsPerMinute = 50,
            Pages = [this.fake, this.other],
            Allows = (phone, grant) =>
            {
                lock (this.allowed)
                    return this.allowed.Contains((phone, grant));
            }
        });
        await this.server.StartAsync();
        this.origin = $"http://127.0.0.1:{this.server.Port}";
        this.http = new HttpClient { BaseAddress = new Uri(this.origin + "/") };
    }

    public async ValueTask DisposeAsync()
    {
        this.http.Dispose();
        await this.server.DisposeAsync();
    }

    async Task<(string Token, string DeviceId)> PairAsync(string name = "Phone")
    {
        var response = await this.http.PostAsJsonAsync(DeckRoutes.Pair, new PairRequest(this.server.Pairing.Code!, name), DeckJson.Default.PairRequest);
        response.EnsureSuccessStatusCode();
        var paired = (await response.Content.ReadFromJsonAsync(DeckJson.Default.PairResponse))!;
        return (paired.Token, paired.DeviceId);
    }

    async Task<ClientWebSocket> ConnectAsync(string module, string? origin)
    {
        var socket = new ClientWebSocket();
        if (origin != null)
            socket.Options.SetRequestHeader("Origin", origin);
        await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{this.server.Port}{DeckRoutes.Module(module)}"), TestContext.Current.CancellationToken);
        return socket;
    }

    static Task SendAsync(ClientWebSocket socket, string text)
        => socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, CancellationToken.None);

    static Task SendAsync(ClientWebSocket socket, SocketAuth frame) => SendAsync(socket, JsonSerializer.Serialize(frame, DeckJson.Default.SocketAuth));

    /// <summary>The next frame; null once the server has closed (its close status is then on the socket).</summary>
    static async Task<SocketAuth?> ReceiveAsync(ClientWebSocket socket)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var buffer = new byte[4096];
        try
        {
            var result = await socket.ReceiveAsync(buffer, timeout.Token);
            if (result.MessageType != WebSocketMessageType.Close)
                return JsonSerializer.Deserialize(Encoding.UTF8.GetString(buffer, 0, result.Count), DeckJson.Default.SocketAuth);
            // Answered, as a browser answers a close on its own (ClientWebSocket leaves it to the caller).
            if (socket.State == WebSocketState.CloseReceived)
                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
            return null;
        }
        catch (WebSocketException)
        {
            // Torn down rather than closed: as good as closed for these tests.
            return null;
        }
    }

    async Task<ClientWebSocket> AuthedAsync(string module, string token)
    {
        var socket = await this.ConnectAsync(module, this.origin);
        await SendAsync(socket, new SocketAuth(DeckSockets.Auth, token));
        return socket;
    }

    HttpRequestMessage Authed(HttpMethod method, string path, string? token)
    {
        var request = new HttpRequestMessage(method, path);
        if (token != null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
    }

    static async Task WaitFor(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
            await Task.Delay(20);
        Assert.True(condition());
    }

    void Hide(params string[] ids)
    {
        this.server.Options.HiddenPages = ids;
        this.server.RefreshPages();
    }

    // ---- The socket's checks -------------------------------------------------------------------

    [Fact]
    public async Task APairedPhoneReachesTheModuleAsItsDevice()
    {
        var (token, deviceId) = await this.PairAsync("Ana's phone");
        using var socket = await this.AuthedAsync("fake", token);

        var hello = await ReceiveAsync(socket);
        Assert.Equal("hello", hello?.T);
        Assert.Equal("Ana's phone", hello?.Token);
        Assert.Equal([deviceId], this.fake.Met);

        await SendAsync(socket, "not json");
        await SendAsync(socket, new SocketAuth("ping"));
        Assert.Equal("ping", (await ReceiveAsync(socket))?.Token);
    }

    [Fact]
    public async Task TheTokenFrameIsRequired()
    {
        await this.PairAsync();
        using var wrong = await this.ConnectAsync("fake", this.origin);
        await SendAsync(wrong, new SocketAuth(DeckSockets.Auth, "not-a-token"));
        Assert.Null(await ReceiveAsync(wrong));
        Assert.Equal(WebSocketCloseStatus.PolicyViolation, wrong.CloseStatus);

        // A frame that isn't the token frame first, even with a token in it, is refused too.
        var (token, _) = await this.PairAsync();
        using var notFirst = await this.ConnectAsync("fake", this.origin);
        await SendAsync(notFirst, new SocketAuth("hello", token));
        Assert.Null(await ReceiveAsync(notFirst));

        Assert.Empty(this.fake.Met);
    }

    [Fact]
    public async Task TheOriginIsChecked()
    {
        await Assert.ThrowsAnyAsync<WebSocketException>(() => this.ConnectAsync("fake", "http://evil.example"));
        await Assert.ThrowsAnyAsync<WebSocketException>(() => this.ConnectAsync("fake", null));
        Assert.Empty(this.fake.Met);
    }

    [Fact]
    public async Task AModuleThatIsntThereIsNotFound()
        => await Assert.ThrowsAnyAsync<WebSocketException>(() => this.ConnectAsync("nope", this.origin));

    [Fact]
    public async Task AFrameOverTheLimitClosesTheSocket()
    {
        var (token, _) = await this.PairAsync();
        using var socket = await this.AuthedAsync("fake", token);
        await ReceiveAsync(socket);

        await SendAsync(socket, new SocketAuth(new string('x', 4096)));
        Assert.Null(await ReceiveAsync(socket));
        await WaitFor(() => this.fake.Closed == 1);
    }

    // ---- Closing ---------------------------------------------------------------------------------

    [Fact]
    public async Task RevokingClosesTheDevicesSocketsInEveryModule()
    {
        var (token, deviceId) = await this.PairAsync("One");
        var (keep, _) = await this.PairAsync("Two");
        using var a = await this.AuthedAsync("fake", token);
        using var b = await this.AuthedAsync("other", token);
        using var kept = await this.AuthedAsync("fake", keep);
        await ReceiveAsync(a);
        await ReceiveAsync(b);
        await ReceiveAsync(kept);

        this.server.Revoke(deviceId);

        await WaitFor(() => this.fake.Closed == 1 && this.other.Closed == 1);
        // The other phone carries on.
        await SendAsync(kept, new SocketAuth("still"));
        Assert.Equal("still", (await ReceiveAsync(kept))?.Token);
    }

    [Fact]
    public async Task StoppingClosesEverySocket()
    {
        var (token, _) = await this.PairAsync();
        using var a = await this.AuthedAsync("fake", token);
        using var b = await this.AuthedAsync("other", token);
        await ReceiveAsync(a);
        await ReceiveAsync(b);

        await this.server.StopAsync();

        await WaitFor(() => this.fake.Closed == 1 && this.other.Closed == 1);
    }

    [Fact]
    public async Task HidingAPageClosesItsSocketsAsGone()
    {
        var (token, _) = await this.PairAsync();
        using var hidden = await this.AuthedAsync("fake", token);
        using var shown = await this.AuthedAsync("other", token);
        await ReceiveAsync(hidden);
        await ReceiveAsync(shown);

        this.Hide("fake");

        Assert.Null(await ReceiveAsync(hidden));
        Assert.Equal(DeckSockets.GoneCode, (int?)hidden.CloseStatus);
        await WaitFor(() => this.fake.Closed == 1);
        Assert.Equal(0, this.other.Closed);

        // And while it's hidden, a new socket is turned away the same way.
        using var again = await this.AuthedAsync("fake", token);
        Assert.Null(await ReceiveAsync(again));
        Assert.Equal(DeckSockets.GoneCode, (int?)again.CloseStatus);
        Assert.Single(this.fake.Met);
    }

    [Fact]
    public async Task APageThatNeedsAGrantTurnsAwayAPhoneWithoutItAndLetsGoWhenItsTakenAway()
    {
        this.fake.Grant = "draw";
        var (token, deviceId) = await this.PairAsync();

        using var refused = await this.AuthedAsync("fake", token);
        Assert.Null(await ReceiveAsync(refused));
        Assert.Equal(DeckSockets.DeniedCode, (int?)refused.CloseStatus);
        Assert.Empty(this.fake.Met);
        // Its files too.
        using var file = await this.http.SendAsync(this.Authed(HttpMethod.Get, DeckRoutes.File("fake", "thumb.png"), token));
        Assert.Equal(HttpStatusCode.Forbidden, file.StatusCode);

        lock (this.allowed)
            this.allowed.Add((deviceId, "draw"));
        using var let = await this.AuthedAsync("fake", token);
        Assert.Equal("hello", (await ReceiveAsync(let))?.T);
        // A page that needs nothing never asks.
        using var free = await this.AuthedAsync("other", token);
        Assert.Equal("hello", (await ReceiveAsync(free))?.T);

        lock (this.allowed)
            this.allowed.Clear();
        this.server.RefreshGrants();
        Assert.Null(await ReceiveAsync(let));
        Assert.Equal(DeckSockets.DeniedCode, (int?)let.CloseStatus);
        await WaitFor(() => this.fake.Closed == 1);
        Assert.Equal(0, this.other.Closed);
    }

    [Fact]
    public async Task AModuleThatCantAnyMoreClosesItsSocketsAsGone()
    {
        var (token, _) = await this.PairAsync();
        using var socket = await this.AuthedAsync("fake", token);
        await ReceiveAsync(socket);

        this.fake.IsShown = false;

        Assert.Null(await ReceiveAsync(socket));
        Assert.Equal(DeckSockets.GoneCode, (int?)socket.CloseStatus);
    }

    // ---- Which pages ---------------------------------------------------------------------------

    [Fact]
    public async Task ThePagesFollowTheModules()
    {
        var (token, _) = await this.PairAsync();
        using var refused = await this.http.SendAsync(this.Authed(HttpMethod.Get, DeckRoutes.Pages, null));
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);

        Assert.Equal([new PageState("deck", true), new PageState("fake", true), new PageState("other", true)], await this.PagesAsync(token));

        this.Hide("other");
        this.fake.IsShown = false;
        Assert.Equal([new PageState("deck", true), new PageState("fake", false), new PageState("other", false)], await this.PagesAsync(token));

        this.Hide();
        this.fake.IsShown = true;
        Assert.All(await this.PagesAsync(token), p => Assert.True(p.Shown));
    }

    async Task<PageState[]> PagesAsync(string token)
    {
        using var response = await this.http.SendAsync(this.Authed(HttpMethod.Get, DeckRoutes.Pages, token));
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync(DeckJson.Default.PageStateArray))!;
    }

    [Fact]
    public async Task APageHiddenOrShownReachesTheEventStream()
    {
        var (token, _) = await this.PairAsync();
        using var response = await this.http.SendAsync(this.Authed(HttpMethod.Get, DeckRoutes.Events, token), HttpCompletionOption.ResponseHeadersRead);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync());
        Assert.Equal(DeckEvents.Hello, await ReadEventLineAsync(reader));

        this.Hide("fake");

        Assert.Equal(DeckEvents.Pages, await ReadEventLineAsync(reader));
        var data = (await reader.ReadLineAsync())![5..].Trim();
        var pages = JsonSerializer.Deserialize(data, DeckJson.Default.PageStateArray)!;
        Assert.Contains(new PageState("fake", false), pages);

        // Nothing changed, nothing sent: the next event is the module coming back.
        this.Hide("fake");
        this.Hide();
        Assert.Equal(DeckEvents.Pages, await ReadEventLineAsync(reader));
        Assert.Contains("\"shown\":true", await reader.ReadLineAsync());
    }

    static async Task<string?> ReadEventLineAsync(StreamReader reader)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var line = await reader.ReadLineAsync(timeout.Token);
        while (line != null && !line.StartsWith("event:", StringComparison.Ordinal))
            line = await reader.ReadLineAsync(timeout.Token);
        return line?[6..].Trim();
    }

    // ---- Files ---------------------------------------------------------------------------------

    [Fact]
    public async Task AFileComesWithTheTokenToThatDevice()
    {
        var (token, deviceId) = await this.PairAsync();

        using var response = await this.http.SendAsync(this.Authed(HttpMethod.Get, DeckRoutes.File("fake", "thumb.png"), token));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("image/png", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(deviceId, await response.Content.ReadAsStringAsync());
        Assert.True(response.Headers.CacheControl?.Private, response.Headers.CacheControl?.ToString());
        Assert.Equal(TimeSpan.FromMinutes(5), response.Headers.CacheControl?.MaxAge);
    }

    [Fact]
    public async Task AFileNeedsTheRightToken()
    {
        await this.PairAsync();
        using var none = await this.http.SendAsync(this.Authed(HttpMethod.Get, DeckRoutes.File("fake", "thumb.png"), null));
        using var wrong = await this.http.SendAsync(this.Authed(HttpMethod.Get, DeckRoutes.File("fake", "thumb.png"), "not-a-token"));

        Assert.Equal(HttpStatusCode.Unauthorized, none.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
    }

    [Theory]
    [InlineData("../thumb.png")]
    [InlineData("a/b.png")]
    [InlineData("a\\b.png")]
    public async Task AFileNameThatCouldGoElsewhereIsRefused(string name)
    {
        var (token, _) = await this.PairAsync();

        using var response = await this.http.SendAsync(this.Authed(HttpMethod.Get, DeckRoutes.File("fake", name), token));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task AMissingFileOrAHiddenModulesFileIsNotFound()
    {
        var (token, _) = await this.PairAsync();
        using var missing = await this.http.SendAsync(this.Authed(HttpMethod.Get, DeckRoutes.File("fake", "nope.png"), token));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        this.Hide("fake");
        using var hidden = await this.http.SendAsync(this.Authed(HttpMethod.Get, DeckRoutes.File("fake", "thumb.png"), token));
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
    }

    [Theory]
    [InlineData("thumb.png", true)]
    [InlineData("deck-3-640.webp", true)]
    [InlineData("", false)]
    [InlineData("a/b", false)]
    [InlineData("a\\b", false)]
    [InlineData("..", false)]
    [InlineData("x..y", false)]
    [InlineData("tab\there", false)]
    public void OnlyPlainFileNames(string name, bool plain) => Assert.Equal(plain, DeckServer.IsPlainName(name));
}

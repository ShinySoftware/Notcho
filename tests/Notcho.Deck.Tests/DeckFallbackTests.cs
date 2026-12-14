using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using Notcho.Deck.Server;

namespace Notcho.Deck.Tests;

/// <summary>
/// A socket module's conversation over plain HTTP, as a phone that can't open the WebSocket has it (iOS with the Deck's
/// certificate not trusted): open with the token, the module's frames down an event stream, the phone's up as JSON arrays.
/// The module is the same <see cref="FakeModule"/> the socket tests use, and never knows the difference.
/// </summary>
public sealed class DeckFallbackTests : IAsyncLifetime
{
    readonly FakeHost host = new();
    readonly FakeModule fake = new("fake");
    readonly MemoryDeviceStore store = new();
    readonly FakeTimeProvider time = new(DateTimeOffset.Parse("2026-12-13T12:00:00Z"));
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
            Pages = [this.fake],
            Allows = (phone, grant) =>
            {
                lock (this.allowed)
                    return this.allowed.Contains((phone, grant));
            }
        });
        await this.server.StartAsync();
        this.origin = $"http://127.0.0.1:{this.server.Port}";
        this.http = new HttpClient { BaseAddress = new Uri(this.origin + "/"), Timeout = Timeout.InfiniteTimeSpan };
    }

    public async ValueTask DisposeAsync()
    {
        this.http.Dispose();
        await this.server.DisposeAsync();
    }

    static string Route(string what, string? session = null)
        => DeckRoutes.Module("fake") + what + (session == null ? "" : $"?{DeckRoutes.SessionQuery}={session}");

    HttpRequestMessage Request(HttpMethod method, string path, string? token, bool withOrigin = true)
    {
        var request = new HttpRequestMessage(method, path);
        if (token != null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (withOrigin)
            request.Headers.TryAddWithoutValidation("Origin", this.origin);
        return request;
    }

    async Task<HttpResponseMessage> OpenAsync(string? token, bool withOrigin = true)
    {
        using var request = this.Request(HttpMethod.Post, Route(DeckRoutes.OpenSegment), token, withOrigin);
        return await this.http.SendAsync(request);
    }

    async Task<string> SessionAsync(string token)
    {
        var response = await this.OpenAsync(token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync(DeckJson.Default.ModuleSession))!.Session;
    }

    async Task<HttpStatusCode> SendAsync(string token, string session, string body)
    {
        using var request = this.Request(HttpMethod.Post, Route(DeckRoutes.SendSegment, session), token);
        request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        return (await this.http.SendAsync(request)).StatusCode;
    }

    static string Frames(params string[] ts) => "[" + String.Join(",", ts.Select(t => JsonSerializer.Serialize(new SocketAuth(t), DeckJson.Default.SocketAuth))) + "]";

    async Task<Stream> StreamAsync(string token, string session)
    {
        var request = this.Request(HttpMethod.Get, Route(DeckRoutes.StreamSegment, session), token, withOrigin: false);
        var response = await this.http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
        return await response.Content.ReadAsStreamAsync();
    }

    async Task<(string Token, string DeviceId)> PairAsync() => await this.server.PairAsync(this.http);

    // ---- The conversation ----------------------------------------------------------------------

    [Fact]
    public async Task AModuleRunsForAPhoneOverHttpFramesBothWaysInOrder()
    {
        var (token, deviceId) = await this.PairAsync();
        var session = await this.SessionAsync(token);
        await using var stream = await this.StreamAsync(token, session);
        var events = new EventReader(stream);

        var hello = await events.NextAsync();
        Assert.Equal("hello", Parse(hello.Data).T);
        Assert.Equal([deviceId], this.fake.Met);

        // Several POSTs, several frames each: echoed in the order they were sent.
        Assert.Equal(HttpStatusCode.NoContent, await this.SendAsync(token, session, Frames("a", "b", "c")));
        Assert.Equal(HttpStatusCode.NoContent, await this.SendAsync(token, session, Frames("d")));
        Assert.Equal(HttpStatusCode.NoContent, await this.SendAsync(token, session, Frames("e", "f")));
        var echoed = new List<string?>();
        for (var i = 0; i < 6; i++)
            echoed.Add(Parse((await events.NextAsync()).Data).Token);
        Assert.Equal(["a", "b", "c", "d", "e", "f"], echoed);
    }

    [Fact]
    public async Task AStreamThatDropsIsPickedUpWithinTheGraceAndTheSessionEndsWithoutOne()
    {
        var (token, _) = await this.PairAsync();
        var session = await this.SessionAsync(token);
        var first = await this.StreamAsync(token, session);
        Assert.Equal("hello", Parse((await new EventReader(first).NextAsync()).Data).T);
        await first.DisposeAsync();

        // A new stream, the same session: what's sent now comes down it.
        await using var again = await this.StreamAsync(token, session);
        Assert.Equal(HttpStatusCode.NoContent, await this.SendAsync(token, session, Frames("x")));
        Assert.Equal("x", Parse((await new EventReader(again).NextAsync()).Data).Token);
        Assert.Equal(1, this.server.FallbackSessions);
        Assert.Equal(0, this.fake.Closed);
    }

    [Fact]
    public async Task ASessionNobodyStreamsEndsAndIsForgotten()
    {
        var (token, _) = await this.PairAsync();
        var session = await this.SessionAsync(token);
        await TestPairing.WaitFor(() => this.fake.Met.Count == 1);
        Assert.Equal(1, this.server.FallbackSessions);

        this.time.Advance(DeckServer.SessionIdle + TimeSpan.FromSeconds(1));
        await TestPairing.WaitFor(() => this.server.FallbackSessions == 0);
        Assert.Equal(1, this.fake.Closed);
        Assert.Equal(HttpStatusCode.Gone, await this.SendAsync(token, session, Frames("late")));
    }

    [Fact]
    public async Task ThePageGoingEndsTheSessionAtOnce()
    {
        var (token, _) = await this.PairAsync();
        var session = await this.SessionAsync(token);
        await TestPairing.WaitFor(() => this.fake.Met.Count == 1);

        using var hangUp = this.Request(HttpMethod.Delete, Route(DeckRoutes.StreamSegment, session), token);
        Assert.Equal(HttpStatusCode.NoContent, (await this.http.SendAsync(hangUp)).StatusCode);
        await TestPairing.WaitFor(() => this.fake.Closed == 1 && this.server.FallbackSessions == 0);
    }

    // ---- The checks ----------------------------------------------------------------------------

    [Fact]
    public async Task OpeningNeedsTheTokenTheOriginAModuleThatsShownAndItsGrant()
    {
        var (token, deviceId) = await this.PairAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await this.OpenAsync(null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await this.OpenAsync("not-a-token")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await this.OpenAsync(token, withOrigin: false)).StatusCode);

        using (var nothing = this.Request(HttpMethod.Post, DeckRoutes.Module("nothing") + DeckRoutes.OpenSegment, token))
            Assert.Equal(HttpStatusCode.NotFound, (await this.http.SendAsync(nothing)).StatusCode);

        this.fake.Grant = "draw";
        Assert.Equal(HttpStatusCode.Forbidden, (await this.OpenAsync(token)).StatusCode);
        lock (this.allowed)
            this.allowed.Add((deviceId, "draw"));
        Assert.Equal(HttpStatusCode.OK, (await this.OpenAsync(token)).StatusCode);

        this.server.Options.HiddenPages = ["fake"];
        this.server.RefreshPages();
        Assert.Equal(HttpStatusCode.NotFound, (await this.OpenAsync(token)).StatusCode);
    }

    [Fact]
    public async Task ASessionIsOnlyEverItsOwnPhones()
    {
        var (token, _) = await this.PairAsync("Ana");
        var (other, _) = await this.PairAsync("Ben");
        var session = await this.SessionAsync(token);

        Assert.Equal(HttpStatusCode.Gone, await this.SendAsync(other, session, Frames("x")));
        Assert.Equal(HttpStatusCode.Gone, await this.SendAsync(token, "0123456789abcdef0123456789abcdef", Frames("x")));
        using var stream = this.Request(HttpMethod.Get, Route(DeckRoutes.StreamSegment, session), other, withOrigin: false);
        Assert.Equal(HttpStatusCode.Gone, (await this.http.SendAsync(stream)).StatusCode);
    }

    [Fact]
    public async Task AFrameOverTheLimitEndsTheSessionAsTheSocketWouldAndABadBodyIsRefused()
    {
        var (token, _) = await this.PairAsync();
        var session = await this.SessionAsync(token);
        await using var stream = await this.StreamAsync(token, session);
        var events = new EventReader(stream);
        await events.NextAsync();

        Assert.Equal(HttpStatusCode.BadRequest, await this.SendAsync(token, session, "{\"t\":\"not-an-array\"}"));
        var tooMany = Frames([.. Enumerable.Range(0, DeckSockets.MaxBatch + 1).Select(i => "f")]);
        Assert.Equal(HttpStatusCode.BadRequest, await this.SendAsync(token, session, tooMany));

        // The fake's limit is 1 KB a frame.
        var big = Frames("ok", new string('x', 2000));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, await this.SendAsync(token, session, big));
        var close = await events.NextAsync();
        Assert.Equal(DeckSockets.CloseEvent, close.Event);
        Assert.Equal(DeckSockets.TooBigCode.ToString(), close.Data);
        await TestPairing.WaitFor(() => this.fake.Closed == 1);
    }

    // ---- Ending it from here -------------------------------------------------------------------

    [Theory]
    [InlineData("revoke", DeckSockets.UnpairedCode)]
    [InlineData("hide", DeckSockets.GoneCode)]
    [InlineData("deny", DeckSockets.DeniedCode)]
    [InlineData("stop", 1001)]
    public async Task TheStreamEndsWithTheSocketsCloseCode(string how, int code)
    {
        var (token, deviceId) = await this.PairAsync();
        this.fake.Grant = "draw";
        lock (this.allowed)
            this.allowed.Add((deviceId, "draw"));
        var session = await this.SessionAsync(token);
        await using var stream = await this.StreamAsync(token, session);
        var events = new EventReader(stream);
        await events.NextAsync();

        switch (how)
        {
            case "revoke":
                this.server.Revoke(deviceId);
                break;
            case "hide":
                this.server.Options.HiddenPages = ["fake"];
                this.server.RefreshPages();
                break;
            case "deny":
                lock (this.allowed)
                    this.allowed.Clear();
                this.server.RefreshGrants();
                break;
            default:
                await this.server.StopAsync();
                break;
        }

        var close = await events.NextAsync();
        Assert.Equal(DeckSockets.CloseEvent, close.Event);
        Assert.Equal(code.ToString(), close.Data);
        await TestPairing.WaitFor(() => this.fake.Closed == 1);
        await TestPairing.WaitFor(() => this.server.FallbackSessions == 0);
    }

    static SocketAuth Parse(string data) => JsonSerializer.Deserialize(data, DeckJson.Default.SocketAuth)!;

    async Task<(string Token, string DeviceId)> PairAsync(string name) => await this.server.PairAsync(this.http, name);

    /// <summary>An event stream read event by event, as a browser would: comments skipped, each event's name and data.</summary>
    sealed class EventReader(Stream stream)
    {
        readonly StreamReader reader = new(stream, Encoding.UTF8);

        public async Task<(string Event, string Data)> NextAsync()
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var name = "message";
            var data = new StringBuilder();
            while (await this.reader.ReadLineAsync(timeout.Token) is { } line)
            {
                if (line.Length == 0)
                {
                    if (data.Length > 0)
                        return (name, data.ToString());
                    name = "message";
                }
                else if (line.StartsWith("event:", StringComparison.Ordinal))
                {
                    name = line[6..].Trim();
                }
                else if (line.StartsWith("data:", StringComparison.Ordinal))
                {
                    if (data.Length > 0)
                        data.Append('\n');
                    data.Append(line[5..].TrimStart());
                }
            }
            throw new EndOfStreamException("The stream ended.");
        }
    }
}

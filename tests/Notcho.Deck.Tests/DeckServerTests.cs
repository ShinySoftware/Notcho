using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Microsoft.Extensions.Time.Testing;
using Notcho.Deck.Server;

namespace Notcho.Deck.Tests;

/// <summary>A deck with one key that runs, one that's turned off, and one dial.</summary>
sealed class FakeHost : IDeckHost
{
    public readonly List<string> Pressed = [];
    public readonly List<double> DialValues = [];
    public readonly List<int> DialTurns = [];
    public TimeSpan DialDelay = TimeSpan.Zero;

    public event EventHandler<DeckHostEvent>? Changed;

    public void Raise(DeckHostEvent e) => this.Changed?.Invoke(this, e);

    public DeckView Snapshot()
    {
        var face = new ResolvedFace("play", null, "#FFFFFF", "#1C1C1E", "Play");
        var key = new KeyView("play", KeyKind.Action, null, face, null, face, null, false, true, false, null, "Play");
        return new DeckView(5, 3, 1, "root", [new FolderView("root", "Deck", null, [key], [])], "Test", 1);
    }

    public Task<PressResult> PressAsync(string id, string deviceId, CancellationToken cancellationToken)
    {
        this.Pressed.Add(id);
        return Task.FromResult(id switch
        {
            "play" => PressResult.Ok,
            "script" => new PressResult(PressStatus.Disabled, "Scripts are off."),
            _ => PressResult.NotFound
        });
    }

    public async Task<PressResult> SetDialAsync(string dialId, double value, string deviceId, CancellationToken cancellationToken)
    {
        if (dialId != "volume")
            return PressResult.NotFound;
        await Task.Delay(this.DialDelay, cancellationToken);
        lock (this.DialValues)
            this.DialValues.Add(Math.Clamp(value, 0, 100));
        return PressResult.Ok;
    }

    public async Task<PressResult> TurnDialAsync(string dialId, int notches, string deviceId, CancellationToken cancellationToken)
    {
        if (dialId != "jog")
            return PressResult.NotFound;
        await Task.Delay(this.DialDelay, cancellationToken);
        lock (this.DialTurns)
            this.DialTurns.Add(notches);
        return PressResult.Ok;
    }

    public ImageResponse? Image(string imageId) => imageId == "img" ? new ImageResponse("image/png", "AAAA") : null;
}

public sealed class DeckServerTests : IAsyncLifetime
{
    readonly FakeHost host = new();
    readonly MemoryDeviceStore store = new();
    readonly FakeTimeProvider time = new(DateTimeOffset.Parse("2026-11-30T12:00:00Z"));
    DeckServer server = null!;
    HttpClient http = null!;

    public async ValueTask InitializeAsync()
    {
        this.server = new DeckServer(this.host, this.store, new DeckServerOptions
        {
            Port = 0,
            Address = IPAddress.Loopback,
            ComputerName = "Test",
            Time = this.time,
            PairAttemptsPerMinute = 50
        });
        await this.server.StartAsync();
        Assert.Equal(DeckServerStatus.Running, this.server.Status);
        this.http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{this.server.Port}/") };
    }

    public async ValueTask DisposeAsync()
    {
        this.http.Dispose();
        await this.server.DisposeAsync();
    }

    async Task<string> PairAsync()
    {
        var response = await this.http.PostAsJsonAsync(DeckRoutes.Pair, new PairRequest(this.server.Pairing.Code!, "Test phone"), DeckJson.Default.PairRequest);
        response.EnsureSuccessStatusCode();
        var paired = await response.Content.ReadFromJsonAsync(DeckJson.Default.PairResponse);
        return paired!.Token;
    }

    HttpRequestMessage Authed(HttpMethod method, string path, string token)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return request;
    }

    [Fact]
    public async Task A_wrong_code_is_refused()
    {
        var response = await this.http.PostAsJsonAsync(DeckRoutes.Pair, new PairRequest("000000" == this.server.Pairing.Code ? "111111" : "000000", "x"), DeckJson.Default.PairRequest);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(this.server.Devices);
    }

    [Fact]
    public async Task Pairing_issues_a_token_keeps_only_its_hash_and_uses_up_the_code()
    {
        var code = this.server.Pairing.Code;
        var token = await this.PairAsync();

        var device = Assert.Single(this.store.Load());
        Assert.Equal("Test phone", device.Name);
        Assert.DoesNotContain(token, device.TokenHash);
        Assert.NotEqual(code, this.server.Pairing.Code);
    }

    [Fact]
    public async Task A_paired_device_reads_the_other_computers_and_no_one_else_does()
    {
        this.server.Options.OtherComputers = () => [new DeckComputer("Studio", "http://192.168.1.20:47800/")];
        Assert.Equal(HttpStatusCode.Unauthorized, (await this.http.GetAsync(DeckRoutes.Computers)).StatusCode);

        var token = await this.PairAsync();
        using var response = await this.http.SendAsync(this.Authed(HttpMethod.Get, DeckRoutes.Computers, token));
        response.EnsureSuccessStatusCode();
        var computers = await response.Content.ReadFromJsonAsync(DeckJson.Default.DeckComputerArray);
        Assert.Equal("Studio", Assert.Single(computers!).Name);
    }

    [Fact]
    public async Task The_api_needs_a_token()
    {
        var response = await this.http.GetAsync(DeckRoutes.Deck);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task A_paired_device_reads_the_deck_and_presses_keys()
    {
        var token = await this.PairAsync();

        using var deck = await this.http.SendAsync(this.Authed(HttpMethod.Get, DeckRoutes.Deck, token));
        var view = await deck.Content.ReadFromJsonAsync(DeckJson.Default.DeckView);
        Assert.Equal("Test", view!.ComputerName);

        using var pressed = await this.http.SendAsync(this.Authed(HttpMethod.Post, DeckRoutes.Press("play"), token));
        Assert.Equal(HttpStatusCode.NoContent, pressed.StatusCode);
        Assert.Equal(["play"], this.host.Pressed);

        using var missing = await this.http.SendAsync(this.Authed(HttpMethod.Post, DeckRoutes.Press("nope"), token));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        using var off = await this.http.SendAsync(this.Authed(HttpMethod.Post, DeckRoutes.Press("script"), token));
        Assert.Equal(HttpStatusCode.Conflict, off.StatusCode);
    }

    [Fact]
    public async Task A_dial_needs_a_finite_number()
    {
        var token = await this.PairAsync();
        var request = this.Authed(HttpMethod.Post, DeckRoutes.Dial("volume"), token);
        request.Content = new StringContent("{\"value\":\"loud\"}", Encoding.UTF8, "application/json");

        using var response = await this.http.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task A_burst_of_dial_values_is_coalesced_and_the_last_one_wins()
    {
        var token = await this.PairAsync();
        this.host.DialDelay = TimeSpan.FromMilliseconds(80);

        var sends = Enumerable.Range(1, 20).Select(async i =>
        {
            var request = this.Authed(HttpMethod.Post, DeckRoutes.Dial("volume"), token);
            request.Content = JsonContent.Create(new DialRequest(i * 5), DeckJson.Default.DialRequest);
            await Task.Delay(i * 5);
            using var response = await this.http.SendAsync(request);
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        });
        await Task.WhenAll(sends);

        lock (this.host.DialValues)
        {
            Assert.True(this.host.DialValues.Count < 20, $"{this.host.DialValues.Count} sets for 20 values");
            Assert.Equal(100, this.host.DialValues[^1]);
        }
    }

    [Fact]
    public async Task A_fast_spin_of_a_jog_wheel_adds_up_into_a_few_turns()
    {
        var token = await this.PairAsync();
        this.host.DialDelay = TimeSpan.FromMilliseconds(80);

        // Ten notches forward and three back, sent as fast as a thumb spins.
        var sends = Enumerable.Range(1, 13).Select(async i =>
        {
            var request = this.Authed(HttpMethod.Post, DeckRoutes.Dial("jog"), token);
            request.Content = JsonContent.Create(new DialRequest(Turn: i <= 10 ? 1 : -1), DeckJson.Default.DialRequest);
            await Task.Delay(i * 5);
            using var response = await this.http.SendAsync(request);
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        });
        await Task.WhenAll(sends);

        lock (this.host.DialTurns)
        {
            Assert.True(this.host.DialTurns.Count < 13, $"{this.host.DialTurns.Count} turns for 13 notches");
            Assert.Equal(7, this.host.DialTurns.Sum());
        }
        Assert.Empty(this.host.DialValues);
    }

    [Fact]
    public async Task A_dial_value_from_a_phone_from_before_is_still_a_value()
    {
        var token = await this.PairAsync();
        var request = this.Authed(HttpMethod.Post, DeckRoutes.Dial("volume"), token);
        request.Content = new StringContent("{\"value\":40}", Encoding.UTF8, "application/json");

        using var response = await this.http.SendAsync(request);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal([40d], this.host.DialValues);
        Assert.Empty(this.host.DialTurns);
    }

    [Fact]
    public async Task A_dial_turn_is_a_turn_not_a_value()
    {
        var token = await this.PairAsync();
        var request = this.Authed(HttpMethod.Post, DeckRoutes.Dial("jog"), token);
        request.Content = new StringContent("{\"turn\":-4}", Encoding.UTF8, "application/json");

        using var response = await this.http.SendAsync(request);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal([-4], this.host.DialTurns);
        Assert.Empty(this.host.DialValues);
    }

    [Fact]
    public async Task A_revoked_device_is_refused()
    {
        var token = await this.PairAsync();
        this.server.Revoke(this.server.Devices[0].Id);

        using var response = await this.http.SendAsync(this.Authed(HttpMethod.Get, DeckRoutes.Deck, token));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Changes_reach_an_open_event_stream()
    {
        var token = await this.PairAsync();
        var request = this.Authed(HttpMethod.Get, DeckRoutes.Events, token);
        using var response = await this.http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync());

        // The hello comes first; once it's in, the connection is registered.
        Assert.Equal("hello", await ReadEventLineAsync(reader));
        Assert.Single(this.server.ConnectedDeviceIds);

        this.host.Raise(new DeckHostEvent(State: new StateEvent("play", true, true, null)));

        Assert.Equal("state", await ReadEventLineAsync(reader));
        var data = await reader.ReadLineAsync();
        Assert.Contains("\"isActive\":true", data);
    }

    /// <summary>The next event's name.</summary>
    static async Task<string?> ReadEventLineAsync(StreamReader reader)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var line = await reader.ReadLineAsync(timeout.Token);
        while (line != null && !line.StartsWith("event:", StringComparison.Ordinal))
            line = await reader.ReadLineAsync(timeout.Token);
        return line?[6..].Trim();
    }

    [Fact]
    public async Task Images_come_back_as_json()
    {
        var token = await this.PairAsync();

        using var response = await this.http.SendAsync(this.Authed(HttpMethod.Get, DeckRoutes.Image("img"), token));
        var image = await response.Content.ReadFromJsonAsync(DeckJson.Default.ImageResponse);

        Assert.Equal("image/png", image!.ContentType);
    }

    [Fact]
    public async Task The_phone_app_is_served_with_a_strict_content_security_policy()
    {
        using var response = await this.http.GetAsync("/");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Notcho Deck", html);
        Assert.Contains("default-src 'self'", response.Headers.GetValues("Content-Security-Policy").Single());

        // Never cached for good: an update must reach a phone that loaded an older deck.
        using var framework = await this.http.GetAsync("/_framework/blazor.webassembly.js");
        Assert.Equal(HttpStatusCode.OK, framework.StatusCode);
        Assert.True(framework.Headers.CacheControl?.NoCache, framework.Headers.CacheControl?.ToString());
    }
}

public class DeckPairingTests
{
    [Fact]
    public void A_code_works_once()
    {
        using var pairing = new DeckPairing(new FakeTimeProvider());
        pairing.Start();
        var code = pairing.Code;

        Assert.True(pairing.TryUse(code));
        Assert.False(pairing.TryUse(code));
    }

    [Fact]
    public void An_expired_code_is_refused_and_replaced()
    {
        var time = new FakeTimeProvider();
        using var pairing = new DeckPairing(time);
        pairing.Start();
        var code = pairing.Code;

        time.Advance(DeckPairing.Lifetime + TimeSpan.FromSeconds(1));

        Assert.False(pairing.TryUse(code));
        Assert.NotEqual(code, pairing.Code);
    }

    [Fact]
    public void Too_many_wrong_codes_replace_it()
    {
        using var pairing = new DeckPairing(new FakeTimeProvider());
        pairing.Start();
        var code = pairing.Code!;
        var wrong = code == "123456" ? "654321" : "123456";

        for (var i = 0; i < DeckPairing.MaxFailures; i++)
            pairing.TryUse(wrong);

        Assert.False(pairing.TryUse(code));
    }

    [Fact]
    public void Off_means_no_code()
    {
        using var pairing = new DeckPairing(new FakeTimeProvider());
        pairing.Start();
        pairing.Stop();

        Assert.Null(pairing.Code);
        Assert.False(pairing.TryUse("000000"));
    }
}

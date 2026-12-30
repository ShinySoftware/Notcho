using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.Time.Testing;
using Notcho.Deck.Server;

namespace Notcho.Deck.Tests;

public sealed class DeckServerTests : IAsyncLifetime
{
    readonly MemoryDeviceStore store = new();
    readonly FakeTimeProvider time = new(DateTimeOffset.Parse("2026-11-30T12:00:00Z"));
    DeckServer server = null!;
    HttpClient http = null!;

    public async ValueTask InitializeAsync()
    {
        this.server = new DeckServer(this.store, new DeckServerOptions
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
        var response = await this.http.GetAsync(DeckRoutes.Hello);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task A_paired_device_is_told_the_computers_name()
    {
        var token = await this.PairAsync();

        using var response = await this.http.SendAsync(this.Authed(HttpMethod.Get, DeckRoutes.Hello, token));
        response.EnsureSuccessStatusCode();
        var hello = await response.Content.ReadFromJsonAsync(DeckJson.Default.DeckHello);

        Assert.Equal("Test", hello!.ComputerName);
    }

    [Fact]
    public async Task A_revoked_device_is_refused()
    {
        var token = await this.PairAsync();
        this.server.Revoke(this.server.Devices[0].Id);

        using var response = await this.http.SendAsync(this.Authed(HttpMethod.Get, DeckRoutes.Hello, token));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task An_open_event_stream_says_hello_and_counts_the_phone()
    {
        var token = await this.PairAsync();
        var request = this.Authed(HttpMethod.Get, DeckRoutes.Events, token);
        using var response = await this.http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync());

        // The hello comes first; once it's in, the connection is registered.
        Assert.Equal("hello", await ReadEventLineAsync(reader));
        Assert.Single(this.server.ConnectedDeviceIds);

        // Removed, the phone is told so on the stream before it closes.
        this.server.Revoke(this.server.Devices[0].Id);
        Assert.Equal("revoked", await ReadEventLineAsync(reader));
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

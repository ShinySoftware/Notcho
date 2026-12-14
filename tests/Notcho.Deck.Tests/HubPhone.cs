using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Notcho.Deck.Server;
using Shiny.UniversalHubs;

namespace Notcho.Deck.Tests;

/// <summary>
/// A phone on a hub module, through the real Deck server: Shiny.UniversalHubs' HTTP client by address, with the token in
/// the handshake as the phone app sends it, and the page's Origin on the upgrade as a browser would (or none, to be refused).
/// Or over the hub without WebSockets (Server-Sent Events down, POSTs up), as a phone whose browser won't open the
/// WebSocket falls back to.
/// </summary>
sealed class HubPhone<T> : IAsyncDisposable where T : class
{
    readonly ServiceProvider services;

    HubPhone(string hub, string? origin, bool sse)
    {
        var services = new ServiceCollection();
        services.AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance);
        services.AddSingleton(typeof(ILogger<>), typeof(Logger<>));
        void Configure(HttpClientTransportOptions h)
        {
            // A browser always sends the page's Origin on an upgrade and a POST; .NET doesn't, so it's added here.
            if (origin != null)
                h.MessageHandlerFactory = () => new OriginHandler(origin);
        }
        if (sse)
            services.AddUniversalHubClient<T>(hub, o => o.UseHttpSse(configure: Configure));
        else
            services.AddUniversalHubClient<T>(hub, o => o.UseHttp(configure: Configure));
        this.services = services.BuildServiceProvider();
        this.Client = this.services.GetRequiredService<IUniversalHubClient<T>>();
        this.Client.Disconnected += (_, disconnect) => this.Ended.TrySetResult(disconnect);
    }

    public IUniversalHubClient<T> Client { get; }

    public T Hub => this.Client.Hub;

    /// <summary>How the connection ended, once it has.</summary>
    public TaskCompletionSource<HubDisconnect> Ended { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>A phone that hasn't connected yet: subscribe to its hub's events, then <see cref="ConnectAsync(DeckServer, string?)"/>.</summary>
    /// <param name="sse">Over the hub's event stream rather than its WebSocket.</param>
    public static HubPhone<T> For(string hub, DeckServer server, bool origin = true, bool sse = false)
        => new(hub, origin ? $"http://127.0.0.1:{server.Port}" : null, sse);

    public Task ConnectAsync(DeckServer server, string? token)
    {
        var properties = token == null ? null : new Dictionary<string, string> { [DeckHubs.Token] = token };
        return this.Client.Connect(HttpHubHost.FromUrl(new Uri($"http://127.0.0.1:{server.Port}/"), DeckHubs.BasePath), new HubConnectOptions("Phone", Properties: properties), TestContext.Current.CancellationToken);
    }

    /// <summary>Connected, or the test fails.</summary>
    public static async Task<HubPhone<T>> ConnectedAsync(string hub, DeckServer server, string token)
    {
        var phone = For(hub, server);
        await phone.ConnectAsync(server, token);
        return phone;
    }

    /// <summary>Turned away: the exception the connect threw.</summary>
    public async Task<HubException> RefusedAsync(DeckServer server, string? token)
        => await Assert.ThrowsAnyAsync<HubException>(() => this.ConnectAsync(server, token));

    /// <summary>The disconnect, within ten seconds.</summary>
    public Task<HubDisconnect> EndedAsync() => this.Ended.Task.WaitAsync(TimeSpan.FromSeconds(10));

    public async ValueTask DisposeAsync()
    {
        try
        {
            await this.Client.Disconnect();
        }
        catch (Exception)
        {
            // Never connected, or already gone.
        }
        await this.services.DisposeAsync();
    }

    sealed class OriginHandler(string origin) : DelegatingHandler(new SocketsHttpHandler())
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.TryAddWithoutValidation("Origin", origin);
            return base.SendAsync(request, cancellationToken);
        }
    }
}

/// <summary>Pairing a phone with a test's server, over HTTP as the phone app does.</summary>
static class TestPairing
{
    public static async Task<(string Token, string DeviceId)> PairAsync(this DeckServer server, HttpClient http, string name = "Phone")
    {
        var response = await http.PostAsJsonAsync(DeckRoutes.Pair, new PairRequest(server.Pairing.Code!, name), DeckJson.Default.PairRequest);
        response.EnsureSuccessStatusCode();
        var paired = (await response.Content.ReadFromJsonAsync(DeckJson.Default.PairResponse))!;
        return (paired.Token, paired.DeviceId);
    }

    public static async Task WaitFor(Func<bool> condition)
    {
        for (var i = 0; i < 250 && !condition(); i++)
            await Task.Delay(20);
        Assert.True(condition());
    }
}

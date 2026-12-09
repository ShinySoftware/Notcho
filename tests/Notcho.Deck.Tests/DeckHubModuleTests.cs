using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Notcho.Deck.Modules;
using Notcho.Deck.Server;
using Shiny.UniversalHubs;

namespace Notcho.Deck.Tests;

/// <summary>The fake hub module's contract: who the computer says the phone is, and an echo pushed back.</summary>
[UniversalHubContract]
public interface IEchoHub
{
    /// <summary>The connection's user, which the Deck server sets from the token.</summary>
    Task<string?> Device();

    Task Shout(string text);

    event Action<string> Said;
}

/// <summary>A hub module with nothing behind it, for the server's checks: shown or not, and the phones its hub met.</summary>
public sealed class FakeHubModule : IDeckHubModule
{
    readonly List<string> met = [];
    bool shown = true;

    public FakeHubModule(string id)
    {
        this.Id = id;
        this.Hub = DeckHub.For<EchoHub>(services => services.AddSingleton(this));
    }

    public string Id { get; }

    public DeckPageInfo Info => new("Echo", "star");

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

    public DeckHub Hub { get; }

    /// <summary>The devices its hub heard from, in order.</summary>
    public IReadOnlyList<string> Met
    {
        get
        {
            lock (this.met)
                return this.met.ToList();
        }
    }

    internal void Meet(string? deviceId)
    {
        lock (this.met)
            this.met.Add(deviceId ?? "");
    }
}

public sealed class EchoHub(FakeHubModule module) : UniversalHub<IEchoHub>
{
    public override Task OnConnectedAsync(HubConnection connection)
    {
        module.Meet(connection.UserId);
        return Task.CompletedTask;
    }

    public Task<string?> Device() => Task.FromResult(this.Context.UserId);

    public Task Shout(string text) => this.Clients.Caller.Said(text);
}

/// <summary>
/// The Deck server's checks around a hub module, as they are around a socket module: the Origin on the upgrade, the token
/// (in the handshake) before the hub hears of the phone, the device as the connection's user, and revoking, hiding and
/// stopping closing the connections.
/// </summary>
public sealed class DeckHubModuleTests : IAsyncLifetime
{
    readonly FakeHost host = new();
    readonly FakeHubModule echo = new("echo");
    readonly FakeModule socket = new("fake");
    readonly MemoryDeviceStore store = new();
    readonly FakeTimeProvider time = new(DateTimeOffset.Parse("2026-12-08T12:00:00Z"));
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
            PairAttemptsPerMinute = 50,
            Pages = [this.echo, this.socket]
        });
        await this.server.StartAsync();
        this.http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{this.server.Port}/") };
    }

    public async ValueTask DisposeAsync()
    {
        this.http.Dispose();
        await this.server.DisposeAsync();
    }

    HubPhone<IEchoHub> Phone(bool origin = true) => HubPhone<IEchoHub>.For(this.echo.Id, this.server, origin);

    [Fact]
    public async Task APairedPhoneIsInAsItsDevice()
    {
        var (token, deviceId) = await this.server.PairAsync(this.http);
        await using var phone = this.Phone();
        var said = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        phone.Hub.Said += text => said.TrySetResult(text);
        await phone.ConnectAsync(this.server, token);

        Assert.Equal(deviceId, await phone.Hub.Device());
        await phone.Hub.Shout("hello");
        Assert.Equal("hello", await said.Task.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal([deviceId], this.echo.Met);
        Assert.Equal(1, this.server.HubConnections);
    }

    [Fact]
    public async Task AWrongOrMissingTokenIsTurnedAwayBeforeTheHub()
    {
        await this.server.PairAsync(this.http);
        await using var phone = this.Phone();
        Assert.EndsWith(DeckHubs.Unpaired, (await phone.RefusedAsync(this.server, "not-a-token")).Message);
        Assert.EndsWith(DeckHubs.Unpaired, (await phone.RefusedAsync(this.server, null)).Message);
        Assert.EndsWith(DeckHubs.Unpaired, (await phone.RefusedAsync(this.server, "")).Message);
        Assert.Empty(this.echo.Met);
    }

    [Fact]
    public async Task AnUpgradeFromAnotherPageIsRefused()
    {
        var (token, _) = await this.server.PairAsync(this.http);
        await using var phone = this.Phone(origin: false);
        var refused = await phone.RefusedAsync(this.server, token);
        Assert.Contains("403", refused.ToString());
        Assert.Empty(this.echo.Met);

        // Not an upgrade at all.
        Assert.Equal(HttpStatusCode.BadRequest, (await this.http.GetAsync(DeckRoutes.Module(this.echo.Id))).StatusCode);
    }

    [Fact]
    public async Task HidingThePageClosesItsPhonesAsGoneAndTurnsNewOnesAway()
    {
        var (token, _) = await this.server.PairAsync(this.http);
        await using var phone = await HubPhone<IEchoHub>.ConnectedAsync(this.echo.Id, this.server, token);

        this.server.Options.HiddenPages = [this.echo.Id];
        this.server.RefreshPages();
        Assert.Equal(DeckHubs.Gone, (await phone.EndedAsync()).Message);

        await using var again = this.Phone();
        Assert.EndsWith(DeckHubs.Gone, (await again.RefusedAsync(this.server, token)).Message);

        // Shown again (here by the module itself coming back): phones get in again.
        this.server.Options.HiddenPages = [];
        this.server.RefreshPages();
        await using var back = await HubPhone<IEchoHub>.ConnectedAsync(this.echo.Id, this.server, token);
        Assert.NotNull(await back.Hub.Device());
    }

    [Fact]
    public async Task AModuleThatCantShowClosesItsPhones()
    {
        var (token, _) = await this.server.PairAsync(this.http);
        await using var phone = await HubPhone<IEchoHub>.ConnectedAsync(this.echo.Id, this.server, token);

        this.echo.IsShown = false;
        Assert.Equal(DeckHubs.Gone, (await phone.EndedAsync()).Message);
    }

    [Fact]
    public async Task RevokingClosesOnlyThatPhone()
    {
        var (token, deviceId) = await this.server.PairAsync(this.http, "Phone");
        var (otherToken, otherId) = await this.server.PairAsync(this.http, "Tablet");
        await using var phone = await HubPhone<IEchoHub>.ConnectedAsync(this.echo.Id, this.server, token);
        await using var other = await HubPhone<IEchoHub>.ConnectedAsync(this.echo.Id, this.server, otherToken);

        this.server.Revoke(deviceId);
        Assert.Equal(DeckHubs.Unpaired, (await phone.EndedAsync()).Message);
        Assert.Equal(otherId, await other.Hub.Device());
        Assert.False(other.Ended.Task.IsCompleted);

        // Its token is no good now.
        await using var again = this.Phone();
        Assert.EndsWith(DeckHubs.Unpaired, (await again.RefusedAsync(this.server, token)).Message);
    }

    [Fact]
    public async Task StoppingTheServerClosesThem()
    {
        var (token, _) = await this.server.PairAsync(this.http);
        await using var phone = await HubPhone<IEchoHub>.ConnectedAsync(this.echo.Id, this.server, token);

        await this.server.StopAsync();
        await phone.EndedAsync();
        Assert.Equal(0, this.server.HubConnections);
    }

    [Fact]
    public async Task HubAndSocketModulesShareThePageList()
    {
        var (token, _) = await this.server.PairAsync(this.http);
        var request = new HttpRequestMessage(HttpMethod.Get, DeckRoutes.Pages);
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        var pages = await (await this.http.SendAsync(request)).Content.ReadAsStringAsync();
        Assert.Contains("\"echo\"", pages);
        Assert.Contains("\"fake\"", pages);
    }
}

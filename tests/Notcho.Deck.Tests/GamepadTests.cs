using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Notcho.Deck.Server;
using Notcho.Services.Deck;

namespace Notcho.Deck.Tests;

public sealed class GamepadStateTests
{
    [Fact]
    public void KeepsEveryValueToItsRange()
    {
        var frame = new GamepadFrame(GamepadMessages.Pad, B: 0xFFFFFFFF, A: [2, -3, Double.NaN, 0.5, -1, 7]);
        var state = GamepadState.From(frame);

        Assert.Equal((1u << GamepadButtons.Count) - 1, state.Buttons);
        Assert.Equal(1, state.LeftX);
        Assert.Equal(-1, state.LeftY);
        Assert.Equal(0, state.RightX);
        Assert.Equal(0.5, state.RightY);
        Assert.Equal(1, state.LeftTrigger);
        Assert.Equal(1, state.RightTrigger);
    }

    [Fact]
    public void ATriggerHeldWithNoValueIsAllTheWayIn()
    {
        var state = GamepadState.From(new GamepadFrame(GamepadMessages.Pad, B: 1u << GamepadButtons.RightTrigger));
        Assert.Equal(1, state.RightTrigger);
        Assert.Equal(0, state.LeftTrigger);
    }
}

public sealed class GamepadKeyMapTests
{
    [Fact]
    public void ReadsAMapAndSkipsWhatItCant()
    {
        var map = GamepadKeyMap.Parse("a=X, b=Z, start=Enter, nonsense, up=Up, warp=Q, x=NoSuchKey");

        Assert.Equal("KeyX", map.KeyFor(GamepadButtons.A)?.Code);
        Assert.Equal("KeyZ", map.KeyFor(GamepadButtons.B)?.Code);
        Assert.Equal("Enter", map.KeyFor(GamepadButtons.Start)?.Code);
        Assert.Equal("ArrowUp", map.KeyFor(GamepadButtons.Up)?.Code);
        Assert.Null(map.KeyFor(GamepadButtons.X));
    }

    [Fact]
    public void BothDefaultMapsAreWhole()
    {
        var one = GamepadKeyMap.Parse(GamepadKeyMap.Player1);
        var two = GamepadKeyMap.Parse(GamepadKeyMap.Player2);
        foreach (var button in new[] { GamepadButtons.Up, GamepadButtons.Down, GamepadButtons.Left, GamepadButtons.Right, GamepadButtons.A, GamepadButtons.B, GamepadButtons.Start })
        {
            Assert.NotNull(one.KeyFor(button));
            Assert.NotNull(two.KeyFor(button));
            Assert.NotEqual(one.KeyFor(button), two.KeyFor(button));
        }
    }

    [Fact]
    public void PressesAndLetsGoAsTheControllerChanges()
    {
        var map = GamepadKeyMap.Parse(GamepadKeyMap.Player1);
        var jump = new GamepadState(1u << GamepadButtons.A, 0, 0, 0, 0, 0, 0);
        // The stick pushed left past halfway counts as the d-pad's left.
        var runLeft = jump with { LeftX = -0.8 };

        var down = map.Changes(GamepadState.Idle, jump);
        Assert.Equal([("KeyX", true)], down.Select(c => (c.Key.Code, c.Down)));

        var more = map.Changes(jump, runLeft);
        Assert.Equal([("ArrowLeft", true)], more.Select(c => (c.Key.Code, c.Down)));

        var up = map.Changes(runLeft, GamepadState.Idle);
        Assert.Equal(2, up.Count);
        Assert.All(up, c => Assert.False(c.Down));

        Assert.Empty(map.Changes(runLeft, runLeft with { LeftX = -0.9 }));
    }

    [Fact]
    public void TwoButtonsOnOneKeyHoldItWhileEitherIsHeld()
    {
        var map = GamepadKeyMap.Parse("a=Space, b=Space");
        var both = new GamepadState((1u << GamepadButtons.A) | (1u << GamepadButtons.B), 0, 0, 0, 0, 0, 0);
        var justB = both with { Buttons = 1u << GamepadButtons.B };

        Assert.Single(map.Changes(GamepadState.Idle, both));
        Assert.Empty(map.Changes(both, justB));
        Assert.Equal([("Space", false)], map.Changes(justB, GamepadState.Idle).Select(c => (c.Key.Code, c.Down)));
    }
}

sealed class FakeGamepads : IDeckGamepads
{
    public readonly List<FakePad> Pads = [];
    public GamepadAccess Current = GamepadAccess.Allowed;
    public int Max = 4;

    public GamepadAccess Access => this.Current;

    public bool IsAvailable => true;

    public string PageName => "Gamepad";

    public string Explain(GamepadAccess access) => $"Because {access}.";

    public string Full => "Four are playing.";

    public string Kind => "xbox";

    public event EventHandler? AccessChanged;

    public IDeckGamepad? Join(string deviceId)
    {
        lock (this.Pads)
        {
            var live = this.Pads.Where(p => !p.Disposed).ToList();
            if (live.Count >= this.Max)
                return null;
            var player = Enumerable.Range(1, 4).First(n => live.All(p => p.Player != n));
            var pad = new FakePad(this, player);
            this.Pads.Add(pad);
            return pad;
        }
    }

    public void Set(GamepadAccess access)
    {
        this.Current = access;
        this.AccessChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Left() => this.AccessChanged?.Invoke(this, EventArgs.Empty);
}

sealed class FakePad(FakeGamepads owner, int player) : IDeckGamepad
{
    public readonly List<GamepadState> States = [];
    public volatile bool Disposed;

    public int Player { get; } = player;

    public bool CanRumble => true;

    public event Action<double, double>? Rumble;

    public void Update(GamepadState state)
    {
        lock (this.States)
            this.States.Add(state);
    }

    public void Shake(double strong, double weak) => this.Rumble?.Invoke(strong, weak);

    public GamepadState Last()
    {
        lock (this.States)
            return this.States.LastOrDefault();
    }

    public int Count()
    {
        lock (this.States)
            return this.States.Count;
    }

    public void Dispose()
    {
        this.Disposed = true;
        owner.Left();
    }
}

public sealed class GamepadSocketTests : IAsyncLifetime
{
    readonly FakeHost host = new();
    readonly FakeGamepads pads = new();
    readonly GamepadModule module;
    readonly MemoryDeviceStore store = new();
    readonly FakeTimeProvider time = new(DateTimeOffset.Parse("2026-12-06T12:00:00Z"));
    DeckServer server = null!;
    HttpClient http = null!;
    string origin = "";

    public GamepadSocketTests() => this.module = new GamepadModule(this.pads, NullLogger.Instance);

    public async ValueTask InitializeAsync()
    {
        this.server = new DeckServer(this.host, this.store, new DeckServerOptions
        {
            Port = 0,
            Address = IPAddress.Loopback,
            ComputerName = "Test",
            Time = this.time,
            PairAttemptsPerMinute = 50,
            Pages = [this.module]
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

    async Task<ClientWebSocket> ConnectAsync(string? origin)
    {
        var socket = new ClientWebSocket();
        if (origin != null)
            socket.Options.SetRequestHeader("Origin", origin);
        await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{this.server.Port}{GamepadRoutes.Socket}"), TestContext.Current.CancellationToken);
        return socket;
    }

    static Task SendAsync(ClientWebSocket socket, GamepadFrame frame)
        => socket.SendAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(frame, GamepadJson.Default.GamepadFrame)), WebSocketMessageType.Text, true, CancellationToken.None);

    static async Task<GamepadFrame?> ReceiveAsync(ClientWebSocket socket)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var buffer = new byte[4096];
        var result = await socket.ReceiveAsync(buffer, timeout.Token);
        return result.MessageType == WebSocketMessageType.Close ? null : JsonSerializer.Deserialize(Encoding.UTF8.GetString(buffer, 0, result.Count), GamepadJson.Default.GamepadFrame);
    }

    async Task<ClientWebSocket> AuthedAsync(string token)
    {
        var socket = await this.ConnectAsync(this.origin);
        await SendAsync(socket, new GamepadFrame(GamepadMessages.Auth, Token: token));
        return socket;
    }

    static async Task WaitFor(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++)
            await Task.Delay(20);
        Assert.True(condition());
    }

    [Fact]
    public async Task RefusesAnUpgradeFromAnotherPageOrWithoutAToken()
    {
        await Assert.ThrowsAnyAsync<WebSocketException>(() => this.ConnectAsync("http://evil.example"));
        using var socket = await this.ConnectAsync(this.origin);
        await SendAsync(socket, new GamepadFrame(GamepadMessages.Auth, Token: "not-a-token"));
        Assert.Null(await ReceiveAsync(socket));
        Assert.Empty(this.pads.Pads);
    }

    [Fact]
    public async Task APairedPhoneIsAPlayerAndItsControllerGoesThrough()
    {
        var (token, deviceId) = await this.PairAsync();
        using var socket = await this.AuthedAsync(token);
        var ready = await ReceiveAsync(socket);
        Assert.Equal(GamepadMessages.Ready, ready?.T);
        Assert.Equal(1, ready?.Player);
        Assert.True(ready?.Rumble);

        await SendAsync(socket, new GamepadFrame(GamepadMessages.Pad, B: 1u << GamepadButtons.A, A: [0.25, -1, 0, 0, 0, 0.5]));
        var pad = this.pads.Pads.Single();
        await WaitFor(() => pad.Count() == 1);
        Assert.True(pad.Last().Held(GamepadButtons.A));
        Assert.Equal(-1, pad.Last().LeftY);
        Assert.Equal(0.5, pad.Last().RightTrigger);
        Assert.Contains((deviceId, 1), this.module.Players);

        // A game's rumble comes back to the phone.
        pad.Shake(0.75, 0.25);
        var rumble = await ReceiveAsync(socket);
        Assert.Equal(GamepadMessages.Rumble, rumble?.T);
        Assert.Equal(0.75, rumble?.Strong);
        Assert.Equal(0.25, rumble?.Weak);
    }

    [Fact]
    public async Task ThePhoneDroppingUnplugsItsController()
    {
        var (token, _) = await this.PairAsync();
        var socket = await this.AuthedAsync(token);
        await ReceiveAsync(socket);
        socket.Abort();
        socket.Dispose();
        await WaitFor(() => this.pads.Pads.Single().Disposed);
        await WaitFor(() => this.module.Players.Count == 0);
    }

    [Fact]
    public async Task SaysWhyItsRefusedAndPlugsInWhenAllowed()
    {
        this.pads.Current = GamepadAccess.Off;
        var (token, _) = await this.PairAsync();
        using var socket = await this.AuthedAsync(token);
        var denied = await ReceiveAsync(socket);
        Assert.Equal(GamepadMessages.Denied, denied?.T);
        Assert.Equal(GamepadDenials.Off, denied?.Why);
        Assert.Equal("Because Off.", denied?.Message);
        Assert.Empty(this.pads.Pads);

        this.pads.Set(GamepadAccess.Allowed);
        var ready = await ReceiveAsync(socket);
        Assert.Equal(GamepadMessages.Ready, ready?.T);

        // Turned off mid-game: the controller is unplugged, so nothing stays held.
        this.pads.Set(GamepadAccess.Off);
        Assert.Equal(GamepadMessages.Denied, (await ReceiveAsync(socket))?.T);
        Assert.True(this.pads.Pads.Single().Disposed);
    }

    [Fact]
    public async Task AFifthPhoneWaitsForASeat()
    {
        this.pads.Max = 1;
        var (first, _) = await this.PairAsync("One");
        var (second, _) = await this.PairAsync("Two");
        var one = await this.AuthedAsync(first);
        Assert.Equal(1, (await ReceiveAsync(one))?.Player);

        using var two = await this.AuthedAsync(second);
        var full = await ReceiveAsync(two);
        Assert.Equal(GamepadDenials.Full, full?.Why);
        Assert.Equal("Four are playing.", full?.Message);

        // The first leaves: the second is let in, as player 1.
        await one.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None);
        one.Dispose();
        var ready = await ReceiveAsync(two);
        Assert.Equal(GamepadMessages.Ready, ready?.T);
        Assert.Equal(1, ready?.Player);
    }

    [Fact]
    public async Task ARevokedPhoneIsClosed()
    {
        var (token, deviceId) = await this.PairAsync();
        using var socket = await this.AuthedAsync(token);
        await ReceiveAsync(socket);
        this.server.Revoke(deviceId);
        // Torn down, as the input socket is: no close handshake for a phone that isn't paired any more.
        await WaitFor(() => this.pads.Pads.Single().Disposed);
        await WaitFor(() => this.module.Players.Count == 0);
    }
}

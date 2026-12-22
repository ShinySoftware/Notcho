using System.Net;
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

/// <summary>A phone on the Gamepad page with no server: what the module told it, in order.</summary>
sealed class GamepadListener(string id = "connection-1", string deviceId = "phone-1") : IGamepadListener
{
    readonly List<GamepadFrame> told = [];

    public string Id => id;

    public string DeviceId => deviceId;

    public Task TellAsync(GamepadFrame frame)
    {
        lock (this.told)
            this.told.Add(frame);
        return Task.CompletedTask;
    }

    public IReadOnlyList<GamepadFrame> Told
    {
        get
        {
            lock (this.told)
                return this.told.ToList();
        }
    }
}

/// <summary>The module's rules on their own: the buttons and sticks put together, and nothing left held by a phone gone quiet.</summary>
public sealed class GamepadModuleTests
{
    readonly FakeGamepads pads = new();
    readonly FakeTimeProvider time = new(DateTimeOffset.Parse("2026-12-06T12:00:00Z"));
    readonly GamepadListener phone = new();
    readonly GamepadModule module;

    public GamepadModuleTests() => this.module = new GamepadModule(this.pads, NullLogger.Instance, this.time);

    [Fact]
    public void ButtonsAndSticksComeApartAndArePutTogether()
    {
        this.module.Join(this.phone);
        var pad = this.pads.Pads.Single();
        this.module.Press(this.phone.Id, 1u << GamepadButtons.A);
        this.module.Move(this.phone.Id, [0.25, -1, 0, 0, 0, 0.5]);
        Assert.True(pad.Last().Held(GamepadButtons.A));
        Assert.Equal(-1, pad.Last().LeftY);

        // A button let go keeps the sticks where they are.
        this.module.Press(this.phone.Id, 0);
        Assert.False(pad.Last().Held(GamepadButtons.A));
        Assert.Equal(0.25, pad.Last().LeftX);
        Assert.Equal(0.5, pad.Last().RightTrigger);
    }

    [Fact]
    public void APhoneGoneQuietWhileHoldingSomethingLetsGoOfIt()
    {
        this.module.Join(this.phone);
        var pad = this.pads.Pads.Single();
        this.module.Press(this.phone.Id, 1u << GamepadButtons.B);

        // Said again in time: still held.
        this.time.Advance(GamepadRoutes.HoldEvery);
        this.module.Press(this.phone.Id, 1u << GamepadButtons.B);
        this.time.Advance(GamepadRoutes.HoldEvery);
        Assert.True(pad.Last().Held(GamepadButtons.B));

        // Then nothing: everything let go, though the phone keeps its seat for its line to come back.
        this.time.Advance(GamepadRoutes.LetGoAfter);
        Assert.Equal(GamepadState.Idle, pad.Last());
        Assert.False(pad.Disposed);
        Assert.Contains(("phone-1", 1), this.module.Players);
    }

    [Fact]
    public void NothingHeldIsNeverLetGoOfAgain()
    {
        this.module.Join(this.phone);
        var pad = this.pads.Pads.Single();
        this.module.Press(this.phone.Id, 0);
        var count = pad.Count();
        this.time.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(count, pad.Count());
    }

    [Fact]
    public void JoiningAgainOnlySaysItAgain()
    {
        this.module.Join(this.phone);
        this.module.Join(this.phone);
        Assert.Single(this.pads.Pads);
        Assert.Equal([GamepadMessages.Ready, GamepadMessages.Ready], this.phone.Told.Select(f => f.T));
    }
}

/// <summary>A phone on the Gamepad page through the real Deck server and its gamepad hub.</summary>
public sealed class GamepadHubTests : IAsyncLifetime
{
    readonly FakeHost host = new();
    readonly FakeGamepads pads = new();
    readonly GamepadModule module;
    readonly MemoryDeviceStore store = new();
    DeckServer server = null!;
    HttpClient http = null!;

    public GamepadHubTests() => this.module = new GamepadModule(this.pads, NullLogger.Instance);

    public async ValueTask InitializeAsync()
    {
        this.server = new DeckServer(this.host, this.store, new DeckServerOptions
        {
            Port = 0,
            Address = IPAddress.Loopback,
            ComputerName = "Test",
            PairAttemptsPerMinute = 50,
            Pages = [this.module]
        });
        await this.server.StartAsync();
        this.http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{this.server.Port}/") };
    }

    public async ValueTask DisposeAsync()
    {
        this.http.Dispose();
        await this.server.DisposeAsync();
    }

    /// <summary>A paired phone on the page, joined, with what it's told gathered up.</summary>
    async Task<(HubPhone<IGamepadHub> Phone, List<GamepadFrame> Told, List<GamepadFrame> Rumbles, string DeviceId)> JoinAsync(bool sse = false, string name = "Phone")
    {
        var (token, deviceId) = await this.server.PairAsync(this.http, name);
        var phone = HubPhone<IGamepadHub>.For(GamepadRoutes.Module, this.server, sse: sse);
        var told = new List<GamepadFrame>();
        var rumbles = new List<GamepadFrame>();
        phone.Hub.Told += frame =>
        {
            lock (told)
                told.Add(frame);
        };
        phone.Hub.Rumbled += frame =>
        {
            lock (rumbles)
                rumbles.Add(frame);
        };
        await phone.ConnectAsync(this.server, token);
        await phone.Hub.Join();
        return (phone, told, rumbles, deviceId);
    }

    static GamepadFrame? Last(List<GamepadFrame> frames)
    {
        lock (frames)
            return frames.LastOrDefault();
    }

    static int Count(List<GamepadFrame> frames)
    {
        lock (frames)
            return frames.Count;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APairedPhoneIsAPlayerAndItsControllerGoesThrough(bool sse)
    {
        var (phone, told, rumbles, deviceId) = await this.JoinAsync(sse);
        await using var _ = phone;
        await TestPairing.WaitFor(() => Count(told) == 1);
        var ready = Last(told);
        Assert.Equal(GamepadMessages.Ready, ready?.T);
        Assert.Equal(1, ready?.Player);
        Assert.True(ready?.Rumble);

        phone.Hub.Press(1u << GamepadButtons.A);
        phone.Hub.Move([0.25, -1, 0, 0, 0, 0.5]);
        var pad = this.pads.Pads.Single();
        await TestPairing.WaitFor(() => pad.Last().Held(GamepadButtons.A) && pad.Last().RightTrigger == 0.5);
        Assert.Equal(-1, pad.Last().LeftY);
        Assert.Contains((deviceId, 1), this.module.Players);

        // A game's rumble comes back to the phone.
        pad.Shake(0.75, 0.25);
        await TestPairing.WaitFor(() => Count(rumbles) == 1);
        Assert.Equal(0.75, Last(rumbles)?.Strong);
        Assert.Equal(0.25, Last(rumbles)?.Weak);
    }

    [Fact]
    public async Task ThePhoneLeavingUnplugsItsController()
    {
        var (phone, told, _, _) = await this.JoinAsync();
        await TestPairing.WaitFor(() => Count(told) == 1);
        await phone.DisposeAsync();
        await TestPairing.WaitFor(() => this.pads.Pads.Single().Disposed);
        await TestPairing.WaitFor(() => this.module.Players.Count == 0);
    }

    [Fact]
    public async Task SaysWhyItsRefusedAndPlugsInWhenAllowed()
    {
        this.pads.Current = GamepadAccess.Off;
        var (phone, told, _, _) = await this.JoinAsync();
        await using var _ = phone;
        await TestPairing.WaitFor(() => Count(told) == 1);
        var denied = Last(told);
        Assert.Equal(GamepadMessages.Denied, denied?.T);
        Assert.Equal(GamepadDenials.Off, denied?.Why);
        Assert.Equal("Because Off.", denied?.Message);
        Assert.Empty(this.pads.Pads);

        this.pads.Set(GamepadAccess.Allowed);
        await TestPairing.WaitFor(() => Last(told)?.T == GamepadMessages.Ready);

        // Turned off mid-game: the controller is unplugged, so nothing stays held.
        this.pads.Set(GamepadAccess.Off);
        await TestPairing.WaitFor(() => Last(told)?.T == GamepadMessages.Denied);
        Assert.True(this.pads.Pads.Single().Disposed);
    }

    [Fact]
    public async Task AFifthPhoneWaitsForASeat()
    {
        this.pads.Max = 1;
        var (one, toldOne, _, _) = await this.JoinAsync(name: "One");
        await TestPairing.WaitFor(() => Count(toldOne) == 1);
        Assert.Equal(1, Last(toldOne)?.Player);

        var (two, toldTwo, _, _) = await this.JoinAsync(name: "Two");
        await using var _ = two;
        await TestPairing.WaitFor(() => Count(toldTwo) == 1);
        Assert.Equal(GamepadDenials.Full, Last(toldTwo)?.Why);
        Assert.Equal("Four are playing.", Last(toldTwo)?.Message);

        // The first leaves: the second is let in, as player 1.
        await one.DisposeAsync();
        await TestPairing.WaitFor(() => Last(toldTwo)?.T == GamepadMessages.Ready);
        Assert.Equal(1, Last(toldTwo)?.Player);
    }

    [Fact]
    public async Task ARevokedPhoneIsClosed()
    {
        var (phone, told, _, deviceId) = await this.JoinAsync();
        await using var _ = phone;
        await TestPairing.WaitFor(() => Count(told) == 1);
        this.server.Revoke(deviceId);
        await TestPairing.WaitFor(() => this.pads.Pads.Single().Disposed);
        await TestPairing.WaitFor(() => this.module.Players.Count == 0);
    }
}

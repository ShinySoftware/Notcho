using Notcho.Platform;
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

public sealed class KeyComboTests
{
    [Theory]
    [InlineData("Cmd+Shift+4", "Digit4", "shift,meta")]
    [InlineData("ctrl + alt + delete", "Delete", "ctrl,alt")]
    [InlineData("F5", "F5", "")]
    [InlineData("Right", "ArrowRight", "")]
    [InlineData("Esc", "Escape", "")]
    [InlineData("b", "KeyB", "")]
    [InlineData("Shift+Cmd+Enter", "Enter", "shift,meta")]
    [InlineData("Option+=", "Equal", "alt")]
    [InlineData("⌘+⇧+3", "Digit3", "shift,meta")]
    public void Parses(string text, string code, string modifiers)
    {
        var combo = KeyCombo.Parse(text);
        Assert.NotNull(combo);
        Assert.Equal(code, combo.Code);
        Assert.Equal(modifiers, String.Join(",", combo.Modifiers));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Cmd+")]
    [InlineData("Hyper+A")]
    [InlineData("F25")]
    [InlineData("Cmd+Shift")]
    [InlineData("Banana")]
    public void RefusesWhatIsNoKey(string text) => Assert.Null(KeyCombo.Parse(text));

    [Fact]
    public void FormatsTheWayEachSystemWritesShortcuts()
    {
        var combo = KeyCombo.Parse("cmd+shift+4")!;
        Assert.Equal("⇧⌘4", combo.Format(mac: true));
        Assert.StartsWith("Shift+", combo.Format(mac: false));
        Assert.Equal("→", KeyCombo.Parse("Right")!.Format(mac: true));
        Assert.Equal("⇧⌘ Return", KeyCombo.Parse("Cmd+Shift+Enter")!.Format(mac: true));
    }
}

public sealed class InputKeysTests
{
    [Fact]
    public void EveryKeyHasItsOwnCodeOnEachSystem()
    {
        Assert.Equal(InputKeys.All.Count, InputKeys.All.Select(k => k.Code).Distinct().Count());
        var mac = InputKeys.All.Where(k => k.OnMac).ToList();
        Assert.Equal(mac.Count, mac.Select(k => k.Mac).Distinct().Count());
        // Return and the numpad's Enter are one virtual key, told apart by the extended flag.
        var windows = InputKeys.All.Where(k => k.OnWindows).ToList();
        Assert.Equal(windows.Count, windows.Select(k => (k.Windows, k.Extended)).Distinct().Count());
        var linux = InputKeys.All.Where(k => k.OnLinux).ToList();
        Assert.Equal(linux.Count, linux.Select(k => k.Linux).Distinct().Count());
    }

    [Fact]
    public void EveryKeyIsOnLinuxAndAtLeastOneOtherSystem()
    {
        Assert.All(InputKeys.All, k => Assert.True(new[] { k.OnMac, k.OnWindows, k.OnLinux }.Count(on => on) >= 2, k.Code));
        Assert.All(InputKeys.All, k => Assert.True(k.OnLinux, k.Code));
    }

    [Theory]
    [InlineData("KeyA", 0x00, 0x41, false, 30)]
    [InlineData("KeyZ", 0x06, 0x5A, false, 44)]
    [InlineData("Digit1", 0x12, 0x31, false, 2)]
    [InlineData("Enter", 0x24, 0x0D, false, 28)]
    [InlineData("NumpadEnter", 0x4C, 0x0D, true, 96)]
    [InlineData("ShiftRight", 0x3C, 0xA1, false, 54)]
    [InlineData("MetaLeft", 0x37, 0x5B, true, 125)]
    [InlineData("F13", 0x69, 0x7C, false, 183)]
    [InlineData("ArrowUp", 0x7E, 0x26, true, 103)]
    public void EachSystemsCodeFindsItsKey(string code, int mac, int windows, bool extended, int linux)
    {
        Assert.Equal(code, InputKeys.FromMac((ushort)mac)?.Code);
        Assert.Equal(code, InputKeys.FromWindows((ushort)windows, extended)?.Code);
        Assert.Equal(code, InputKeys.FromLinux((ushort)linux)?.Code);
    }

    [Fact]
    public void AKeyOnlyOneSideHasIsntFoundOnTheOther()
    {
        Assert.False(InputKeys.Find("PrintScreen")!.OnMac);
        Assert.Null(InputKeys.FromMac(0x3F)); // fn
        Assert.Equal("ShiftRight", InputKeys.FromWindows(0xA1, true)?.Code);
        Assert.Equal(InputModifiers.Alt, InputKeys.ModifierOf("AltRight"));
        Assert.Null(InputKeys.ModifierOf("KeyA"));
    }

    [Theory]
    [InlineData("KeyA", 0x00, 0x41)]
    [InlineData("KeyB", 0x0B, 0x42)]
    [InlineData("Digit0", 0x1D, 0x30)]
    [InlineData("ArrowRight", 0x7C, 0x27)]
    [InlineData("Escape", 0x35, 0x1B)]
    [InlineData("F5", 0x60, 0x74)]
    [InlineData("Enter", 0x24, 0x0D)]
    public void MapsToTheSystemsOwnCodes(string code, int mac, int windows)
    {
        var key = InputKeys.Find(code);
        Assert.NotNull(key);
        Assert.Equal(mac, key.Mac);
        Assert.Equal(windows, key.Windows);
    }

    [Fact]
    public void EveryNamedKeyInTheParserIsPressable()
    {
        foreach (var name in new[] { "enter", "tab", "space", "backspace", "esc", "delete", "home", "end", "pageup", "pagedown", "left", "right", "up", "down", "-", "=", "[", "]", "\\", ";", "'", ",", ".", "/", "`" })
            Assert.NotNull(InputKeys.Find(KeyCombo.Parse(name)?.Code));
    }
}

public sealed class InputPiecesTests
{
    [Fact]
    public void LatchLetsGoOfWhatsStillHeld()
    {
        var latch = new InputLatch();
        Assert.True(latch.Track(new InputCommand.Button(0, true)));
        Assert.False(latch.Track(new InputCommand.Button(0, true)));
        Assert.True(latch.Track(new InputCommand.Button(1, true)));
        Assert.True(latch.Track(new InputCommand.Button(1, false)));
        Assert.False(latch.Track(new InputCommand.Button(1, false)));
        Assert.True(latch.Track(new InputCommand.Move(1, 1)));

        var ups = latch.Release();
        Assert.Equal([new InputCommand.Button(0, false)], ups);
        Assert.Empty(latch.Release());
    }

    [Fact]
    public void ClicksCountUpSoonAndNearby()
    {
        var clicks = new ClickCounter();
        Assert.Equal(1, clicks.Down(0, 1000));
        Assert.Equal(1, clicks.Up(0));
        Assert.Equal(2, clicks.Down(0, 1300));
        Assert.Equal(2, clicks.Up(0));
        Assert.Equal(3, clicks.Down(0, 1600));

        // Too late, another button, or moved off: a new first click.
        Assert.Equal(1, clicks.Down(0, 3000));
        Assert.Equal(1, clicks.Down(1, 3100));
        clicks.Moved(20, 0);
        Assert.Equal(1, clicks.Down(1, 3200));
        clicks.Moved(2, 2);
        Assert.Equal(2, clicks.Down(1, 3300));
    }

    [Theory]
    [InlineData("http://192.168.1.4:47800", "192.168.1.4:47800", true)]
    [InlineData("https://mac.local:47801", "mac.local:47801", true)]
    [InlineData("http://mac.local", "MAC.local", true)]
    [InlineData("http://evil.example", "192.168.1.4:47800", false)]
    [InlineData("http://192.168.1.4:47801", "192.168.1.4:47800", false)]
    [InlineData(null, "192.168.1.4:47800", false)]
    [InlineData("", "192.168.1.4:47800", false)]
    [InlineData("file:///x", "x", false)]
    [InlineData("null", "192.168.1.4:47800", false)]
    public void OnlyThePagesOwnOrigin(string? origin, string host, bool allowed)
        => Assert.Equal(allowed, InputOrigin.IsSameOrigin(origin, host));

    [Fact]
    public void ParsesAndClampsFrames()
    {
        Assert.Equal(new InputCommand.Move(InputParser.MaxDelta, -3), InputParser.Parse(new InputFrame(InputMessages.Move, Dx: 1e9, Dy: -3)));
        Assert.Null(InputParser.Parse(new InputFrame(InputMessages.Move, Dx: Double.NaN)));
        Assert.Null(InputParser.Parse(new InputFrame(InputMessages.Button, B: 2, Down: true)));
        Assert.Null(InputParser.Parse(new InputFrame(InputMessages.Key, Code: "Hyper")));
        Assert.Null(InputParser.Parse(new InputFrame("launch", S: "rm -rf /")));
        Assert.Null(InputParser.Parse(new InputFrame(InputMessages.Text, S: "\u0007")));

        var key = Assert.IsType<InputCommand.Key>(InputParser.Parse(new InputFrame(InputMessages.Key, Code: "KeyC", Mods: ["meta", "bogus", "shift"])));
        Assert.Equal("KeyC", key.Target.Code);
        Assert.Equal(["shift", "meta"], key.Modifiers);

        var text = Assert.IsType<InputCommand.Text>(InputParser.Parse(new InputFrame(InputMessages.Text, S: new string('a', 1000))));
        Assert.Equal(InputParser.MaxText, text.Value.Length);
    }
}

/// <summary>Who may drive, set by the test; and everything applied, in order.</summary>
sealed class FakeInput : IDeckInput
{
    public readonly List<(string Device, InputCommand Command)> Applied = [];
    public InputAccess Current = InputAccess.Allowed;

    public string System => "mac";

    public bool IsAvailable => true;

    public string PageName => "Remote";

    public event EventHandler? AccessChanged;

    public InputAccess Access(string deviceId) => this.Current;

    public string Explain(InputAccess access) => $"Because {access}.";

    public void Apply(string deviceId, InputCommand command)
    {
        lock (this.Applied)
            this.Applied.Add((deviceId, command));
    }

    public void Set(InputAccess access)
    {
        this.Current = access;
        this.AccessChanged?.Invoke(this, EventArgs.Empty);
    }

    public List<InputCommand> Commands()
    {
        lock (this.Applied)
            return this.Applied.Select(a => a.Command).ToList();
    }
}

public sealed class InputSocketTests : IAsyncLifetime
{
    readonly FakeHost host = new();
    readonly FakeInput input = new();
    readonly InputModule module;
    readonly MemoryDeviceStore store = new();
    readonly FakeTimeProvider time = new(DateTimeOffset.Parse("2026-12-03T12:00:00Z"));
    DeckServer server = null!;
    HttpClient http = null!;
    string origin = "";

    public InputSocketTests() => this.module = new InputModule(this.input, NullLogger.Instance);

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

    async Task<(string Token, string DeviceId)> PairAsync()
    {
        var response = await this.http.PostAsJsonAsync(DeckRoutes.Pair, new PairRequest(this.server.Pairing.Code!, "Phone"), DeckJson.Default.PairRequest);
        response.EnsureSuccessStatusCode();
        var paired = (await response.Content.ReadFromJsonAsync(DeckJson.Default.PairResponse))!;
        return (paired.Token, paired.DeviceId);
    }

    async Task<ClientWebSocket> ConnectAsync(string? origin)
    {
        var socket = new ClientWebSocket();
        if (origin != null)
            socket.Options.SetRequestHeader("Origin", origin);
        await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{this.server.Port}{InputRoutes.Socket}"), TestContext.Current.CancellationToken);
        return socket;
    }

    static Task SendAsync(ClientWebSocket socket, InputFrame frame)
        => socket.SendAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(frame, InputJson.Default.InputFrame)), WebSocketMessageType.Text, true, CancellationToken.None);

    static async Task<InputFrame?> ReceiveAsync(ClientWebSocket socket)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var buffer = new byte[4096];
        var result = await socket.ReceiveAsync(buffer, timeout.Token);
        return result.MessageType == WebSocketMessageType.Close ? null : JsonSerializer.Deserialize(Encoding.UTF8.GetString(buffer, 0, result.Count), InputJson.Default.InputFrame);
    }

    async Task<ClientWebSocket> AuthedAsync(string token)
    {
        var socket = await this.ConnectAsync(this.origin);
        await SendAsync(socket, new InputFrame(InputMessages.Auth, Token: token));
        return socket;
    }

    static async Task WaitFor(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++)
            await Task.Delay(20);
        Assert.True(condition());
    }

    [Fact]
    public async Task RefusesAnUpgradeFromAnotherPage()
    {
        await Assert.ThrowsAnyAsync<WebSocketException>(() => this.ConnectAsync("http://evil.example"));
        await Assert.ThrowsAnyAsync<WebSocketException>(() => this.ConnectAsync(null));
    }

    [Fact]
    public async Task ClosesWithoutAToken()
    {
        using var socket = await this.ConnectAsync(this.origin);
        await SendAsync(socket, new InputFrame(InputMessages.Auth, Token: "not-a-token"));
        Assert.Null(await ReceiveAsync(socket));
        Assert.Empty(this.input.Commands());
    }

    [Fact]
    public async Task DrivesOnceAllowed()
    {
        var (token, deviceId) = await this.PairAsync();
        using var socket = await this.AuthedAsync(token);
        var ready = await ReceiveAsync(socket);
        Assert.Equal(InputMessages.Ready, ready?.T);
        Assert.Equal("mac", ready?.Os);

        await SendAsync(socket, new InputFrame(InputMessages.Move, Dx: 3, Dy: -2));
        await SendAsync(socket, new InputFrame(InputMessages.Key, Code: "ArrowRight"));
        await SendAsync(socket, new InputFrame(InputMessages.Text, S: "hello"));
        await SendAsync(socket, new InputFrame("launch", S: "anything"));
        await WaitFor(() => this.input.Commands().Count == 3);

        var commands = this.input.Commands();
        Assert.Equal(new InputCommand.Move(3, -2), commands[0]);
        Assert.Equal("ArrowRight", Assert.IsType<InputCommand.Key>(commands[1]).Target.Code);
        Assert.Equal(new InputCommand.Text("hello"), commands[2]);
        Assert.All(this.input.Applied, a => Assert.Equal(deviceId, a.Device));
        Assert.Contains(deviceId, this.module.DrivingDeviceIds);
    }

    [Fact]
    public async Task SaysWhyItsRefusedAndGoesLiveWhenAllowed()
    {
        this.input.Current = InputAccess.NotAllowed;
        var (token, _) = await this.PairAsync();
        using var socket = await this.AuthedAsync(token);

        var denied = await ReceiveAsync(socket);
        Assert.Equal(InputMessages.Denied, denied?.T);
        Assert.Equal(InputDenials.NotAllowed, denied?.Why);
        Assert.Equal("Because NotAllowed.", denied?.Message);

        await SendAsync(socket, new InputFrame(InputMessages.Move, Dx: 5));
        Assert.Empty(this.module.DrivingDeviceIds);
        // The server reads frames on its own loop, which says nothing back for one it drops: give it the moment to read
        // this one before access changes, or it would arrive after and (rightly) be applied.
        await Task.Delay(250, TestContext.Current.CancellationToken);

        this.input.Set(InputAccess.Allowed);
        Assert.Equal(InputMessages.Ready, (await ReceiveAsync(socket))?.T);
        await SendAsync(socket, new InputFrame(InputMessages.Move, Dx: 7));
        await WaitFor(() => this.input.Commands().Count == 1);
        Assert.Equal(new InputCommand.Move(7, 0), this.input.Commands()[0]);

        this.input.Set(InputAccess.Off);
        Assert.Equal(InputDenials.Off, (await ReceiveAsync(socket))?.Why);
    }

    [Fact]
    public async Task LetsGoOfAHeldButtonWhenThePhoneDrops()
    {
        var (token, _) = await this.PairAsync();
        var socket = await this.AuthedAsync(token);
        await ReceiveAsync(socket);
        await SendAsync(socket, new InputFrame(InputMessages.Button, B: 0, Down: true));
        await WaitFor(() => this.input.Commands().Count == 1);

        socket.Abort();
        socket.Dispose();
        await WaitFor(() => this.input.Commands().Count == 2);
        Assert.Equal(new InputCommand.Button(0, false), this.input.Commands()[1]);
    }

    [Fact]
    public async Task LetsGoOfAHeldButtonWhenRefused()
    {
        var (token, _) = await this.PairAsync();
        using var socket = await this.AuthedAsync(token);
        await ReceiveAsync(socket);
        await SendAsync(socket, new InputFrame(InputMessages.Button, B: 1, Down: true));
        await WaitFor(() => this.input.Commands().Count == 1);

        this.input.Set(InputAccess.Off);
        await WaitFor(() => this.input.Commands().Count == 2);
        Assert.Equal(new InputCommand.Button(1, false), this.input.Commands()[1]);
    }

    [Fact]
    public async Task ARevokedPhoneIsClosed()
    {
        var (token, deviceId) = await this.PairAsync();
        using var socket = await this.AuthedAsync(token);
        await ReceiveAsync(socket);

        this.server.Revoke(deviceId);
        await WaitFor(() => socket.State is WebSocketState.Closed or WebSocketState.Aborted or WebSocketState.CloseReceived || this.module.DrivingDeviceIds.Count == 0);
        Assert.Empty(this.module.DrivingDeviceIds);
    }

    [Fact]
    public async Task IsntThereWithoutInput()
    {
        await using var plain = new DeckServer(this.host, new MemoryDeviceStore(), new DeckServerOptions { Port = 0, Address = IPAddress.Loopback, Time = this.time });
        await plain.StartAsync();
        using var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("Origin", $"http://127.0.0.1:{plain.Port}");
        await Assert.ThrowsAnyAsync<WebSocketException>(() => socket.ConnectAsync(new Uri($"ws://127.0.0.1:{plain.Port}{InputRoutes.Socket}"), CancellationToken.None));
    }
}

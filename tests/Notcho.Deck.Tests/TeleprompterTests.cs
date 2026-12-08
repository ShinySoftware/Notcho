using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Notcho.Deck.Modules;
using Notcho.Deck.Pages.Prompter;
using Notcho.Deck.Server;
using Notcho.Deck.Web;
using Notcho.Services;

namespace Notcho.Deck.Tests;

/// <summary>The notch's teleprompter, as the module sees it: a view the tests set, the commands it was given, and its two events.</summary>
sealed class FakeTeleprompter : IDeckTeleprompter
{
    readonly List<TeleprompterCommand> commands = [];

    public TeleprompterView View { get; set; } = new("Hello there.\nSecond line", false, 0.25, 0, 28, 20, true, false, null);

    public string PageName => "Prompter";

    public IReadOnlyList<TeleprompterCommand> Commands
    {
        get
        {
            lock (this.commands)
                return this.commands.ToList();
        }
    }

    public TeleprompterView Snapshot() => this.View;

    public void Do(TeleprompterCommand command)
    {
        lock (this.commands)
            this.commands.Add(command);
    }

    public event EventHandler? Changed;

    public event EventHandler? Moved;

    public void Change(TeleprompterView view)
    {
        this.View = view;
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Move(double progress)
    {
        this.View = this.View with { Progress = progress };
        this.Moved?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>
/// A phone on a module with no server: frames the test sends in, and the frames the module sent, read back off the wire
/// format. <see cref="Hold"/> makes sending wait, as a slow phone (or a transport with back pressure) would.
/// </summary>
sealed class MemoryPeer(string deviceId = "phone-1") : IDeckPeer
{
    readonly Channel<string> inbox = Channel.CreateUnbounded<string>();
    readonly List<string> sent = [];
    TaskCompletionSource? hold;
    int holding;

    public string DeviceId => deviceId;

    public string DeviceName => "Phone";

    public async ValueTask SendAsync<T>(T frame, JsonTypeInfo<T> type)
    {
        var hold = Volatile.Read(ref this.hold);
        if (hold != null)
        {
            Interlocked.Increment(ref this.holding);
            await hold.Task;
        }
        lock (this.sent)
            this.sent.Add(JsonSerializer.Serialize(frame, type));
    }

    public async IAsyncEnumerable<T> ReceiveAsync<T>(JsonTypeInfo<T> type)
    {
        await foreach (var text in this.inbox.Reader.ReadAllAsync())
        {
            var frame = JsonSerializer.Deserialize(text, type);
            if (frame != null)
                yield return frame;
        }
    }

    public IReadOnlyList<TeleprompterFrame> Sent
    {
        get
        {
            lock (this.sent)
                return this.sent.Select(t => JsonSerializer.Deserialize(t, TeleprompterJson.Default.TeleprompterFrame)!).ToList();
        }
    }

    public void Send(TeleprompterFrame frame) => this.inbox.Writer.TryWrite(JsonSerializer.Serialize(frame, TeleprompterJson.Default.TeleprompterFrame));

    /// <summary>What was sent, read back as another module's frames.</summary>
    public IReadOnlyList<T> SentAs<T>(JsonTypeInfo<T> type)
    {
        lock (this.sent)
            return this.sent.Select(t => JsonSerializer.Deserialize(t, type)!).ToList();
    }

    /// <summary>A frame of another module's, as the phone would send it.</summary>
    public void SendAs<T>(T frame, JsonTypeInfo<T> type) => this.inbox.Writer.TryWrite(JsonSerializer.Serialize(frame, type));

    public void Command(string command, double p = 0) => this.Send(new TeleprompterFrame(TeleprompterMessages.Do, Do: command, P: p));

    /// <summary>The phone goes: its frames end, as the server's do when a socket closes.</summary>
    public void Leave() => this.inbox.Writer.TryComplete();

    /// <summary>Sends that have been held up so far.</summary>
    public int Holding => Volatile.Read(ref this.holding);

    public void Hold() => Volatile.Write(ref this.hold, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));

    public void Release() => Interlocked.Exchange(ref this.hold, null)?.TrySetResult();
}

public sealed class TeleprompterModuleTests : IAsyncDisposable
{
    readonly FakeTeleprompter prompter = new();
    readonly FakeTimeProvider time = new(DateTimeOffset.Parse("2026-12-08T12:00:00Z"));
    readonly TeleprompterModule module;
    readonly MemoryPeer peer = new();
    readonly CancellationTokenSource closed = new();
    Task? run;

    public TeleprompterModuleTests() => this.module = new TeleprompterModule(this.prompter, this.time, NullLogger.Instance);

    public async ValueTask DisposeAsync()
    {
        this.peer.Release();
        this.peer.Leave();
        this.closed.Cancel();
        if (this.run != null)
            await this.run;
        this.closed.Dispose();
    }

    async Task ConnectAsync()
    {
        this.run = this.module.RunAsync(this.peer, this.closed.Token);
        await WaitFor(() => this.peer.Sent.Count == 1);
    }

    static async Task WaitFor(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
            await Task.Delay(10);
        Assert.True(condition());
    }

    IReadOnlyList<TeleprompterFrame> Positions() => this.peer.Sent.Where(f => f.T == TeleprompterMessages.Pos).ToList();

    [Fact]
    public void ItIsTheTeleprompterAndAlwaysShown()
    {
        Assert.Equal("teleprompter", this.module.Id);
        Assert.Equal(TeleprompterRoutes.Module, this.module.Id);
        Assert.True(this.module.IsShown);
        Assert.Equal("Prompter", this.module.Info.Name);
    }

    [Fact]
    public async Task APhoneGetsTheWholeStateOnConnecting()
    {
        this.prompter.View = new TeleprompterView("One\nTwo three", true, 0.4, 0.02, 32, 24, true, true, new TeleprompterWord(2, 1, 4, 5));
        await this.ConnectAsync();

        var state = this.peer.Sent.Single();
        Assert.Equal(TeleprompterMessages.State, state.T);
        Assert.Equal("One\nTwo three", state.Script);
        Assert.True(state.Running);
        Assert.Equal(0.4, state.P);
        Assert.Equal(0.02, state.Rate);
        Assert.Equal(32, state.Speed);
        Assert.Equal(24, state.FontSize);
        Assert.True(state.CanListen);
        Assert.True(state.Listening);
        Assert.Equal(2, state.W);
        Assert.Equal(1, state.WLine);
        Assert.Equal(4, state.WStart);
        Assert.Equal(5, state.WLength);
        Assert.Equal(1, this.module.Readers);
    }

    [Fact]
    public async Task AnEmptyScriptIsStillSentForThePhoneToExplain()
    {
        this.prompter.View = this.prompter.View with { Script = "" };
        await this.ConnectAsync();
        Assert.Equal(TeleprompterMessages.State, this.peer.Sent.Single().T);
        Assert.True(this.module.IsShown);
    }

    [Fact]
    public async Task AChangeSendsTheWholeStateAgain()
    {
        await this.ConnectAsync();
        this.prompter.Change(this.prompter.View with { Script = "New words", Speed = 40, Running = true });

        await WaitFor(() => this.peer.Sent.Count == 2);
        var state = this.peer.Sent[1];
        Assert.Equal(TeleprompterMessages.State, state.T);
        Assert.Equal("New words", state.Script);
        Assert.Equal(40, state.Speed);
        Assert.True(state.Running);
    }

    [Theory]
    [InlineData(TeleprompterCommands.Toggle, TeleprompterAction.Toggle)]
    [InlineData(TeleprompterCommands.Restart, TeleprompterAction.Restart)]
    [InlineData(TeleprompterCommands.Faster, TeleprompterAction.Faster)]
    [InlineData(TeleprompterCommands.Slower, TeleprompterAction.Slower)]
    [InlineData(TeleprompterCommands.Bigger, TeleprompterAction.Bigger)]
    [InlineData(TeleprompterCommands.Smaller, TeleprompterAction.Smaller)]
    [InlineData(TeleprompterCommands.Back, TeleprompterAction.Back)]
    [InlineData(TeleprompterCommands.Forward, TeleprompterAction.Forward)]
    [InlineData(TeleprompterCommands.Listen, TeleprompterAction.ToggleListening)]
    public async Task EachCommandReachesTheTeleprompter(string command, TeleprompterAction expected)
    {
        await this.ConnectAsync();
        this.peer.Command(command);
        await WaitFor(() => this.prompter.Commands.Count == 1);
        Assert.Equal(expected, this.prompter.Commands.Single().Action);
    }

    [Fact]
    public async Task ASeekIsKeptToTheScriptAndAnythingElseIsIgnored()
    {
        await this.ConnectAsync();
        this.peer.Command(TeleprompterCommands.Seek, 0.5);
        this.peer.Command(TeleprompterCommands.Seek, 7);
        this.peer.Command(TeleprompterCommands.Seek, -3);
        // Not commands: an unknown one, and the computer's own kinds of frame.
        this.peer.Command("explode");
        this.peer.Send(new TeleprompterFrame(TeleprompterMessages.State, Script: "Nope"));
        this.peer.Send(new TeleprompterFrame(TeleprompterMessages.Pos, P: 0.9));
        this.peer.Command(TeleprompterCommands.Toggle);

        await WaitFor(() => this.prompter.Commands.Count == 4);
        Assert.Equal(
            [(TeleprompterAction.Seek, 0.5), (TeleprompterAction.Seek, 1), (TeleprompterAction.Seek, 0), (TeleprompterAction.Toggle, 0)],
            this.prompter.Commands.Select(c => (c.Action, c.Progress)));
    }

    [Fact]
    public async Task ThePlaceGoesOutAtMostOncePerInterval()
    {
        await this.ConnectAsync();

        // The first move goes at once; the rest within the interval wait for its end and go as one, with the latest place.
        for (var i = 1; i <= 10; i++)
            this.prompter.Move(i / 100.0);
        await WaitFor(() => this.Positions().Count == 1);
        Assert.Equal(0.01, this.Positions()[0].P);

        this.time.Advance(TimeSpan.FromMilliseconds(30));
        await Task.Delay(50);
        Assert.Single(this.Positions());

        this.time.Advance(TeleprompterModule.PositionEvery - TimeSpan.FromMilliseconds(30));
        await WaitFor(() => this.Positions().Count == 2);
        Assert.Equal(0.10, this.Positions()[1].P);

        // Still: nothing more is sent.
        this.time.Advance(TimeSpan.FromSeconds(1));
        await Task.Delay(50);
        Assert.Equal(2, this.Positions().Count);

        // Long after the last, a move goes at once again.
        this.prompter.Move(0.5);
        await WaitFor(() => this.Positions().Count == 3);
        Assert.Equal(0.5, this.Positions()[2].P);
    }

    [Fact]
    public async Task APlaceCarriesTheWordAndNotTheScript()
    {
        await this.ConnectAsync();
        this.prompter.View = this.prompter.View with { Word = new TeleprompterWord(3, 1, 0, 6) };
        this.prompter.Move(0.3);

        await WaitFor(() => this.Positions().Count == 1);
        var pos = this.Positions()[0];
        Assert.Null(pos.Script);
        Assert.Equal(3, pos.W);
        Assert.Equal(1, pos.WLine);
        Assert.Equal(6, pos.WLength);
    }

    [Fact]
    public async Task ASlowPhoneSkipsToNow()
    {
        await this.ConnectAsync();
        this.peer.Hold();

        // The first place is stuck on its way out; while it is, places and a change pile up.
        this.prompter.Move(0.1);
        await WaitFor(() => this.peer.Holding == 1);
        for (var i = 2; i <= 5; i++)
        {
            this.time.Advance(TeleprompterModule.PositionEvery);
            this.prompter.Move(i / 10.0);
        }
        this.prompter.Change(this.prompter.View with { Running = true, Progress = 0.55 });
        this.time.Advance(TeleprompterModule.PositionEvery);
        this.prompter.Move(0.6);
        this.time.Advance(TeleprompterModule.PositionEvery);
        this.prompter.Move(0.7);

        this.peer.Release();
        await WaitFor(() => this.peer.Sent.Count == 4);
        await Task.Delay(50);

        // The stuck place, then only the latest state and the latest place: never the ones in between.
        var after = this.peer.Sent.Skip(1).Select(f => (f.T, f.P)).ToList();
        Assert.Equal([(TeleprompterMessages.Pos, 0.1), (TeleprompterMessages.State, 0.55), (TeleprompterMessages.Pos, 0.7)], after);
    }

    [Fact]
    public async Task APhoneThatLeavesIsForgotten()
    {
        await this.ConnectAsync();
        this.peer.Leave();
        await this.run!;
        Assert.Equal(0, this.module.Readers);

        // Nothing to send to, and nothing fails.
        this.prompter.Move(0.9);
        this.prompter.Change(this.prompter.View with { Running = true });
        Assert.Single(this.peer.Sent);
    }
}

/// <summary>The teleprompter module through the real server: the socket at its route, a command, hidden and revoked.</summary>
public sealed class TeleprompterSocketTests : IAsyncLifetime
{
    readonly FakeHost host = new();
    readonly FakeTeleprompter prompter = new();
    readonly TeleprompterModule module;
    readonly MemoryDeviceStore store = new();
    readonly FakeTimeProvider time = new(DateTimeOffset.Parse("2026-12-08T12:00:00Z"));
    DeckServer server = null!;
    HttpClient http = null!;
    string origin = "";

    public TeleprompterSocketTests() => this.module = new TeleprompterModule(this.prompter, this.time, NullLogger.Instance);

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

    async Task<ClientWebSocket> AuthedAsync(string token)
    {
        var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("Origin", this.origin);
        await socket.ConnectAsync(new Uri($"ws://127.0.0.1:{this.server.Port}{TeleprompterRoutes.Socket}"), TestContext.Current.CancellationToken);
        await SendAsync(socket, JsonSerializer.Serialize(new SocketAuth(DeckSockets.Auth, token), DeckJson.Default.SocketAuth));
        return socket;
    }

    static Task SendAsync(ClientWebSocket socket, string text)
        => socket.SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, true, CancellationToken.None);

    /// <summary>The next frame; null once the server has closed (its close status is then on the socket).</summary>
    static async Task<TeleprompterFrame?> ReceiveAsync(ClientWebSocket socket)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var buffer = new byte[8192];
        try
        {
            var result = await socket.ReceiveAsync(buffer, timeout.Token);
            if (result.MessageType != WebSocketMessageType.Close)
                return JsonSerializer.Deserialize(Encoding.UTF8.GetString(buffer, 0, result.Count), TeleprompterJson.Default.TeleprompterFrame);
            if (socket.State == WebSocketState.CloseReceived)
                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
            return null;
        }
        catch (WebSocketException)
        {
            return null;
        }
    }

    static async Task WaitFor(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
            await Task.Delay(20);
        Assert.True(condition());
    }

    [Fact]
    public async Task APairedPhoneReadsAlongAndDrives()
    {
        var (token, _) = await this.PairAsync();
        using var socket = await this.AuthedAsync(token);
        var state = await ReceiveAsync(socket);
        Assert.Equal(TeleprompterMessages.State, state?.T);
        Assert.Equal(this.prompter.View.Script, state?.Script);

        await SendAsync(socket, JsonSerializer.Serialize(new TeleprompterFrame(TeleprompterMessages.Do, Do: TeleprompterCommands.Seek, P: 0.75), TeleprompterJson.Default.TeleprompterFrame));
        await WaitFor(() => this.prompter.Commands.Count == 1);
        Assert.Equal(new TeleprompterCommand(TeleprompterAction.Seek, 0.75), this.prompter.Commands[0]);

        this.prompter.Move(0.8);
        var pos = await ReceiveAsync(socket);
        Assert.Equal(TeleprompterMessages.Pos, pos?.T);
        Assert.Equal(0.8, pos?.P);
    }

    [Fact]
    public async Task HiddenFromPhonesItClosesAsGone()
    {
        var (token, _) = await this.PairAsync();
        using var socket = await this.AuthedAsync(token);
        await ReceiveAsync(socket);

        this.server.Options.HiddenPages = [TeleprompterRoutes.Module];
        this.server.RefreshPages();

        Assert.Null(await ReceiveAsync(socket));
        Assert.Equal(DeckSockets.GoneCode, (int?)socket.CloseStatus);
        await WaitFor(() => this.module.Readers == 0);
    }

    [Fact]
    public async Task ARevokedPhoneIsLetGo()
    {
        var (token, deviceId) = await this.PairAsync();
        using var socket = await this.AuthedAsync(token);
        await ReceiveAsync(socket);
        Assert.Equal(1, this.module.Readers);

        this.server.Revoke(deviceId);
        await WaitFor(() => this.module.Readers == 0);
    }
}

/// <summary>The phone app's Prompter page, as its library registers it.</summary>
public sealed class PrompterPageTests
{
    [Fact]
    public void ThePageIsPrompterOverBothItsModules()
    {
        var services = new ServiceCollection().AddLogging().AddLocalization();
        services.AddPrompterPage();
        var page = services.BuildServiceProvider().GetRequiredService<DeckPages>().All.Single();

        Assert.Equal("prompter", page.Id);
        Assert.Equal(["teleprompter", "presenter"], page.Modules);
        Assert.Equal(typeof(PrompterPage), page.Component);
        // Shown with either chip running; hidden with neither.
        Assert.True(page.IsShown(["teleprompter"]));
        Assert.True(page.IsShown(["presenter"]));
        Assert.False(page.IsShown(["remote"]));
    }
}

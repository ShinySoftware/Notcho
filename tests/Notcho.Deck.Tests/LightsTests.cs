using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Notcho.Deck.Pages.Lights;
using Notcho.Deck.Server;
using Notcho.Deck.Web;
using Notcho.Lighting;
using Notcho.Services;

namespace Notcho.Deck.Tests;

/// <summary>The lights as the Lights page's module sees them: a list the tests set, the commands sent, and the event.</summary>
sealed class FakeLights : ILightsSource
{
    public static readonly Light Lamp = new("hue", "1", "Lamp", LightCapabilities.OnOff | LightCapabilities.Brightness | LightCapabilities.Color | LightCapabilities.ColorTemperature, "Hue go", "Living room");
    public static readonly Light Strip = new("govee", "AA", "Strip", LightCapabilities.OnOff | LightCapabilities.Brightness | LightCapabilities.Color, "H6159", "living room", "192.168.1.40");
    public static readonly Light Key = new("elgato", "K", "Key Light", LightCapabilities.OnOff | LightCapabilities.Brightness | LightCapabilities.ColorTemperature, "Elgato Key Light", "Office");
    public static readonly Light Beam = new("litra", "B", "Beam", LightCapabilities.OnOff | LightCapabilities.Brightness | LightCapabilities.ColorTemperature, "Litra Beam");

    readonly List<(string Target, LightCommand Command)> sent = [];
    readonly List<string> recalled = [];

    public List<Light> List { get; set; } = [Lamp, Strip, Key, Beam];

    public Dictionary<string, LightState> States { get; } = new()
    {
        [Lamp.Key] = new LightState(true, 0.4, RgbColor.Red),
        [Strip.Key] = new LightState(true, 0.8, new RgbColor(0, 0, 255)),
        [Key.Key] = new LightState(false, 0.3, null, 4000)
    };

    public IReadOnlyList<Light> Lights => this.List;

    public IReadOnlyList<LightScene> Scenes { get; set; } = [new LightScene("hue:abc", "Relax", "Living room")];

    public bool HasSetup => this.List.Count > 0;

    public int Reads { get; private set; }

    public IReadOnlyList<(string Target, LightCommand Command)> Sent
    {
        get
        {
            lock (this.sent)
                return this.sent.ToList();
        }
    }

    public IReadOnlyList<string> Recalled
    {
        get
        {
            lock (this.recalled)
                return this.recalled.ToList();
        }
    }

    public LightState? StateOf(Light light) => this.States.GetValueOrDefault(light.Key);

    public Task SetAsync(string? target, LightCommand command)
    {
        lock (this.sent)
            this.sent.Add((target ?? "", command));
        return Task.CompletedTask;
    }

    public Task RecallSceneAsync(string scene)
    {
        lock (this.recalled)
            this.recalled.Add(scene);
        return Task.CompletedTask;
    }

    public Task ReadAsync(bool scenes)
    {
        this.Reads++;
        return Task.CompletedTask;
    }

    public event EventHandler? Changed;

    /// <summary>Something changed (a key, a dial, the light's own app as a read found it).</summary>
    public void Change(Action<FakeLights> change)
    {
        change(this);
        this.Changed?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>A phone on the Lights page with no server: what the module pushed to it, in order.</summary>
sealed class LightsListener(string id = "connection-1") : ILightsListener
{
    readonly List<LightsView> sent = [];

    public string Id => id;

    public Task ChangedAsync(LightsView view)
    {
        lock (this.sent)
            this.sent.Add(view);
        return Task.CompletedTask;
    }

    public IReadOnlyList<LightsView> Sent
    {
        get
        {
            lock (this.sent)
                return this.sent.ToList();
        }
    }
}

public sealed class LightsCommandTests
{
    [Fact]
    public void ABrightnessIsKeptToOnePercentToFull()
    {
        Assert.Equal(new LightsCommand(LightsAction.Brightness, "all", Brightness: 1), new LightsCommand(LightsAction.Brightness, "all", Brightness: 3).Checked());
        Assert.Equal(new LightsCommand(LightsAction.Brightness, "all", Brightness: 0.01), new LightsCommand(LightsAction.Brightness, "all", Brightness: 0).Checked());
        Assert.Null(new LightsCommand(LightsAction.Brightness, "all", Brightness: Double.NaN).Checked());
    }

    [Fact]
    public void AColourIsHexAndOnlyWhatTheActionUsesIsCarried()
    {
        Assert.Equal(new LightsCommand(LightsAction.Colour, "hue:1", Colour: "#FF8800"), new LightsCommand(LightsAction.Colour, "hue:1", true, 0.5, "f80", 3000).Checked());
        Assert.Null(new LightsCommand(LightsAction.Colour, "hue:1", Colour: "orange").Checked());
        Assert.Equal(new LightsCommand(LightsAction.Power, "hue:1", On: true), new LightsCommand(LightsAction.Power, "hue:1", true, 0.5, "#FF0000", 3000).Checked());
        Assert.Equal(new LightsCommand(LightsAction.White, "hue:1", Kelvin: LightsCommand.MaximumKelvin), new LightsCommand(LightsAction.White, "hue:1", Kelvin: 50000).Checked());
    }

    [Fact]
    public void NonsenseIsDropped()
    {
        Assert.Null(new LightsCommand((LightsAction)42, "all").Checked());
        Assert.Null(new LightsCommand(LightsAction.Power, "").Checked());
        Assert.Null(new LightsCommand(LightsAction.Power, new string('x', LightsCommand.MaxTargetLength + 1)).Checked());
    }

    [Fact]
    public void TheViewAndACommandGoOverTheWireWhole()
    {
        var lights = new FakeLights();
        var view = LightsModule.View(lights.List, lights.StateOf, lights.Scenes);
        var back = JsonSerializer.Deserialize(JsonSerializer.Serialize(view, LightsJson.Default.LightsView), LightsJson.Default.LightsView);
        Assert.True(view.SameAs(back));

        var command = new LightsCommand(LightsAction.White, "room:Office", Kelvin: 3200);
        Assert.Equal(command, JsonSerializer.Deserialize(JsonSerializer.Serialize(command, LightsJson.Default.LightsCommand), LightsJson.Default.LightsCommand));
    }
}

public sealed class LightColoursTests
{
    [Theory]
    [InlineData(0, 1, "#FF0000")]
    [InlineData(120, 1, "#00FF00")]
    [InlineData(240, 1, "#0000FF")]
    [InlineData(360, 1, "#FF0000")]
    [InlineData(-60, 1, "#FF00FF")]
    [InlineData(30, 0, "#FFFFFF")]
    [InlineData(240, 0.5, "#8080FF")]
    public void AHueAndSaturationMakeAColour(double hue, double saturation, string colour)
        => Assert.Equal(colour, LightColours.FromHueSaturation(hue, saturation));

    [Fact]
    public void AColourGivesItsHueAndSaturationBack()
    {
        var (hue, saturation) = LightColours.HueSaturation("#8080FF");
        Assert.Equal(240, hue, 0.5);
        Assert.Equal(0.5, saturation, 0.01);
        Assert.Equal(LightColours.FromHueSaturation(hue, saturation), "#8080FF");
        Assert.Equal((0d, 0d), LightColours.HueSaturation("#777777"));
        Assert.Equal((0d, 0d), LightColours.HueSaturation("not a colour"));
    }

    [Fact]
    public void AWarmWhiteLooksOrangeAndACoolOneWhite()
    {
        var (r, g, b) = KeyFaces.Rgb(LightColours.FromKelvin(2000));
        Assert.Equal(255, r);
        Assert.True(b < g && g < r);
        Assert.Equal("#FFFFFF", LightColours.FromKelvin(6600));
    }
}

public sealed class LightsSenderTests
{
    [Fact]
    public async Task WhileOneIsOnItsWayOnlyTheLatestWaitsAndItIsAlwaysSent()
    {
        var sent = new List<(string Target, LightCommand Command)>();
        var first = new TaskCompletionSource();
        var sender = new LightsSender(async (target, command) =>
        {
            int count;
            lock (sent)
            {
                sent.Add((target, command));
                count = sent.Count;
            }
            if (count == 1)
                await first.Task;
        }, NullLogger.Instance);

        sender.Post("room:Office", LightCommand.Dim(0.1));
        await TestPairing.WaitFor(() => Count(sent) == 1);
        // A finger dragging: each step replaces the one before while the first is on its way.
        for (var i = 2; i <= 9; i++)
            sender.Post("room:Office", LightCommand.Dim(i / 10.0));
        await Task.Delay(50);
        Assert.Equal(1, Count(sent));

        first.SetResult();
        await TestPairing.WaitFor(() => !sender.IsBusy);
        Assert.Equal([0.1, 0.9], sent.Select(s => s.Command.Brightness!.Value));
    }

    [Fact]
    public async Task EachTargetGoesOnItsOwn()
    {
        var sent = new List<string>();
        var hold = new TaskCompletionSource();
        var sender = new LightsSender(async (target, _) =>
        {
            lock (sent)
                sent.Add(target);
            if (target == "hue:1")
                await hold.Task;
        }, NullLogger.Instance);

        sender.Post("hue:1", LightCommand.Dim(0.5));
        sender.Post("govee:AA", LightCommand.Dim(0.5));
        await TestPairing.WaitFor(() => Count(sent) == 2);
        hold.SetResult();
        await TestPairing.WaitFor(() => !sender.IsBusy);
    }

    [Fact]
    public async Task AFailureDoesNotStopTheNextOne()
    {
        var sent = 0;
        var sender = new LightsSender((_, _) =>
        {
            Interlocked.Increment(ref sent);
            throw new InvalidOperationException("No lights");
        }, NullLogger.Instance);
        sender.Post("all", LightCommand.Dim(0.5));
        await TestPairing.WaitFor(() => !sender.IsBusy);
        sender.Post("all", LightCommand.Dim(0.6));
        await TestPairing.WaitFor(() => Volatile.Read(ref sent) == 2);
    }

    [Fact]
    public void WaitingCommandsMergeTheLaterWinning()
    {
        var colour = new LightCommand { On = true, Color = RgbColor.Red };
        Assert.Equal(new LightCommand { On = true, Brightness = 0.3, Color = RgbColor.Red }, LightsSender.Merge(LightCommand.Dim(0.3), colour));
        // A white after a colour drops the colour, and the other way round.
        Assert.Equal(new LightCommand { On = true, ColorTemperatureKelvin = 3000 }, LightsSender.Merge(colour, new LightCommand { On = true, ColorTemperatureKelvin = 3000 }));
        Assert.Equal(colour, LightsSender.Merge(new LightCommand { On = true, ColorTemperatureKelvin = 3000 }, colour));
        // Off drops everything: a light that's off takes nothing else.
        Assert.Equal(new LightCommand { On = false }, LightsSender.Merge(LightCommand.Dim(0.3), new LightCommand { On = false }));
        Assert.Equal(LightCommand.Dim(0.3), LightsSender.Merge(new LightCommand { On = false }, LightCommand.Dim(0.3)));
    }

    static int Count<T>(List<T> list)
    {
        lock (list)
            return list.Count;
    }
}

public sealed class LightsModuleTests : IDisposable
{
    readonly FakeLights lights = new();
    readonly FakeTimeProvider time = new(DateTimeOffset.Parse("2026-12-12T12:00:00Z"));
    readonly LightsModule module;
    readonly LightsListener listener = new();

    public LightsModuleTests() => this.module = new LightsModule(this.lights, "Lights", this.time, NullLogger.Instance);

    public void Dispose() => this.module.Leave(this.listener.Id);

    async Task JoinAsync()
    {
        this.module.Join(this.listener);
        await TestPairing.WaitFor(() => this.listener.Sent.Count == 1);
    }

    [Fact]
    public void EveryLightThenEachRoomIgnoringCaseThenTheLightsRoomByRoom()
    {
        var view = LightsModule.View(this.lights.List, this.lights.StateOf, this.lights.Scenes);
        Assert.Equal(["all", "room:Living room", "room:Office"], view.Groups.Select(g => g.Key));
        Assert.Equal(["Lamp", "Strip", "Key Light", "Beam"], view.Lights.Select(l => l.Name));

        var living = view.Groups[1];
        Assert.Equal(2, living.Count);
        Assert.True(living.On);
        // What's on, averaged; the first light on a colour gives the room's.
        Assert.Equal(0.6, living.Brightness);
        Assert.Equal("#FF0000", living.Colour);
        Assert.True(living.Colours);
        // Hue's whites and Govee's: the room's strip covers both.
        Assert.Equal((2000, 9000), (living.KelvinMinimum, living.KelvinMaximum));

        var office = view.Groups[2];
        Assert.False(office.On);
        Assert.Equal(0.3, office.Brightness);
        Assert.False(office.Colours);
        Assert.Equal((2900, 7000), (office.KelvinMinimum, office.KelvinMaximum));

        var beam = view.Lights.Single(l => l.Name == "Beam");
        // Never read or set: shown at full, and said to show what was last set (a Litra can't say).
        Assert.False(beam.Known);
        Assert.False(beam.Reports);
        Assert.Equal((2700, 6500), (beam.KelvinMinimum, beam.KelvinMaximum));
        Assert.Equal("Logitech Litra Beam", beam.Kind);
        Assert.Equal("Relax", Assert.Single(view.Scenes).Name);
    }

    [Fact]
    public async Task ACommandGoesToTheRoomOrTheLightItNames()
    {
        await this.JoinAsync();
        this.module.Do(new LightsCommand(LightsAction.Brightness, "room:Living room", Brightness: 0.5));
        this.module.Do(new LightsCommand(LightsAction.Power, "hue:1", On: false));
        this.module.Do(new LightsCommand(LightsAction.Colour, "all", Colour: "#00ff00"));
        await TestPairing.WaitFor(() => this.lights.Sent.Count == 3);

        Assert.Contains(("room:Living room", LightCommand.Dim(0.5)), this.lights.Sent);
        Assert.Contains(("hue:1", new LightCommand { On = false }), this.lights.Sent);
        Assert.Contains(("all", new LightCommand { On = true, Color = RgbColor.Green }), this.lights.Sent);
    }

    [Fact]
    public async Task AWhiteIsKeptToWhatTheTargetsLightsTake()
    {
        await this.JoinAsync();
        this.module.Do(new LightsCommand(LightsAction.White, "room:Office", Kelvin: 2000));
        this.module.Do(new LightsCommand(LightsAction.White, "litra:B", Kelvin: 9000));
        await TestPairing.WaitFor(() => this.lights.Sent.Count == 2);
        Assert.Contains(("room:Office", new LightCommand { On = true, ColorTemperatureKelvin = 2900 }), this.lights.Sent);
        Assert.Contains(("litra:B", new LightCommand { On = true, ColorTemperatureKelvin = 6500 }), this.lights.Sent);
    }

    [Fact]
    public async Task OnlyLightsAndScenesThereAreCanBeNamed()
    {
        await this.JoinAsync();
        this.module.Do(new LightsCommand(LightsAction.Power, "hue:9", On: true));
        this.module.Do(new LightsCommand(LightsAction.Power, "room:Garage", On: true));
        this.module.Do(new LightsCommand(LightsAction.Colour, "all", Colour: "blue"));
        this.module.Do(new LightsCommand(LightsAction.Scene, "hue:made-up"));
        await Task.Delay(50);
        Assert.Empty(this.lights.Sent);
        Assert.Empty(this.lights.Recalled);

        this.module.Do(new LightsCommand(LightsAction.Scene, "hue:abc"));
        await TestPairing.WaitFor(() => this.lights.Recalled.Count == 1);
    }

    [Fact]
    public async Task APhoneGetsTheLightsOnJoiningAndAfterABurstOfChangesSettles()
    {
        await this.JoinAsync();
        Assert.True(this.listener.Sent[0].Groups[0].On);

        // A dial turned: the lights say so several times.
        for (var i = 0; i < 3; i++)
            this.lights.Change(l => l.States[FakeLights.Lamp.Key] = new LightState(false, 0.4));
        await Task.Delay(50);
        Assert.Single(this.listener.Sent);

        this.time.Advance(LightsModule.Settle);
        await TestPairing.WaitFor(() => this.listener.Sent.Count == 2);
        Assert.False(this.listener.Sent[1].Lights.Single(l => l.Key == "hue:1").On);

        // Nothing a phone shows moved: nothing sent.
        this.lights.Change(_ => { });
        this.time.Advance(LightsModule.Settle);
        await Task.Delay(50);
        Assert.Equal(2, this.listener.Sent.Count);
    }

    [Fact]
    public async Task TheLightsAreReadOnJoiningAndEverySoOftenWhileAPhoneIsOn()
    {
        await this.JoinAsync();
        await TestPairing.WaitFor(() => this.lights.Reads == 1);
        this.time.Advance(LightsModule.PollEvery);
        await TestPairing.WaitFor(() => this.lights.Reads == 2);

        this.module.Leave(this.listener.Id);
        this.time.Advance(LightsModule.PollEvery);
        await Task.Delay(50);
        Assert.Equal(2, this.lights.Reads);
        Assert.Equal(0, this.module.Listeners);
    }

    [Fact]
    public void OfferedOnceThereAreLightsBehindTheLightsGrant()
    {
        Assert.True(this.module.IsShown);
        Assert.Equal("lights", this.module.Grant);
        var said = 0;
        this.module.Changed += (_, _) => said++;
        this.lights.Change(l => l.List = []);
        Assert.False(this.module.IsShown);
        Assert.Equal(1, said);
        this.lights.Change(_ => { });
        Assert.Equal(1, said);
    }
}

public sealed class LightsHubTests : IAsyncLifetime
{
    readonly FakeHost host = new();
    readonly FakeLights lights = new();
    readonly LightsModule module;
    readonly MemoryDeviceStore store = new();
    readonly FakeTimeProvider time = new(DateTimeOffset.Parse("2026-12-12T12:00:00Z"));
    DeckServer server = null!;
    HttpClient http = null!;

    public LightsHubTests() => this.module = new LightsModule(this.lights, "Lights", this.time, NullLogger.Instance);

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
        this.http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{this.server.Port}/") };
    }

    public async ValueTask DisposeAsync()
    {
        this.http.Dispose();
        await this.server.DisposeAsync();
    }

    [Fact]
    public async Task APairedPhoneSeesTheLightsAndSetsThem()
    {
        var (token, _) = await this.server.PairAsync(this.http);
        await using var phone = HubPhone<ILightsHub>.For(LightsRoutes.Module, this.server);
        var views = new List<LightsView>();
        phone.Hub.Changed += view =>
        {
            lock (views)
                views.Add(view);
        };
        await phone.ConnectAsync(this.server, token);
        await phone.Hub.Join();
        await TestPairing.WaitFor(() => Count(views) == 1);
        Assert.Equal(4, views[0].Lights.Length);

        await phone.Hub.Do(new LightsCommand(LightsAction.White, "room:Living room", Kelvin: 3000));
        await TestPairing.WaitFor(() => this.lights.Sent.Count == 1);
        Assert.Equal(("room:Living room", new LightCommand { On = true, ColorTemperatureKelvin = 3000 }), this.lights.Sent[0]);
    }

    [Fact]
    public async Task APhoneThatCantOpenTheWebSocketGetsTheHubOverItsEventStream()
    {
        var (token, deviceId) = await this.server.PairAsync(this.http);
        await using var phone = HubPhone<ILightsHub>.For(LightsRoutes.Module, this.server, sse: true);
        var views = new List<LightsView>();
        phone.Hub.Changed += view =>
        {
            lock (views)
                views.Add(view);
        };
        await phone.ConnectAsync(this.server, token);
        await phone.Hub.Join();
        await TestPairing.WaitFor(() => Count(views) == 1);

        await phone.Hub.Do(new LightsCommand(LightsAction.Power, "all", On: false));
        await TestPairing.WaitFor(() => this.lights.Sent.Count == 1);
        Assert.Equal(1, this.server.HubConnections);

        // Revoked: the line ends, as the socket would, with why.
        this.server.Revoke(deviceId);
        var ended = await phone.EndedAsync();
        Assert.EndsWith(DeckHubs.Unpaired, ended.Message);
    }

    [Fact]
    public async Task TheEventStreamTurnsAwayAnUnpairedPhoneAndAnotherSitesPage()
    {
        await using var stranger = HubPhone<ILightsHub>.For(LightsRoutes.Module, this.server, sse: true);
        var refused = await stranger.RefusedAsync(this.server, "not-a-token");
        Assert.Contains(DeckHubs.Unpaired, refused.Message);

        using var request = new HttpRequestMessage(HttpMethod.Post, DeckRoutes.Module(LightsRoutes.Module) + DeckRoutes.SseSegment + "/0123456789abcdef");
        request.Headers.TryAddWithoutValidation("Origin", "https://elsewhere.example");
        request.Content = new ByteArrayContent([0, 0, 0, 1, 1]);
        Assert.Equal(HttpStatusCode.Forbidden, (await this.http.SendAsync(request)).StatusCode);

        // A line that isn't there, from the page itself.
        using var mine = new HttpRequestMessage(HttpMethod.Post, DeckRoutes.Module(LightsRoutes.Module) + DeckRoutes.SseSegment + "/0123456789abcdef");
        mine.Headers.TryAddWithoutValidation("Origin", $"http://127.0.0.1:{this.server.Port}");
        mine.Content = new ByteArrayContent([0, 0, 0, 1, 1]);
        Assert.Equal(HttpStatusCode.NotFound, (await this.http.SendAsync(mine)).StatusCode);
    }

    static int Count<T>(List<T> list)
    {
        lock (list)
            return list.Count;
    }
}

/// <summary>The phone app's Lights page, as its library registers it.</summary>
public sealed class LightsPageTests
{
    [Fact]
    public void ThePageIsLightsOverItsModule()
    {
        var services = new ServiceCollection().AddLogging().AddLocalization();
        services.AddLightsPage();
        var page = services.BuildServiceProvider().GetRequiredService<DeckPages>().All.Single();

        Assert.Equal("lights", page.Id);
        Assert.Equal(["lights"], page.Modules);
        Assert.Equal(typeof(LightsPad), page.Component);
        Assert.True(page.IsShown(["lights"]));
        Assert.False(page.IsShown(["sound"]));
    }
}

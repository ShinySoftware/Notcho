using System.Net;
using System.Net.Http.Headers;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Notcho.Deck.Modules;
using Notcho.Deck.Server;
using Notcho.Services.Deck;
using Shiny.UniversalHubs;

namespace Notcho.Deck.Tests;

/// <summary>A deck with one key that runs, one that's turned off, an absolute dial and a jog wheel, and one picture.</summary>
sealed class FakeKeys : IDeckKeys
{
    public readonly List<string> Pressed = [];
    public readonly List<double> DialValues = [];
    public readonly List<int> DialTurns = [];
    public readonly List<string> From = [];
    public TimeSpan DialDelay = TimeSpan.Zero;
    public string Name = "Deck";

    public event EventHandler<DeckHostEvent>? Changed;

    public void Raise(DeckHostEvent e) => this.Changed?.Invoke(this, e);

    public DeckView Snapshot()
    {
        var face = new ResolvedFace("play", null, "#FFFFFF", "#1C1C1E", "Play");
        var key = new KeyView("play", KeyKind.Action, null, face, null, face, null, false, true, false, null, "Play");
        return new DeckView(5, 3, 1, "root", [new FolderView("root", this.Name, null, [key], [])], "Test", 1);
    }

    public Task<PressResult> PressAsync(string id, string deviceId, CancellationToken cancellationToken)
    {
        lock (this.Pressed)
        {
            this.Pressed.Add(id);
            this.From.Add(deviceId);
        }
        return Task.FromResult(id switch
        {
            "play" => PressResult.Ok,
            "script" => new PressResult(PressStatus.Disabled, "Scripts are off."),
            "broken" => new PressResult(PressStatus.Failed, "It broke."),
            _ => PressResult.NotFound
        });
    }

    /// <summary>What reached the deck of the phones' held keys, in order: "down talk", "up talk", "lost talk".</summary>
    public readonly List<string> Holds = [];

    public Task<PressResult> KeyDownAsync(string id, string deviceId, string holder, CancellationToken cancellationToken)
    {
        lock (this.Holds)
            this.Holds.Add($"down {id}");
        return Task.FromResult(id == "script" ? new PressResult(PressStatus.Disabled, "Scripts are off.") : PressResult.Ok);
    }

    public Task KeyUpAsync(string id, string holder, bool lost)
    {
        lock (this.Holds)
            this.Holds.Add($"{(lost ? "lost" : "up")} {id}");
        return Task.CompletedTask;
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

    public DeckFile? Image(string imageId) => imageId == "img" ? new DeckFile("image/png", new byte[] { 0x89, 0x50, 0x4E, 0x47 }) : null;
}

/// <summary>What one phone on the Deck page was told, in memory.</summary>
sealed class FakeKeysListener(string id) : IKeysListener
{
    public readonly List<DeckView> Layouts = [];
    public readonly List<StateEvent> States = [];
    public readonly List<DialEvent> Dials = [];

    public string Id => id;

    public Task LayoutAsync(DeckView deck)
    {
        lock (this.Layouts)
            this.Layouts.Add(deck);
        return Task.CompletedTask;
    }

    public Task StateAsync(StateEvent state)
    {
        lock (this.States)
            this.States.Add(state);
        return Task.CompletedTask;
    }

    public Task DialAsync(DialEvent dial)
    {
        lock (this.Dials)
            this.Dials.Add(dial);
        return Task.CompletedTask;
    }
}

public sealed class KeysModuleTests
{
    readonly FakeKeys keys = new();
    readonly KeysModule module;

    public KeysModuleTests() => this.module = new KeysModule(this.keys, () => "Deck", NullLogger.Instance);

    [Fact]
    public void A_phone_joining_is_given_the_whole_deck()
    {
        var deck = this.module.Join(new FakeKeysListener("a"));

        Assert.Equal("root", deck.RootId);
        Assert.Equal("play", deck.Folders.Single().Keys.Single()!.Id);
        Assert.Equal(1, this.module.Listeners);
    }

    [Fact]
    public async Task A_press_is_the_decks_answer_as_a_value()
    {
        Assert.Equal(KeyAnswer.Ok, await this.module.PressAsync("play", "phone"));
        Assert.Equal(KeyOutcome.NotFound, (await this.module.PressAsync("nope", "phone")).Outcome);
        var off = await this.module.PressAsync("script", "phone");
        Assert.Equal(KeyOutcome.Disabled, off.Outcome);
        Assert.Equal("Scripts are off.", off.Message);
        var broken = await this.module.PressAsync("broken", "phone");
        Assert.Equal(KeyOutcome.Failed, broken.Outcome);
        Assert.Equal("It broke.", broken.Message);
        Assert.Equal(["play", "nope", "script", "broken"], this.keys.Pressed);
        Assert.All(this.keys.From, from => Assert.Equal("phone", from));
    }

    [Fact]
    public async Task A_dial_that_isnt_on_the_deck_isnt_found()
    {
        Assert.Equal(KeyOutcome.NotFound, (await this.module.SetDialAsync("nope", 40, "phone")).Outcome);
        Assert.Equal(KeyOutcome.NotFound, (await this.module.TurnDialAsync("nope", 2, "phone")).Outcome);
    }

    [Fact]
    public async Task A_burst_of_dial_values_is_coalesced_and_the_last_one_wins()
    {
        this.keys.DialDelay = TimeSpan.FromMilliseconds(80);

        var sends = Enumerable.Range(1, 20).Select(async i =>
        {
            await Task.Delay(i * 5);
            Assert.Equal(KeyAnswer.Ok, await this.module.SetDialAsync("volume", i * 5, "phone"));
        });
        await Task.WhenAll(sends);

        lock (this.keys.DialValues)
        {
            Assert.True(this.keys.DialValues.Count < 20, $"{this.keys.DialValues.Count} sets for 20 values");
            Assert.Equal(100, this.keys.DialValues[^1]);
        }
        Assert.Empty(this.keys.DialTurns);
    }

    [Fact]
    public async Task A_fast_spin_of_a_jog_wheel_adds_up_into_a_few_turns()
    {
        this.keys.DialDelay = TimeSpan.FromMilliseconds(80);

        // Ten notches forward and three back, sent as fast as a thumb spins.
        var sends = Enumerable.Range(1, 13).Select(async i =>
        {
            await Task.Delay(i * 5);
            Assert.Equal(KeyAnswer.Ok, await this.module.TurnDialAsync("jog", i <= 10 ? 1 : -1, "phone"));
        });
        await Task.WhenAll(sends);

        lock (this.keys.DialTurns)
        {
            Assert.True(this.keys.DialTurns.Count < 13, $"{this.keys.DialTurns.Count} turns for 13 notches");
            Assert.Equal(7, this.keys.DialTurns.Sum());
        }
        Assert.Empty(this.keys.DialValues);
    }

    [Fact]
    public async Task A_turn_is_a_turn_not_a_value()
    {
        Assert.Equal(KeyAnswer.Ok, await this.module.TurnDialAsync("jog", -4, "phone"));

        Assert.Equal([-4], this.keys.DialTurns);
        Assert.Empty(this.keys.DialValues);
    }

    [Fact]
    public async Task Changes_reach_every_phone_joined_and_none_that_left()
    {
        var a = new FakeKeysListener("a");
        var b = new FakeKeysListener("b");
        this.module.Join(a);
        this.module.Join(b);
        this.module.Leave("b");

        this.keys.Raise(new DeckHostEvent(State: new StateEvent("play", true, true, null)));
        this.keys.Raise(new DeckHostEvent(Dial: new DialEvent("volume", 0, 100, 40, "40%", true, null)));
        this.keys.Name = "Moved";
        this.keys.Raise(DeckHostEvent.LayoutChanged);

        await TestPairing.WaitFor(() => a.Layouts.Count == 1);
        Assert.True(Assert.Single(a.States).IsActive);
        Assert.Equal(40, Assert.Single(a.Dials).Value);
        Assert.Equal("Moved", a.Layouts.Single().Folders.Single().Name);
        Assert.Empty(b.States);
        Assert.Empty(b.Layouts);
        Assert.Equal(1, this.module.Listeners);
    }

    [Fact]
    public async Task Pictures_are_the_modules_files()
    {
        var image = await this.module.GetAsync("phone", "img", CancellationToken.None);

        Assert.Equal("image/png", image!.ContentType);
        Assert.Null(await this.module.GetAsync("phone", "nope", CancellationToken.None));
    }
}

/// <summary>A phone on the Deck page through the real Deck server and the keys hub.</summary>
/// <summary>
/// A phone holding a held key: its down and up, numbered by the phone, put in order whichever arrives first, and called
/// off when the phone stops saying it's held or goes.
/// </summary>
public sealed class PhoneHoldsTests
{
    readonly FakeKeys keys = new();
    readonly FakeTimeProvider time = new(DateTimeOffset.Parse("2027-01-02T12:00:00Z"));
    readonly KeysModule module;

    public PhoneHoldsTests() => this.module = new KeysModule(this.keys, () => "Deck", NullLogger.Instance, this.time);

    [Fact]
    public async Task A_key_held_then_let_go_is_its_down_then_its_up()
    {
        this.module.KeyDown("c", "phone", "talk", 1);
        Assert.Equal(1, this.module.Held);

        var answer = await this.module.KeyUpAsync("c", "phone", "talk", 1);

        Assert.Equal(KeyOutcome.Ok, answer.Outcome);
        Assert.Equal(["down talk", "up talk"], this.keys.Holds);
        Assert.Equal(0, this.module.Held);
    }

    [Fact]
    public async Task An_up_that_arrives_before_its_down_is_a_tap_and_the_late_down_is_passed_over()
    {
        await this.module.KeyUpAsync("c", "phone", "talk", 1);
        this.module.KeyDown("c", "phone", "talk", 1);

        Assert.Equal(["down talk", "up talk"], this.keys.Holds);
        Assert.Equal(0, this.module.Held);
    }

    [Fact]
    public async Task Saying_its_still_held_keeps_it_and_an_older_press_is_passed_over()
    {
        this.module.KeyDown("c", "phone", "talk", 2);
        for (var i = 0; i < 8; i++)
        {
            this.time.Advance(TimeSpan.FromMilliseconds(500));
            this.module.KeyDown("c", "phone", "talk", 2);
        }
        this.module.KeyDown("c", "phone", "talk", 1);
        await this.module.KeyUpAsync("c", "phone", "talk", 1);

        Assert.Equal(["down talk"], this.keys.Holds);
        Assert.Equal(1, this.module.Held);
    }

    [Fact]
    public async Task A_key_the_phone_stops_saying_is_held_is_called_off_and_its_up_then_does_nothing()
    {
        this.module.KeyDown("c", "phone", "talk", 1);
        this.time.Advance(TimeSpan.FromSeconds(1.5));
        Assert.Equal(["down talk"], this.keys.Holds);

        this.time.Advance(TimeSpan.FromSeconds(1.5));
        Assert.Equal(["down talk", "lost talk"], this.keys.Holds);

        await this.module.KeyUpAsync("c", "phone", "talk", 1);
        Assert.Equal(["down talk", "lost talk"], this.keys.Holds);
    }

    [Fact]
    public void Every_key_a_phone_holds_is_called_off_as_its_connection_ends_and_no_other_phones()
    {
        this.module.Join(new FakeKeysListener("c"));
        this.module.KeyDown("c", "phone", "talk", 1);
        this.module.KeyDown("c", "phone", "pen", 2);
        this.module.KeyDown("d", "tablet", "talk", 1);

        this.module.Leave("c");

        Assert.Equal(["down talk", "down pen", "down talk", "lost talk", "lost pen"], this.keys.Holds);
        Assert.Equal(1, this.module.Held);
    }

    [Fact]
    public async Task A_new_press_while_one_is_still_down_lets_the_old_one_go_first()
    {
        this.module.KeyDown("c", "phone", "talk", 1);
        this.module.KeyDown("c", "phone", "talk", 2);
        await this.module.KeyUpAsync("c", "phone", "talk", 2);

        Assert.Equal(["down talk", "up talk", "down talk", "up talk"], this.keys.Holds);
    }

    [Fact]
    public async Task A_held_key_that_cant_run_says_why_as_its_let_go()
    {
        this.module.KeyDown("c", "phone", "script", 1);

        var answer = await this.module.KeyUpAsync("c", "phone", "script", 1);

        Assert.Equal(KeyOutcome.Disabled, answer.Outcome);
        Assert.Equal("Scripts are off.", answer.Message);
    }
}

public sealed class KeysHubTests : IAsyncLifetime
{
    readonly FakeKeys keys = new();
    readonly KeysModule module;
    readonly MemoryDeviceStore store = new();
    DeckServer server = null!;
    HttpClient http = null!;

    public KeysHubTests() => this.module = new KeysModule(this.keys, () => "Deck", NullLogger.Instance);

    public async ValueTask InitializeAsync()
    {
        this.server = new DeckServer(this.store, new DeckServerOptions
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_paired_phone_reads_the_deck_presses_keys_and_hears_them_change(bool sse)
    {
        var (token, deviceId) = await this.server.PairAsync(this.http);
        await using var phone = HubPhone<IKeysHub>.For(KeysRoutes.Module, this.server, sse: sse);
        var states = new List<StateEvent>();
        var layouts = new List<DeckView>();
        phone.Hub.State += (_, state) =>
        {
            lock (states)
                states.Add(state);
        };
        phone.Hub.Layout += deck =>
        {
            lock (layouts)
                layouts.Add(deck);
        };
        await phone.ConnectAsync(this.server, token);

        var deck = await phone.Hub.Join();
        Assert.Equal("Test", deck.ComputerName);

        Assert.Equal(KeyOutcome.Ok, (await phone.Hub.Press("play")).Outcome);
        Assert.Equal(KeyOutcome.NotFound, (await phone.Hub.Press("nope")).Outcome);
        var off = await phone.Hub.Press("script");
        Assert.Equal(KeyOutcome.Disabled, off.Outcome);
        Assert.Equal("Scripts are off.", off.Message);
        Assert.Equal(deviceId, this.keys.From[0]);

        Assert.Equal(KeyOutcome.Ok, (await phone.Hub.SetDial("volume", 140)).Outcome);
        Assert.Equal(KeyOutcome.Ok, (await phone.Hub.TurnDial("jog", -3)).Outcome);
        Assert.Equal([100d], this.keys.DialValues);
        Assert.Equal([-3], this.keys.DialTurns);

        this.keys.Raise(new DeckHostEvent(State: new StateEvent("play", true, true, null)));
        this.keys.Raise(DeckHostEvent.LayoutChanged);
        await TestPairing.WaitFor(() =>
        {
            lock (states)
            lock (layouts)
                return states.Count == 1 && layouts.Count == 1;
        });
        Assert.True(states[0].IsActive);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_paired_phone_holds_a_key_and_lets_it_go_and_one_that_goes_lets_go_of_everything(bool sse)
    {
        var (token, _) = await this.server.PairAsync(this.http);
        var phone = HubPhone<IKeysHub>.For(KeysRoutes.Module, this.server, sse: sse);
        await phone.ConnectAsync(this.server, token);
        await phone.Hub.Join();

        phone.Hub.KeyDown("talk", 1);
        await TestPairing.WaitFor(() => Held(this.keys).Contains("down talk"));
        Assert.Equal(KeyOutcome.Ok, (await phone.Hub.KeyUp("talk", 1)).Outcome);
        Assert.Equal(["down talk", "up talk"], Held(this.keys));

        phone.Hub.KeyDown("pen", 2);
        await TestPairing.WaitFor(() => Held(this.keys).Contains("down pen"));
        await phone.DisposeAsync();
        await TestPairing.WaitFor(() => Held(this.keys).Contains("lost pen"));
    }

    static List<string> Held(FakeKeys keys)
    {
        lock (keys.Holds)
            return [.. keys.Holds];
    }

    [Fact]
    public async Task A_keys_picture_comes_with_the_phones_token()
    {
        var (token, _) = await this.server.PairAsync(this.http);

        using var none = await this.http.GetAsync(DeckRoutes.File(KeysRoutes.Module, "img"));
        Assert.Equal(HttpStatusCode.Unauthorized, none.StatusCode);

        using var request = new HttpRequestMessage(HttpMethod.Get, DeckRoutes.File(KeysRoutes.Module, "img"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var image = await this.http.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, image.StatusCode);
        Assert.Equal("image/png", image.Content.Headers.ContentType?.MediaType);

        using var missing = new HttpRequestMessage(HttpMethod.Get, DeckRoutes.File(KeysRoutes.Module, "nope"));
        missing.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        Assert.Equal(HttpStatusCode.NotFound, (await this.http.SendAsync(missing)).StatusCode);
    }

    [Fact]
    public async Task A_phone_without_a_token_is_refused()
    {
        await using var phone = HubPhone<IKeysHub>.For(KeysRoutes.Module, this.server);
        await phone.RefusedAsync(this.server, "not-a-token");
    }

    [Fact]
    public async Task A_revoked_phone_is_closed()
    {
        var (token, deviceId) = await this.server.PairAsync(this.http);
        await using var phone = await HubPhone<IKeysHub>.ConnectedAsync(KeysRoutes.Module, this.server, token);
        await phone.Hub.Join();
        Assert.Equal(1, this.module.Listeners);

        this.server.Revoke(deviceId);

        await phone.EndedAsync();
        await TestPairing.WaitFor(() => this.module.Listeners == 0);
    }
}

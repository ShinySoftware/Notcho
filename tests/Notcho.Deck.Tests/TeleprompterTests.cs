using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Notcho.Deck.Pages.Prompter;
using Notcho.Deck.Server;
using Notcho.Deck.Web;
using Notcho.Services;
using Shiny.UniversalHubs;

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

    /// <summary>The scripts it kept, in order.</summary>
    public List<string> Edits { get; } = [];

    /// <summary>Playing: a script is refused, as the real one refuses it while rolling or following the voice.</summary>
    public bool Playing { get; set; }

    public Task<bool> EditAsync(string script)
    {
        if (this.Playing)
            return Task.FromResult(false);
        lock (this.Edits)
            this.Edits.Add(script);
        return Task.FromResult(true);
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
/// A phone reading along with no server: what the module pushed to it, in order. <see cref="Hold"/> makes pushing wait, as
/// a slow phone (or a link with back pressure) would.
/// </summary>
sealed class MemoryReader(string id = "connection-1") : ITeleprompterReader
{
    readonly List<object> sent = [];
    TaskCompletionSource? hold;
    int holding;

    public string Id => id;

    public Task ChangedAsync(TeleprompterView view) => this.AddAsync(view);

    public Task MovedAsync(TeleprompterPlace place) => this.AddAsync(place);

    async Task AddAsync(object pushed)
    {
        var hold = Volatile.Read(ref this.hold);
        if (hold != null)
        {
            Interlocked.Increment(ref this.holding);
            await hold.Task;
        }
        lock (this.sent)
            this.sent.Add(pushed);
    }

    /// <summary>Everything pushed: <see cref="TeleprompterView"/>s and <see cref="TeleprompterPlace"/>s.</summary>
    public IReadOnlyList<object> Sent
    {
        get
        {
            lock (this.sent)
                return this.sent.ToList();
        }
    }

    public IReadOnlyList<TeleprompterView> States => this.Sent.OfType<TeleprompterView>().ToList();

    public IReadOnlyList<TeleprompterPlace> Places => this.Sent.OfType<TeleprompterPlace>().ToList();

    /// <summary>Pushes that have been held up so far.</summary>
    public int Holding => Volatile.Read(ref this.holding);

    public void Hold() => Volatile.Write(ref this.hold, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));

    public void Release() => Interlocked.Exchange(ref this.hold, null)?.TrySetResult();
}

public sealed class TeleprompterModuleTests : IDisposable
{
    readonly FakeTeleprompter prompter = new();
    readonly FakeTimeProvider time = new(DateTimeOffset.Parse("2026-12-08T12:00:00Z"));
    readonly TeleprompterModule module;
    readonly MemoryReader reader = new();

    public TeleprompterModuleTests() => this.module = new TeleprompterModule(this.prompter, this.time, NullLogger.Instance);

    public void Dispose()
    {
        this.reader.Release();
        this.module.Leave(this.reader.Id);
    }

    async Task JoinAsync()
    {
        this.module.Join(this.reader);
        await TestPairing.WaitFor(() => this.reader.Sent.Count == 1);
    }

    [Fact]
    public void ItIsTheTeleprompterAndAlwaysShown()
    {
        Assert.Equal("teleprompter", this.module.Id);
        Assert.Equal(TeleprompterRoutes.Module, this.module.Id);
        Assert.True(this.module.IsShown);
        Assert.Equal("Prompter", this.module.Info.Name);
    }

    [Fact]
    public async Task APhoneGetsTheWholeStateOnJoining()
    {
        this.prompter.View = new TeleprompterView("One\nTwo three", true, 0.4, 0.02, 32, 24, true, true, new TeleprompterWord(2, 1, 4, 5));
        await this.JoinAsync();

        Assert.Equal(this.prompter.View, Assert.Single(this.reader.States));
        Assert.Equal(1, this.module.Readers);
    }

    [Fact]
    public async Task AnEmptyScriptIsStillSentForThePhoneToExplain()
    {
        this.prompter.View = this.prompter.View with { Script = "" };
        await this.JoinAsync();
        Assert.Equal("", Assert.Single(this.reader.States).Script);
        Assert.True(this.module.IsShown);
    }

    [Fact]
    public async Task AChangeSendsTheWholeStateAgain()
    {
        await this.JoinAsync();
        this.prompter.Change(this.prompter.View with { Script = "New words", Speed = 40, Running = true });

        await TestPairing.WaitFor(() => this.reader.States.Count == 2);
        var state = this.reader.States[1];
        Assert.Equal("New words", state.Script);
        Assert.Equal(40, state.Speed);
        Assert.True(state.Running);
    }

    [Theory]
    [InlineData(TeleprompterAction.Toggle)]
    [InlineData(TeleprompterAction.Restart)]
    [InlineData(TeleprompterAction.Faster)]
    [InlineData(TeleprompterAction.Slower)]
    [InlineData(TeleprompterAction.Bigger)]
    [InlineData(TeleprompterAction.Smaller)]
    [InlineData(TeleprompterAction.Back)]
    [InlineData(TeleprompterAction.Forward)]
    [InlineData(TeleprompterAction.ToggleListening)]
    public void EachCommandReachesTheTeleprompter(TeleprompterAction action)
    {
        this.module.Do(new TeleprompterCommand(action, 0.5));
        // Only a seek carries a place.
        Assert.Equal(new TeleprompterCommand(action), Assert.Single(this.prompter.Commands));
    }

    [Fact]
    public void ASeekIsKeptToTheScriptAndAnythingElseIsIgnored()
    {
        this.module.Do(new TeleprompterCommand(TeleprompterAction.Seek, 0.5));
        this.module.Do(new TeleprompterCommand(TeleprompterAction.Seek, 7));
        this.module.Do(new TeleprompterCommand(TeleprompterAction.Seek, -3));
        // Not commands: one the computer doesn't know, and a seek to nowhere.
        this.module.Do(new TeleprompterCommand((TeleprompterAction)99));
        this.module.Do(new TeleprompterCommand(TeleprompterAction.Seek, Double.NaN));
        this.module.Do(new TeleprompterCommand(TeleprompterAction.Toggle));

        Assert.Equal(
            [(TeleprompterAction.Seek, 0.5), (TeleprompterAction.Seek, 1), (TeleprompterAction.Seek, 0), (TeleprompterAction.Toggle, 0)],
            this.prompter.Commands.Select(c => (c.Action, c.Progress)));
    }

    [Fact]
    public async Task AScriptIsKeptWithItsLineBreaksMadePlain()
    {
        Assert.True(await this.module.EditAsync("One\r\nTwo\rThree"));
        Assert.Equal("One\nTwo\nThree", Assert.Single(this.prompter.Edits));
    }

    [Fact]
    public async Task AScriptIsRefusedWhilePlayingOrTooLong()
    {
        Assert.False(await this.module.EditAsync(new string('a', TeleprompterScript.MaxLength + 1)));
        this.prompter.Playing = true;
        Assert.False(await this.module.EditAsync("New words"));
        Assert.Empty(this.prompter.Edits);

        this.prompter.Playing = false;
        Assert.True(await this.module.EditAsync(new string('a', TeleprompterScript.MaxLength)));
    }

    [Fact]
    public async Task ThePlaceGoesOutAtMostOncePerInterval()
    {
        await this.JoinAsync();

        // The first move goes at once; the rest within the interval wait for its end and go as one, with the latest place.
        for (var i = 1; i <= 10; i++)
            this.prompter.Move(i / 100.0);
        await TestPairing.WaitFor(() => this.reader.Places.Count == 1);
        Assert.Equal(0.01, this.reader.Places[0].Progress);

        this.time.Advance(TimeSpan.FromMilliseconds(30));
        await Task.Delay(50);
        Assert.Single(this.reader.Places);

        this.time.Advance(TeleprompterModule.PositionEvery - TimeSpan.FromMilliseconds(30));
        await TestPairing.WaitFor(() => this.reader.Places.Count == 2);
        Assert.Equal(0.10, this.reader.Places[1].Progress);

        // Still: nothing more is sent.
        this.time.Advance(TimeSpan.FromSeconds(1));
        await Task.Delay(50);
        Assert.Equal(2, this.reader.Places.Count);

        // Long after the last, a move goes at once again.
        this.prompter.Move(0.5);
        await TestPairing.WaitFor(() => this.reader.Places.Count == 3);
        Assert.Equal(0.5, this.reader.Places[2].Progress);
    }

    [Fact]
    public async Task APlaceCarriesTheWordAndNotTheScript()
    {
        await this.JoinAsync();
        this.prompter.View = this.prompter.View with { Word = new TeleprompterWord(3, 1, 0, 6) };
        this.prompter.Move(0.3);

        await TestPairing.WaitFor(() => this.reader.Places.Count == 1);
        Assert.Equal(new TeleprompterPlace(0.3, 0, new TeleprompterWord(3, 1, 0, 6)), this.reader.Places[0]);
    }

    [Fact]
    public async Task ASlowPhoneSkipsToNow()
    {
        await this.JoinAsync();
        this.reader.Hold();

        // The first place is stuck on its way out; while it is, places and a change pile up.
        this.prompter.Move(0.1);
        await TestPairing.WaitFor(() => this.reader.Holding == 1);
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

        this.reader.Release();
        await TestPairing.WaitFor(() => this.reader.Sent.Count == 4);
        await Task.Delay(50);

        // The stuck place, then only the latest state and the latest place: never the ones in between.
        var after = this.reader.Sent.Skip(1).Select(p => p switch
        {
            TeleprompterView v => ("state", v.Progress),
            TeleprompterPlace m => ("place", m.Progress),
            _ => ("?", 0)
        }).ToList();
        Assert.Equal([("place", 0.1), ("state", 0.55), ("place", 0.7)], after);
    }

    [Fact]
    public async Task APhoneThatLeavesIsForgotten()
    {
        await this.JoinAsync();
        this.module.Leave(this.reader.Id);
        Assert.Equal(0, this.module.Readers);

        // Nothing to send to, and nothing fails.
        this.prompter.Move(0.9);
        this.prompter.Change(this.prompter.View with { Running = true });
        await Task.Delay(50);
        Assert.Single(this.reader.Sent);
    }
}

/// <summary>
/// The teleprompter module's hub through the real server, as the phone app reaches it: the token in the handshake, the
/// state on joining, a command, the place coalesced, and the connection closed when the page is hidden or the phone revoked.
/// </summary>
public sealed class TeleprompterHubTests : IAsyncLifetime
{
    readonly FakeHost host = new();
    readonly FakeTeleprompter prompter = new();
    readonly TeleprompterModule module;
    readonly MemoryDeviceStore store = new();
    readonly FakeTimeProvider time = new(DateTimeOffset.Parse("2026-12-08T12:00:00Z"));
    DeckServer server = null!;
    HttpClient http = null!;

    public TeleprompterHubTests() => this.module = new TeleprompterModule(this.prompter, this.time, NullLogger.Instance);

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

    /// <summary>A paired phone, connected and joined, hearing the hub's pushes.</summary>
    async Task<(HubPhone<ITeleprompterHub> Phone, List<TeleprompterView> States, List<TeleprompterPlace> Places, string DeviceId)> JoinedAsync()
    {
        var (token, deviceId) = await this.server.PairAsync(this.http);
        var phone = HubPhone<ITeleprompterHub>.For(TeleprompterRoutes.Module, this.server);
        var states = new List<TeleprompterView>();
        var places = new List<TeleprompterPlace>();
        phone.Hub.Changed += view =>
        {
            lock (states)
                states.Add(view);
        };
        phone.Hub.Moved += place =>
        {
            lock (places)
                places.Add(place);
        };
        await phone.ConnectAsync(this.server, token);
        await phone.Hub.Join();
        await TestPairing.WaitFor(() => Count(states) == 1);
        return (phone, states, places, deviceId);
    }

    static int Count<T>(List<T> list)
    {
        lock (list)
            return list.Count;
    }

    [Fact]
    public async Task APairedPhoneReadsAlongAndDrives()
    {
        var (phone, states, places, _) = await this.JoinedAsync();
        await using var _ = phone;
        Assert.Equal(this.prompter.View, states.Single());
        Assert.Equal(1, this.module.Readers);

        await phone.Hub.Do(new TeleprompterCommand(TeleprompterAction.Seek, 0.75));
        await TestPairing.WaitFor(() => this.prompter.Commands.Count == 1);
        Assert.Equal(new TeleprompterCommand(TeleprompterAction.Seek, 0.75), this.prompter.Commands[0]);

        this.prompter.Move(0.8);
        await TestPairing.WaitFor(() => Count(places) == 1);
        Assert.Equal(0.8, places[0].Progress);
    }

    [Fact]
    public async Task APairedPhoneEditsTheScriptUnlessItPlays()
    {
        var (phone, _, _, _) = await this.JoinedAsync();
        await using var _ = phone;

        Assert.True(await phone.Hub.Edit("Written on the phone"));
        Assert.Equal("Written on the phone", Assert.Single(this.prompter.Edits));

        this.prompter.Playing = true;
        Assert.False(await phone.Hub.Edit("Not while it rolls"));
        Assert.Single(this.prompter.Edits);
    }

    [Fact]
    public async Task PlacesAreCoalescedOnTheWire()
    {
        var (phone, _, places, _) = await this.JoinedAsync();
        await using var _ = phone;

        for (var i = 1; i <= 20; i++)
            this.prompter.Move(i / 100.0);
        await TestPairing.WaitFor(() => Count(places) == 1);
        await Task.Delay(100);
        Assert.Equal(1, Count(places));

        this.time.Advance(TeleprompterModule.PositionEvery);
        await TestPairing.WaitFor(() => Count(places) == 2);
        Assert.Equal([0.01, 0.20], places.Select(p => p.Progress));
    }

    [Fact]
    public async Task AnUnknownTokenIsTurnedAwayBeforeTheHub()
    {
        await using var phone = HubPhone<ITeleprompterHub>.For(TeleprompterRoutes.Module, this.server);
        Assert.EndsWith(DeckHubs.Unpaired, (await phone.RefusedAsync(this.server, "not-a-token")).Message);
        Assert.EndsWith(DeckHubs.Unpaired, (await phone.RefusedAsync(this.server, null)).Message);
        Assert.Equal(0, this.module.Readers);
        Assert.Equal(0, this.server.HubConnections);
    }

    [Fact]
    public async Task HiddenFromPhonesItDisconnectsAsGone()
    {
        var (phone, _, _, _) = await this.JoinedAsync();
        await using var _ = phone;

        this.server.Options.HiddenPages = [TeleprompterRoutes.Module];
        this.server.RefreshPages();

        Assert.Equal(DeckHubs.Gone, (await phone.EndedAsync()).Message);
        await TestPairing.WaitFor(() => this.module.Readers == 0);
    }

    [Fact]
    public async Task ARevokedPhoneIsLetGo()
    {
        var (phone, _, _, deviceId) = await this.JoinedAsync();
        await using var _ = phone;
        Assert.Equal(1, this.module.Readers);

        this.server.Revoke(deviceId);
        Assert.Equal(DeckHubs.Unpaired, (await phone.EndedAsync()).Message);
        await TestPairing.WaitFor(() => this.module.Readers == 0);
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

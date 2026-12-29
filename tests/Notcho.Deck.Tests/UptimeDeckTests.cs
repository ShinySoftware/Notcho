using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Notcho.Deck.Pages.Uptime;
using Notcho.Deck.Web;
using Notcho.Services;

namespace Notcho.Deck.Tests;

/// <summary>Uptime's watches, as the uptime module sees them: a board the tests set, the Check nows it was asked for, and its event.</summary>
sealed class FakeUptime : IDeckUptime
{
    readonly List<string?> checks = [];

    public UptimeBoard Board { get; set; } = new([new UptimeWatchView("w1", "API", UptimeCheck.Page, UptimeState.Up, UptimeWhy.None, 200, 120, 30, 40, false)], 0);

    public string PageName => "Uptime";

    public IReadOnlyList<string?> Checks
    {
        get
        {
            lock (this.checks)
                return this.checks.ToList();
        }
    }

    public UptimeBoard Snapshot() => this.Board;

    public void CheckNow(string? id)
    {
        lock (this.checks)
            this.checks.Add(id);
    }

    public event EventHandler? Changed;

    public void Change(UptimeBoard board)
    {
        this.Board = board;
        this.Changed?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>A phone on the Uptime page with no server: what the module pushed to it, in order.</summary>
sealed class MemoryUptimeListener(string id = "connection-1") : IUptimeListener
{
    readonly List<UptimeBoard> sent = [];

    public string Id => id;

    public Task ChangedAsync(UptimeBoard board)
    {
        lock (this.sent)
            this.sent.Add(board);
        return Task.CompletedTask;
    }

    public IReadOnlyList<UptimeBoard> Sent
    {
        get
        {
            lock (this.sent)
                return this.sent.ToList();
        }
    }
}

public sealed class UptimeModuleTests : IDisposable
{
    static readonly DateTimeOffset Now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    readonly FakeUptime uptime = new();
    readonly UptimeModule module;
    readonly MemoryUptimeListener listener = new();

    public UptimeModuleTests() => this.module = new UptimeModule(this.uptime, NullLogger.Instance);

    public void Dispose() => this.module.Leave(this.listener.Id);

    [Fact]
    public void ItIsTheUptimeModuleForAnyPairedPhone()
    {
        Assert.Equal("uptime", this.module.Id);
        Assert.True(this.module.IsShown);
        // Read only, and Check now only checks sooner: no grant to give phone by phone.
        Assert.Null(((Notcho.Deck.Modules.IDeckPageModule)this.module).Grant);
    }

    [Fact]
    public async Task APhoneHearsEveryWatchOnJoiningThenEachChange()
    {
        this.module.Join(this.listener);
        await WaitFor(() => this.listener.Sent.Count == 1);
        Assert.Equal("API", this.listener.Sent[0].Watches.Single().Title);

        var down = new UptimeBoard([new UptimeWatchView("w1", "API", UptimeCheck.Page, UptimeState.Down, UptimeWhy.Timeout, null, null, 0, null, false)], 1);
        this.uptime.Change(down);
        await WaitFor(() => this.listener.Sent.Count >= 2 && this.listener.Sent[^1] == down);
        Assert.Equal(1, this.module.Listeners);

        this.module.Leave(this.listener.Id);
        Assert.Equal(0, this.module.Listeners);
    }

    [Fact]
    public void CheckNowNamesOneWatchOrAll()
    {
        this.module.CheckNow("w1");
        this.module.CheckNow("");
        this.module.CheckNow(null);
        Assert.Equal(["w1", null, null], this.uptime.Checks);
    }

    [Fact]
    public void AWatchIsSentAsValuesWithHowLongAgoItWasChecked()
    {
        var watch = UptimeWatch.New("localhost:3000", kind: UptimeKind.Tcp);
        var last = new UptimeResult(Now.AddSeconds(-95), false, UptimeProblem.Refused);
        var view = UptimeModule.View(watch, new UptimeAssessment(UptimeHealth.Down, null, last), false, Now);
        Assert.Equal((UptimeCheck.Tcp, UptimeState.Down, UptimeWhy.Refused, 95), (view.Kind, view.State, view.Why, view.CheckedSecondsAgo));
        Assert.Equal("localhost:3000", view.Title);
        Assert.Null(view.Milliseconds);

        var up = UptimeModule.View(watch, new UptimeAssessment(UptimeHealth.Up, null, new UptimeResult(Now, true, Took: TimeSpan.FromMilliseconds(4.6))), true, Now);
        Assert.Equal((UptimeWhy.None, 5, 0, true), (up.Why, up.Milliseconds, up.CheckedSecondsAgo, up.Checking));

        var never = UptimeModule.View(watch, new UptimeAssessment(UptimeHealth.Unknown, null, null), false, Now);
        Assert.Null(never.CheckedSecondsAgo);
    }

    [Fact]
    public void TheBoardCountsWhatsWrong()
    {
        var a = UptimeWatch.New("https://a.example.com");
        var b = UptimeWatch.New("b.example.com", kind: UptimeKind.Dns);
        var board = UptimeModule.Board([(a, new UptimeAssessment(UptimeHealth.Down, null, null), false), (b, new UptimeAssessment(UptimeHealth.Failing, null, null), false)], Now);
        Assert.Equal(1, board.Wrong);
        Assert.Equal([a.Id, b.Id], board.Watches.Select(w => w.Id));
    }

    /// <summary>The wire's kinds, states and reasons are the chip's, name for name: one added to either is added to both.</summary>
    [Fact]
    public void TheWiresValuesMatchTheChipsByName()
    {
        Assert.Equal(Enum.GetNames<UptimeKind>(), Enum.GetNames<UptimeCheck>());
        Assert.Equal(Enum.GetNames<UptimeHealth>(), Enum.GetNames<UptimeState>());
        Assert.Equal(Enum.GetNames<UptimeProblem>(), Enum.GetNames<UptimeWhy>());
        Assert.All(Enum.GetValues<UptimeKind>(), k => Assert.Equal(k.ToString(), UptimeModule.Check(k).ToString()));
        Assert.All(Enum.GetValues<UptimeHealth>(), h => Assert.Equal(h.ToString(), UptimeModule.State(h).ToString()));
        Assert.All(Enum.GetValues<UptimeProblem>(), p => Assert.Equal(p.ToString(), UptimeModule.Why(p).ToString()));
    }

    [Fact]
    public void TheBoardSurvivesTheWire()
    {
        var board = this.uptime.Board;
        var json = JsonSerializer.Serialize(board, UptimeJson.Default.UptimeBoard);
        var back = JsonSerializer.Deserialize(json, UptimeJson.Default.UptimeBoard)!;
        Assert.Equal(board.Wrong, back.Wrong);
        Assert.Equal(board.Watches, back.Watches);
    }

    static async Task WaitFor(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
            await Task.Delay(10, TestContext.Current.CancellationToken);
        Assert.True(condition());
    }
}

/// <summary>The phone app's Uptime page, as its library registers it.</summary>
public sealed class UptimePageTests
{
    [Fact]
    public void ThePageIsUptimeOverItsModule()
    {
        var services = new ServiceCollection().AddLogging().AddLocalization();
        services.AddUptimePage();
        var page = services.BuildServiceProvider().GetRequiredService<DeckPages>().All.Single();

        Assert.Equal("uptime", page.Id);
        Assert.Equal(["uptime"], page.Modules);
        Assert.Equal(typeof(UptimeDeckPage), page.Component);
        Assert.True(page.IsShown(["uptime"]));
        Assert.False(page.IsShown(["music"]));
    }
}

using System.Net;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Notcho.Deck.Pages.Sound;
using Notcho.Deck.Server;
using Notcho.Deck.Web;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Deck.Tests;

/// <summary>The computer's sound devices as a head lists them: a list the tests set, what was asked of them, and the event.</summary>
sealed class FakeSoundDevices : ISoundDevices
{
    readonly List<string> calls = [];
    EventHandler? changed;

    public List<SoundDeviceInfo> List { get; set; } =
    [
        new("speakers", "MacBook Pro Speakers", AudioDirection.Output, true, 0.5f, true, false),
        new("hdmi", "Display", AudioDirection.Output, false, null, false, false),
        new("built-in-mic", "MacBook Pro Microphone", AudioDirection.Input, true, 0.6f, false, false),
        new("headset", "AirPods", AudioDirection.Input, false, 0.8f, true, false)
    ];

    public bool IsSupported { get; set; } = true;

    public int Listeners { get; private set; }

    /// <summary>What was asked, as "verb id direction value", in order.</summary>
    public IReadOnlyList<string> Calls
    {
        get
        {
            lock (this.calls)
                return this.calls.ToList();
        }
    }

    public IReadOnlyList<SoundDeviceInfo> Devices() => this.List.ToList();

    public void SetDefault(string id, AudioDirection direction)
    {
        this.Note($"default {id} {direction}");
        this.List = this.List.Select(d => d.Direction == direction ? d with { IsDefault = d.Id == id } : d).ToList();
    }

    public void SetVolume(string id, AudioDirection direction, float volume)
    {
        this.Note($"volume {id} {direction} {volume:0.##}");
        this.List = this.List.Select(d => d.Id == id && d.Direction == direction ? d with { Volume = volume } : d).ToList();
    }

    public void SetMuted(string id, AudioDirection direction, bool muted)
    {
        this.Note($"mute {id} {direction} {muted}");
        this.List = this.List.Select(d => d.Id == id && d.Direction == direction ? d with { IsMuted = muted } : d).ToList();
    }

    public event EventHandler? Changed
    {
        add
        {
            this.changed += value;
            this.Listeners++;
        }
        remove
        {
            this.changed -= value;
            this.Listeners--;
        }
    }

    /// <summary>Something changed on the computer, outside Notcho.</summary>
    public void Change(Func<List<SoundDeviceInfo>, List<SoundDeviceInfo>> change)
    {
        this.List = change(this.List);
        this.changed?.Invoke(this, EventArgs.Empty);
    }

    public void Clear()
    {
        lock (this.calls)
            this.calls.Clear();
    }

    void Note(string call)
    {
        lock (this.calls)
            this.calls.Add(call);
    }
}

/// <summary>A phone on the Sound page with no server: what the module pushed to it, in order.</summary>
sealed class SoundListener(string id = "connection-1") : ISoundListener
{
    readonly List<SoundView> sent = [];

    public string Id => id;

    public Task ChangedAsync(SoundView view)
    {
        lock (this.sent)
            this.sent.Add(view);
        return Task.CompletedTask;
    }

    public IReadOnlyList<SoundView> Sent
    {
        get
        {
            lock (this.sent)
                return this.sent.ToList();
        }
    }
}

public sealed class SoundCommandTests
{
    [Fact]
    public void ALevelIsKeptToNothingToFull()
    {
        Assert.Equal(new SoundCommand(SoundAction.SetVolume, SoundDirection.Output, "a", 1), new SoundCommand(SoundAction.SetVolume, SoundDirection.Output, "a", 3).Checked());
        Assert.Equal(new SoundCommand(SoundAction.SetVolume, SoundDirection.Input, "a", 0), new SoundCommand(SoundAction.SetVolume, SoundDirection.Input, "a", -1).Checked());
        Assert.Equal(new SoundCommand(SoundAction.SetVolume, SoundDirection.Input, "a", 0.42), new SoundCommand(SoundAction.SetVolume, SoundDirection.Input, "a", 0.42).Checked());
    }

    [Fact]
    public void NonsenseIsDropped()
    {
        Assert.Null(new SoundCommand(SoundAction.SetVolume, SoundDirection.Output, "a", Double.NaN).Checked());
        Assert.Null(new SoundCommand((SoundAction)42, SoundDirection.Output, "a").Checked());
        Assert.Null(new SoundCommand(SoundAction.SetDefault, (SoundDirection)9, "a").Checked());
        Assert.Null(new SoundCommand(SoundAction.SetDefault, SoundDirection.Output).Checked());
        Assert.Null(new SoundCommand(SoundAction.SetMuted, SoundDirection.Output, "").Checked());
        Assert.Null(new SoundCommand(SoundAction.SetDefault, SoundDirection.Output, new string('x', SoundCommand.MaxDeviceLength + 1)).Checked());
    }

    [Fact]
    public void OnlyWhatTheActionUsesIsCarried()
    {
        Assert.Equal(new SoundCommand(SoundAction.SetDefault, SoundDirection.Output, "a"), new SoundCommand(SoundAction.SetDefault, SoundDirection.Output, "a", 0.5, true).Checked());
        Assert.Equal(new SoundCommand(SoundAction.MuteDefault, SoundDirection.Input, Muted: true), new SoundCommand(SoundAction.MuteDefault, SoundDirection.Input, "a", 0.5, true).Checked());
        Assert.Equal(new SoundCommand(SoundAction.SetMuted, SoundDirection.Input, "a", Muted: true), new SoundCommand(SoundAction.SetMuted, SoundDirection.Input, "a", 0.5, true).Checked());
    }

    [Fact]
    public void TheViewGoesOverTheWireWhole()
    {
        var view = DeckSound.View(new FakeSoundDevices().List);
        var json = JsonSerializer.Serialize(view, SoundJson.Default.SoundView);
        var back = JsonSerializer.Deserialize(json, SoundJson.Default.SoundView);
        Assert.True(view.SameAs(back));
        Assert.Equal("speakers", back!.DefaultOutput?.Id);

        var command = new SoundCommand(SoundAction.SetVolume, SoundDirection.Input, "headset", 0.25);
        Assert.Equal(command, JsonSerializer.Deserialize(JsonSerializer.Serialize(command, SoundJson.Default.SoundCommand), SoundJson.Default.SoundCommand));
    }
}

public sealed class DeckSoundTests
{
    readonly FakeSoundDevices devices = new();
    readonly Dictionary<(AudioDirection, string), float> levels = [];

    void Run(SoundCommand command) => DeckSound.Run(this.devices, command, this.levels);

    [Fact]
    public void EachWayIsListedByName()
    {
        var view = DeckSound.View(this.devices.List);
        Assert.Equal(["Display", "MacBook Pro Speakers"], view.Outputs.Select(d => d.Name));
        Assert.Equal(["AirPods", "MacBook Pro Microphone"], view.Inputs.Select(d => d.Name));
        Assert.Equal("built-in-mic", view.DefaultInput?.Id);
    }

    [Fact]
    public void ADeviceWithNeitherALevelNorAMuteCantBeMuted()
    {
        var view = DeckSound.View(this.devices.List);
        Assert.False(view.Outputs.Single(d => d.Id == "hdmi").CanMute);
        Assert.Null(view.Outputs.Single(d => d.Id == "hdmi").Volume);
        // No mute of its own, but a level: muted by turning it down.
        Assert.True(view.Inputs.Single(d => d.Id == "built-in-mic").CanMute);
    }

    [Fact]
    public void TurnedDownToNothingWithoutAMuteCountsAsMuted()
    {
        Assert.True(DeckSound.IsMuted(new SoundDeviceInfo("m", "Mic", AudioDirection.Input, true, 0f, false, false)));
        Assert.False(DeckSound.IsMuted(new SoundDeviceInfo("s", "Speakers", AudioDirection.Output, true, 0f, true, false)));
        Assert.True(DeckSound.IsMuted(new SoundDeviceInfo("s", "Speakers", AudioDirection.Output, true, 0.4f, true, true)));
    }

    [Fact]
    public void ADeviceWithAMuteIsMutedWithIt()
    {
        this.Run(new SoundCommand(SoundAction.MuteDefault, SoundDirection.Output, Muted: true));
        Assert.Equal(["mute speakers Output True"], this.devices.Calls);
    }

    [Fact]
    public void ADeviceWithoutAMuteIsTurnedDownAndBackUpToWhereItWas()
    {
        this.Run(new SoundCommand(SoundAction.MuteDefault, SoundDirection.Input, Muted: true));
        Assert.Equal(0f, this.devices.List.Single(d => d.Id == "built-in-mic").Volume);
        // Muted twice: the level from before the first is still the one to go back to.
        this.Run(new SoundCommand(SoundAction.MuteDefault, SoundDirection.Input, Muted: true));
        this.Run(new SoundCommand(SoundAction.MuteDefault, SoundDirection.Input, Muted: false));
        Assert.Equal(0.6f, this.devices.List.Single(d => d.Id == "built-in-mic").Volume);
    }

    [Fact]
    public void ALevelNotKnownComesBackAtTheDefault()
    {
        this.devices.List = this.devices.List.Select(d => d.Id == "built-in-mic" ? d with { Volume = 0f } : d).ToList();
        this.Run(new SoundCommand(SoundAction.SetMuted, SoundDirection.Input, "built-in-mic", Muted: false));
        Assert.Equal(DeckSound.DefaultLevel, this.devices.List.Single(d => d.Id == "built-in-mic").Volume);
    }

    [Fact]
    public void RaisingAMutedDeviceUnmutesIt()
    {
        this.devices.List = this.devices.List.Select(d => d.Id == "speakers" ? d with { IsMuted = true } : d).ToList();
        this.Run(new SoundCommand(SoundAction.SetVolume, SoundDirection.Output, "speakers", 0.3));
        Assert.Equal(["volume speakers Output 0.3", "mute speakers Output False"], this.devices.Calls);
    }

    [Fact]
    public void TheDefaultIsMovedOneWayOnly()
    {
        this.Run(new SoundCommand(SoundAction.SetDefault, SoundDirection.Input, "headset"));
        Assert.Equal(["default headset Input"], this.devices.Calls);
        Assert.True(this.devices.List.Single(d => d.Id == "headset").IsDefault);
        Assert.True(this.devices.List.Single(d => d.Id == "speakers").IsDefault);
    }

    [Fact]
    public void NothingToMuteWhenThereIsNoDefault()
    {
        this.devices.List = this.devices.List.Where(d => d.Direction == AudioDirection.Output).ToList();
        this.Run(new SoundCommand(SoundAction.MuteDefault, SoundDirection.Input, Muted: true));
        Assert.Empty(this.devices.Calls);
    }
}

public sealed class SoundModuleTests : IDisposable
{
    readonly FakeSoundDevices devices = new();
    readonly FakeTimeProvider time = new(DateTimeOffset.Parse("2026-12-12T12:00:00Z"));
    readonly SoundModule module;
    readonly SoundListener listener = new();

    public SoundModuleTests() => this.module = new SoundModule(new DeckSound([this.devices], null!), this.time, NullLogger.Instance);

    public void Dispose() => this.module.Leave(this.listener.Id);

    async Task JoinAsync()
    {
        this.module.Join(this.listener);
        await TestPairing.WaitFor(() => this.listener.Sent.Count == 1);
    }

    [Fact]
    public async Task APhoneGetsTheDevicesOnJoiningAndAfterABurstOfChangesSettles()
    {
        await this.JoinAsync();
        Assert.Equal(2, this.listener.Sent[0].Outputs.Length);

        // Plugged in: the system says so several times.
        for (var i = 0; i < 3; i++)
            this.devices.Change(l => [.. l.Where(d => d.Id != "usb"), new SoundDeviceInfo("usb", "USB Headphones", AudioDirection.Output, false, 0.7f, true, false)]);
        await Task.Delay(50);
        Assert.Single(this.listener.Sent);

        this.time.Advance(SoundModule.Settle);
        await TestPairing.WaitFor(() => this.listener.Sent.Count == 2);
        Assert.Equal(3, this.listener.Sent[1].Outputs.Length);
        await Task.Delay(50);
        Assert.Equal(2, this.listener.Sent.Count);
    }

    [Fact]
    public async Task AChangeThatShowsNothingNewIsNotSent()
    {
        await this.JoinAsync();
        this.devices.Change(l => l);
        this.time.Advance(SoundModule.Settle);
        await Task.Delay(50);
        Assert.Single(this.listener.Sent);
    }

    [Fact]
    public async Task ACommandIsRunAndItsResultSent()
    {
        await this.JoinAsync();
        this.module.Do(new SoundCommand(SoundAction.SetVolume, SoundDirection.Input, "headset", 0.25));
        Assert.Equal(["volume headset Input 0.25"], this.devices.Calls);

        this.time.Advance(SoundModule.Settle);
        await TestPairing.WaitFor(() => this.listener.Sent.Count == 2);
        Assert.Equal(0.25, this.listener.Sent[1].Inputs.Single(d => d.Id == "headset").Volume);
    }

    [Fact]
    public async Task OnlyADeviceThePhoneWasShownCanBeNamed()
    {
        await this.JoinAsync();
        this.module.Do(new SoundCommand(SoundAction.SetDefault, SoundDirection.Output, "made-up"));
        // An input's id, the other way.
        this.module.Do(new SoundCommand(SoundAction.SetDefault, SoundDirection.Output, "headset"));
        this.module.Do(new SoundCommand(SoundAction.SetVolume, SoundDirection.Output, "speakers", Double.NaN));
        Assert.Empty(this.devices.Calls);

        this.module.Do(new SoundCommand(SoundAction.MuteDefault, SoundDirection.Output, Muted: true));
        Assert.Equal(["mute speakers Output True"], this.devices.Calls);
    }

    [Fact]
    public async Task TheDevicesAreListenedToOnlyWhileAPhoneIsJoined()
    {
        Assert.Equal(0, this.devices.Listeners);
        await this.JoinAsync();
        Assert.Equal(1, this.devices.Listeners);
        var second = new SoundListener("connection-2");
        this.module.Join(second);
        Assert.Equal(1, this.devices.Listeners);

        this.module.Leave(second.Id);
        Assert.Equal(1, this.devices.Listeners);
        this.module.Leave(this.listener.Id);
        Assert.Equal(0, this.devices.Listeners);
        Assert.Equal(0, this.module.Listeners);
    }

    [Fact]
    public void ShownOnlyWhereTheHeadCanListItsDevices()
    {
        Assert.True(this.module.IsShown);
        this.devices.IsSupported = false;
        Assert.False(this.module.IsShown);
        Assert.False(new SoundModule(new DeckSound([], null!), this.time, NullLogger.Instance).IsShown);
        Assert.False(new DeckSound([], null!).Snapshot().Supported);
    }
}

public sealed class SoundHubTests : IAsyncLifetime
{
    readonly FakeHost host = new();
    readonly FakeSoundDevices devices = new();
    readonly SoundModule module;
    readonly MemoryDeviceStore store = new();
    readonly FakeTimeProvider time = new(DateTimeOffset.Parse("2026-12-12T12:00:00Z"));
    DeckServer server = null!;
    HttpClient http = null!;

    public SoundHubTests() => this.module = new SoundModule(new DeckSound([this.devices], null!), this.time, NullLogger.Instance);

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
    public async Task APairedPhoneSeesTheDevicesAndSetsThem()
    {
        var (token, _) = await this.server.PairAsync(this.http);
        await using var phone = HubPhone<ISoundHub>.For(SoundRoutes.Module, this.server);
        var views = new List<SoundView>();
        phone.Hub.Changed += view =>
        {
            lock (views)
                views.Add(view);
        };
        await phone.ConnectAsync(this.server, token);
        await phone.Hub.Join();
        await TestPairing.WaitFor(() => Count(views) == 1);
        Assert.Equal("MacBook Pro Microphone", views[0].DefaultInput?.Name);

        await phone.Hub.Do(new SoundCommand(SoundAction.SetDefault, SoundDirection.Input, "headset"));
        await TestPairing.WaitFor(() => this.devices.Calls.Count == 1);
        this.time.Advance(SoundModule.Settle);
        await TestPairing.WaitFor(() => Count(views) == 2);
        Assert.Equal("headset", views[1].DefaultInput?.Id);
    }

    static int Count<T>(List<T> list)
    {
        lock (list)
            return list.Count;
    }
}

/// <summary>The phone app's Sound page, as its library registers it.</summary>
public sealed class SoundPageTests
{
    [Fact]
    public void ThePageIsSoundOverItsModule()
    {
        var services = new ServiceCollection().AddLogging().AddLocalization();
        services.AddSoundPage();
        var page = services.BuildServiceProvider().GetRequiredService<DeckPages>().All.Single();

        Assert.Equal("sound", page.Id);
        Assert.Equal(["sound"], page.Modules);
        Assert.Equal(typeof(SoundPage), page.Component);
        Assert.True(page.IsShown(["sound"]));
        Assert.False(page.IsShown(["music"]));
    }
}

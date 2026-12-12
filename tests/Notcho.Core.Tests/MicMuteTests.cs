using Microsoft.Extensions.Logging.Abstractions;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>
/// The meeting mute: the service between the mute key, the system's microphone and Settings, driven through fakes of the
/// head's mute and key watcher.
/// </summary>
public sealed class MicMuteTests
{
    [Fact]
    public async Task Toggle_MutesAndUnmutes_WithASoundEachTime()
    {
        var (service, mic, _, _) = await Make();
        var changes = 0;
        service.Changed += (_, _) => changes++;

        service.Toggle();
        Assert.True(mic.Muted);
        Assert.True(service.IsMuted);

        service.Toggle();
        Assert.False(mic.Muted);
        Assert.False(service.IsMuted);

        Assert.Equal(2, changes);
        Assert.Equal([true, false], mic.Cues);
    }

    [Fact]
    public async Task TheSound_CanBeTurnedOff()
    {
        var (service, mic, _, settings) = await Make();
        settings.MeetingMuteSound = false;

        service.Toggle();

        Assert.True(mic.Muted);
        Assert.Empty(mic.Cues);
    }

    [Fact]
    public async Task AMuteFromElsewhere_IsHeard()
    {
        var (service, mic, _, _) = await Make();

        mic.MuteFromElsewhere(true);

        Assert.True(service.IsMuted);
    }

    [Fact]
    public async Task NoMicrophone_IsNeitherMutedNorThere()
    {
        var (service, mic, _, _) = await Make(new FakeMicrophone { Present = false });

        Assert.False(service.HasMicrophone);
        Assert.False(service.IsMuted);
        Assert.True(service.IsSupported);
        Assert.Null(mic.IsMuted);
    }

    [Fact]
    public async Task TheKey_IsWatchedOnlyOnceChosen()
    {
        var (_, _, keys, settings) = await Make();
        Assert.False(keys.Watched.ContainsKey(MicMuteService.KeyOwner));

        settings.MeetingMuteKey = "F13";
        Assert.Equal("F13", keys.Watched[MicMuteService.KeyOwner]);

        settings.MeetingMuteKey = "";
        Assert.False(keys.Watched.ContainsKey(MicMuteService.KeyOwner));
    }

    [Fact]
    public async Task ATapOfTheKey_TogglesTheMute()
    {
        var (_, mic, keys, settings) = await Make();
        settings.MeetingMuteKey = "RightCommand";

        keys.Raise(MicMuteService.KeyOwner, GlobalKeyEvent.Down);
        keys.Raise(MicMuteService.KeyOwner, GlobalKeyEvent.Up);
        Assert.True(mic.Muted);

        keys.Raise(MicMuteService.KeyOwner, GlobalKeyEvent.Down);
        keys.Raise(MicMuteService.KeyOwner, GlobalKeyEvent.Up);
        Assert.False(mic.Muted);
    }

    [Fact]
    public async Task TheKeyHeldForAShortcut_MutesNothing()
    {
        var (_, mic, keys, settings) = await Make();
        settings.MeetingMuteKey = "RightCommand";

        keys.Raise(MicMuteService.KeyOwner, GlobalKeyEvent.Down);
        keys.Raise(MicMuteService.KeyOwner, GlobalKeyEvent.OtherKey);
        keys.Raise(MicMuteService.KeyOwner, GlobalKeyEvent.Up);

        Assert.False(mic.Muted);
    }

    [Fact]
    public async Task AnotherOwnersKey_IsNotOffered_AndMutesNothing()
    {
        var (service, mic, keys, settings) = await Make();
        keys.Watch("Dictation", "RightOption");
        settings.MeetingMuteKey = "RightOption";

        Assert.Contains("RightOption", service.Taken);
        Assert.True(service.IsTaken);

        keys.Raise(MicMuteService.KeyOwner, GlobalKeyEvent.Down);
        keys.Raise(MicMuteService.KeyOwner, GlobalKeyEvent.Up);
        Assert.False(mic.Muted);
    }

    [Fact]
    public async Task AnotherOwnersKey_IsLeftToIt()
    {
        var (_, mic, keys, settings) = await Make();
        settings.MeetingMuteKey = "F13";

        keys.Raise("Capture", GlobalKeyEvent.Down);
        keys.Raise("Capture", GlobalKeyEvent.Up);

        Assert.False(mic.Muted);
    }

    [Fact]
    public async Task Stopping_LetsGoTheKey()
    {
        var (service, _, keys, settings) = await Make();
        settings.MeetingMuteKey = "F13";

        await service.StopAsync(CancellationToken.None);

        Assert.Empty(keys.Watched);
    }

    [Fact]
    public void WithoutAMute_ThereIsNothingToDo()
    {
        var settings = new MeetingSettings();
        settings.Bind(new DrawTests.MemorySettings());
        var service = new MicMuteService([], [], settings, new Inline(), NullLogger<MicMuteService>.Instance);

        service.Toggle();

        Assert.False(service.IsSupported);
        Assert.False(service.HasKeys);
        Assert.False(service.IsMuted);
    }

    [Fact]
    public void TheSettings_StartWithNoKey_AndTheSoundOn()
    {
        var settings = new MeetingSettings();
        settings.Bind(new DrawTests.MemorySettings());

        Assert.Equal("", settings.MeetingMuteKey);
        Assert.True(settings.MeetingMuteSound);
    }

    static async Task<(MicMuteService Service, FakeMicrophone Mic, FakeKeys Keys, MeetingSettings Settings)> Make(FakeMicrophone? mic = null)
    {
        var settings = new MeetingSettings();
        settings.Bind(new DrawTests.MemorySettings());
        mic ??= new FakeMicrophone();
        var keys = new FakeKeys();
        var service = new MicMuteService([mic], [keys], settings, new Inline(), NullLogger<MicMuteService>.Instance);
        await service.StartAsync(CancellationToken.None);
        return (service, mic, keys, settings);
    }

    sealed class FakeMicrophone : IMicrophoneMute
    {
        public bool Present { get; init; } = true;
        public bool Muted { get; private set; }
        public List<bool> Cues { get; } = [];

        public bool? IsMuted => this.Present ? this.Muted : null;

        public void SetMuted(bool muted)
        {
            if (!this.Present)
                return;
            this.Muted = muted;
            this.Changed?.Invoke(this, EventArgs.Empty);
        }

        public event EventHandler? Changed;

        public void PlayCue(bool muted) => this.Cues.Add(muted);

        /// <summary>The system's settings, or a headset's button.</summary>
        public void MuteFromElsewhere(bool muted)
        {
            this.Muted = muted;
            this.Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    sealed class FakeKeys : IGlobalKey
    {
        readonly Dictionary<string, string> watched = [];

        public IReadOnlyList<string> Bindings { get; } = ["RightOption", "RightCommand", "F13", "F14"];

        public bool IsTrusted => true;

        public void RequestTrust() { }

        public bool Watch(string owner, string binding)
        {
            this.watched[owner] = binding;
            return true;
        }

        public void Stop(string owner) => this.watched.Remove(owner);

        public IReadOnlyDictionary<string, string> Watched => this.watched;

        public event EventHandler<GlobalKeyEventArgs>? Changed;

        public void Raise(string owner, GlobalKeyEvent e) => this.Changed?.Invoke(this, new GlobalKeyEventArgs(owner, e));
    }

    sealed class Inline : IDispatcher
    {
        public bool IsDispatchRequired => false;
        public bool Dispatch(Action action)
        {
            action();
            return true;
        }
        public bool DispatchDelayed(TimeSpan delay, Action action) => true;
        public IDispatcherTimer CreateTimer() => throw new NotSupportedException();
    }
}

using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Dispatching;
using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Core.Tests;

public class HybridClockTests
{
    [Fact]
    public void EachReadingIsLaterThanTheLastEvenWithTheClockStill()
    {
        var time = new SyncTestTime(1_000);
        var clock = new HybridClock("a", time);
        var first = clock.Now();
        var second = clock.Now();
        time.Now = 900;
        var third = clock.Now();

        Assert.True(second > first);
        Assert.True(third > second);
        Assert.Equal(1_000, third.Time);
    }

    [Fact]
    public void AStampSeenFromAnotherComputerIsFollowed()
    {
        var clock = new HybridClock("a", new SyncTestTime(1_000));
        var theirs = new HlcStamp(5_000, 3, "b");
        clock.Observe(theirs);
        Assert.True(clock.Now() > theirs);
    }

    [Fact]
    public void ATieIsSettledByTheComputerTheSameWayEverywhere()
    {
        var a = new HlcStamp(5, 0, "a");
        var b = new HlcStamp(5, 0, "b");
        Assert.True(b > a);
        Assert.True(new HlcStamp(5, 1, "a") > b);
        Assert.True(new HlcStamp(6, 0, "a") > new HlcStamp(5, 9, "b"));
        Assert.Equal(b, HlcStamp.Parse(b.ToString()));
        Assert.Null(HlcStamp.Parse("not a stamp"));
    }

    [Fact]
    public void AStampTooFarAheadIsNotBelieved()
    {
        var clock = new HybridClock("a", new SyncTestTime(1_000));
        Assert.True(clock.IsPlausible(new HlcStamp(1_000 + 60_000, 0, "b")));
        Assert.False(clock.IsPlausible(new HlcStamp(1_000 + (long)HybridClock.MaxAhead.TotalMilliseconds + 1, 0, "b")));
    }
}

/// <summary>
/// Settings sync between two computers in one process: each with its own chips.db, secrets and settings, their Notcho
/// pairing a fake that hands a message straight to the other's channel.
/// </summary>
public sealed class SettingsSyncTests : IDisposable
{
    readonly string folder = Path.Combine(Path.GetTempPath(), "notcho-sync-" + Guid.NewGuid().ToString("N"));
    readonly SyncTestTime time = new(1_700_000_000_000);

    public SettingsSyncTests() => Directory.CreateDirectory(this.folder);

    public void Dispose() => Directory.Delete(this.folder, recursive: true);

    async Task<(SyncComputer A, SyncComputer B)> PairAsync(int versionA = 1, int versionB = 1)
    {
        var a = await SyncComputer.StartAsync(Path.Combine(this.folder, "a.db"), "a", "Studio", versionA, this.time);
        var b = await SyncComputer.StartAsync(Path.Combine(this.folder, "b.db"), "b", "Laptop", versionB, this.time);
        a.Pairing.Other = b.Pairing;
        b.Pairing.Other = a.Pairing;
        return (a, b);
    }

    [Fact]
    public async Task AChangeReachesTheOtherComputerAndItsChipIsTold()
    {
        var (a, b) = await this.PairAsync();
        using (a)
        using (b)
        {
            a.Settings.PrefColour = "red";
            await a.Sync.PushAsync();

            Assert.Equal("red", b.Settings.PrefColour);
            Assert.Equal(1, b.Lifecycle.Synced);
            Assert.NotNull(a.Sync.LastSynced(b.Pairing.Id));
        }
    }

    [Fact]
    public async Task TheLastChangeWinsWhicheverArrivesFirst()
    {
        var (a, b) = await this.PairAsync();
        using (a)
        using (b)
        {
            a.Settings.PrefColour = "red";
            this.time.Now += 1_000;
            b.Settings.PrefColour = "blue";

            // The later change goes first; the earlier one, arriving after, doesn't undo it.
            await b.Sync.PushAsync();
            await a.Sync.PushAsync();
            Assert.Equal("blue", a.Settings.PrefColour);
            Assert.Equal("blue", b.Settings.PrefColour);

            // And a change made after one synced in wins, even with this computer's clock behind.
            this.time.Now -= 10_000;
            a.Settings.PrefColour = "green";
            await a.Sync.PushAsync();
            Assert.Equal("green", b.Settings.PrefColour);
        }
    }

    [Fact]
    public async Task AMergedSettingKeepsWhatEachComputerDidAndBothEndTheSame()
    {
        var (a, b) = await this.PairAsync();
        using (a)
        using (b)
        {
            a.Settings.PrefWords = "apple";
            this.time.Now += 1_000;
            b.Settings.PrefWords = "pear";

            // The later change arrives first: merged, not taken whole, and what the sender lacks goes back to it.
            await b.Sync.PushAsync();
            Assert.Equal("apple,pear", a.Settings.PrefWords);
            await a.Sync.PushAsync();
            Assert.Equal("apple,pear", b.Settings.PrefWords);

            // Now the same on both: nothing more to send either way.
            await b.Sync.PushAsync();
            await a.Sync.PushAsync();
            Assert.Equal("apple,pear", a.Settings.PrefWords);
            Assert.Equal("apple,pear", b.Settings.PrefWords);
        }
    }

    [Fact]
    public async Task WhatsThisComputersAloneNeverLeavesIt()
    {
        var (a, b) = await this.PairAsync();
        using (a)
        using (b)
        {
            a.Settings.PrefColour = "red";
            a.Settings.PrefLocal = "my folder";
            a.Settings.PrefMachine = "left edge";
            a.Secrets.Set("WeatherToken", "shared");
            a.Secrets.Set("LocalToken", "mine");
            a.Secrets.Set("DropIdentity", "my certificate");
            await a.Sync.PushAsync();

            var sent = a.Pairing.Sent.SelectMany(m => m.Entries ?? []).Select(e => e.Key).ToList();
            Assert.Contains("PrefColour", sent);
            Assert.Contains("WeatherToken", sent);
            Assert.DoesNotContain("PrefLocal", sent);
            Assert.DoesNotContain("PrefMachine", sent);
            Assert.DoesNotContain("LocalToken", sent);
            Assert.DoesNotContain("DropIdentity", sent);

            Assert.Equal("red", b.Settings.PrefColour);
            Assert.Equal("", b.Settings.PrefLocal);
            Assert.Equal("", b.Settings.PrefMachine);
            Assert.Equal("shared", b.Secrets.Get("WeatherToken"));
            Assert.Null(b.Secrets.Get("LocalToken"));
            Assert.Null(b.Secrets.Get("DropIdentity"));
        }
    }

    [Fact]
    public async Task OnesSentAnywayAreNotTaken()
    {
        var (a, b) = await this.PairAsync();
        using (a)
        using (b)
        {
            // An older or altered Notcho sending what this one keeps to itself.
            var stamp = new HlcStamp(this.time.Now + 5, 0, "zz").ToString();
            var message = new SyncMessage("push",
            [
                new SyncEntry("pref", "PrefLocal", "\"theirs\"", stamp, 1),
                new SyncEntry("pref", "PrefMachine", "\"theirs\"", stamp, 1),
                new SyncEntry("pref", "PrefColour", "42", stamp, 1),
                new SyncEntry(ChipStorage.SecretsSyncId, "LocalToken", "\"theirs\"", stamp, 1),
                new SyncEntry(ChipStorage.SecretsSyncId, "DropIdentity", "\"theirs\"", stamp, 1)
            ], null);
            await b.Sync.ReceiveAsync(a.Pairing.Self, JsonSerializer.SerializeToUtf8Bytes(message, SyncJson.Default.SyncMessage));

            Assert.Equal("", b.Settings.PrefLocal);
            Assert.Equal("", b.Settings.PrefMachine);
            // A number where text is kept: not the kind the setting holds.
            Assert.Equal("", b.Settings.PrefColour);
            Assert.Null(b.Secrets.Get("LocalToken"));
            Assert.Null(b.Secrets.Get("DropIdentity"));
        }
    }

    [Fact]
    public async Task AChipNewerOnTheSenderIsSkippedAndSaidSo()
    {
        var (a, b) = await this.PairAsync(versionA: 1, versionB: 2);
        using (a)
        using (b)
        {
            b.Settings.PrefColour = "blue";
            await b.Sync.PushAsync();

            Assert.Equal("", a.Settings.PrefColour);
            var chip = Assert.Single(a.Sync.Chips);
            Assert.NotNull(chip.Problem);
            Assert.Contains("Laptop", chip.Problem);

            // The other way, the newer build migrates what the older sends.
            this.time.Now += 1_000;
            a.Settings.PrefColour = "red";
            await a.Sync.PushAsync();
            Assert.Equal("RED", b.Settings.PrefColour);
        }
    }

    [Fact]
    public async Task WhatArrivesIsNotSentBack()
    {
        var (a, b) = await this.PairAsync();
        using (a)
        using (b)
        {
            a.Settings.PrefColour = "red";
            a.Secrets.Set("WeatherToken", "shared");
            await a.Sync.PushAsync();
            await b.Sync.PushAsync();

            Assert.Empty(b.Pairing.Sent);

            // Compared afterwards, the two match: nothing differs to send either way.
            a.Pairing.Sent.Clear();
            a.Pairing.Replies.Clear();
            await a.Sync.CatchUpAsync(b.Pairing.Id);
            Assert.Single(a.Pairing.Sent);
            Assert.Empty(a.Pairing.Replies.Single().Mismatched ?? []);
        }
    }

    [Fact]
    public async Task AComputerThatWasOfflineCatchesUp()
    {
        var (a, b) = await this.PairAsync();
        using (a)
        using (b)
        {
            a.Pairing.Online = b.Pairing.Online = false;
            a.Settings.PrefColour = "red";
            a.Secrets.Set("WeatherToken", "while away");
            this.time.Now += 1_000;
            b.Settings.PrefMachine = "its own";
            b.Settings.PrefNote = "written on the laptop";
            await a.Sync.PushAsync();
            await b.Sync.PushAsync();
            Assert.Equal("", b.Settings.PrefColour);

            a.Pairing.Online = b.Pairing.Online = true;
            await b.Sync.CatchUpAsync(a.Pairing.Id);

            Assert.Equal("red", b.Settings.PrefColour);
            Assert.Equal("while away", b.Secrets.Get("WeatherToken"));
            Assert.Equal("written on the laptop", a.Settings.PrefNote);
            Assert.Equal("", a.Settings.PrefMachine);
        }
    }

    [Fact]
    public async Task AChipTurnedOffKeepsItsSettingsToThisComputer()
    {
        var (a, b) = await this.PairAsync();
        using (a)
        using (b)
        {
            b.Sync.Set("pref", false);
            Assert.False(Assert.Single(b.Sync.Chips).IsOn);

            a.Settings.PrefColour = "red";
            await a.Sync.PushAsync();
            Assert.Equal("", b.Settings.PrefColour);

            this.time.Now += 1_000;
            b.Settings.PrefColour = "blue";
            await b.Sync.PushAsync();
            Assert.Equal("red", a.Settings.PrefColour);

            // On again: the two catch up, the later change winning.
            b.Sync.Set("pref", true);
            await b.Sync.CatchUpAsync(a.Pairing.Id);
            Assert.Equal("blue", a.Settings.PrefColour);
            Assert.Equal("blue", b.Settings.PrefColour);
        }
    }

    [Fact]
    public async Task NothingTravelsWithSyncOffForTheComputer()
    {
        var (a, b) = await this.PairAsync();
        using (a)
        using (b)
        {
            b.Pairing.SyncOn = false;
            a.Settings.PrefColour = "red";
            await a.Sync.PushAsync();
            Assert.Equal("", b.Settings.PrefColour);
        }
    }

    [Fact]
    public async Task NothingIsTakenWhileARestoreIsBeingPutBack()
    {
        var (a, b) = await this.PairAsync();
        using (a)
        using (b)
        {
            var restore = b.Storage.Verify(SettingsBackup.Format, new JsonObject { ["pref"] = new JsonObject { ["version"] = 1, ["settings"] = new JsonObject { ["PrefNote"] = "restored" } } }, null, () => "newer", k => k);
            var restoring = b.Storage.RestoreAsync(restore);
            a.Settings.PrefColour = "red";
            await a.Sync.PushAsync();
            await restoring;

            // The restore is the latest word here, and goes to the other computer once it's done.
            await b.Sync.PushAsync();
            Assert.Equal("restored", a.Settings.PrefNote);
        }
    }
}

/// <summary>One computer for <see cref="SettingsSyncTests"/>.</summary>
sealed class SyncComputer : IDisposable
{
    SyncComputer(ChipStorage storage, ServiceProvider services, Secrets secrets, SettingsSync sync, SyncTestPairing pairing)
    {
        this.Storage = storage;
        this.Services = services;
        this.Secrets = secrets;
        this.Sync = sync;
        this.Pairing = pairing;
    }

    public ChipStorage Storage { get; }
    public ServiceProvider Services { get; }
    public Secrets Secrets { get; }
    public SettingsSync Sync { get; }
    public SyncTestPairing Pairing { get; }
    public PrefSettings Settings => this.Services.GetRequiredService<PrefSettings>();
    public PrefLifecycle Lifecycle => this.Services.GetRequiredService<PrefLifecycle>();

    public static async Task<SyncComputer> StartAsync(string db, string id, string name, int version, SyncTestTime time)
    {
        var storage = new ChipStorage(db, new NoLegacy()) { Time = time };
        var services = new ServiceCollection();
        services.AddSingleton<IChipSettingsHost>(storage);
        services.AddNotchoChip(new PrefChip(version));
        var provider = services.BuildServiceProvider();
        var registry = new ChipRegistry(provider, provider.GetServices<ChipDescriptor>(), storage, new QuietShell(), NullLogger<ChipRegistry>.Instance, new ChipRegistryLocalized(Strings.For<ChipRegistry>()));
        await registry.StartAsync();
        var secrets = new Secrets(storage, new FakeSecureStore(), [new LocalSecret("LocalToken")], [new PairingIdentity("DropIdentity")]);
        var app = new AppSettings();
        app.Bind(new DrawTests.MemorySettings());
        var pairing = new SyncTestPairing(id, name);
        var sync = new SettingsSync(storage, registry, secrets, app, [pairing], new InlineDispatcher(), time, new SettingsSyncLocalized(Strings.For<SettingsSync>()), NullLogger<SettingsSync>.Instance);
        pairing.Channel = new SyncChannel(sync);
        await sync.StartAsync(CancellationToken.None);
        return new SyncComputer(storage, provider, secrets, sync, pairing);
    }

    public void Dispose()
    {
        this.Sync.StopAsync(CancellationToken.None).GetAwaiter().GetResult();
        this.Storage.Dispose();
        this.Services.Dispose();
    }

    sealed class NoLegacy : ILegacySettings
    {
        public JsonNode? Read(string key, SettingKind kind) => null;
    }

    sealed class QuietShell : IPlatformShell
    {
        public string LoginItemsLocation => "";
        public event EventHandler? ScreensChanged { add { } remove { } }
        public void Hide(Window window) { }
        public void Present(Window window) { }
        public void Quit() { }
        public void PlayAlert() { }
        public bool OpenCalendarPrivacySettings() => false;
        public void ShowAlert(string title, string message) { }
    }

    sealed class InlineDispatcher : IDispatcher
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

/// <summary>
/// Notcho pairing between two test computers: a message goes straight to the other's channel while both are online and
/// have sync on for each other, as the real link and its feature checks would let it.
/// </summary>
sealed class SyncTestPairing(string id, string name) : INotchoPairing
{
    public SyncTestPairing? Other { get; set; }
    public INotchoChannel? Channel { get; set; }
    public bool Online { get; set; } = true;
    public bool SyncOn { get; set; } = true;
    public List<SyncMessage> Sent { get; } = [];
    public List<SyncReply> Replies { get; } = [];
    public NotchoComputer Self => new(id, name, "fp-" + id, DateTimeOffset.UnixEpoch, true);

    public bool IsOn => true;
    public string? Error => null;
    public string Id => id;
    public string Name => name;
    public IReadOnlyList<NotchoComputer> Computers => this.Other is { } other ? [other.Self with { IsOnline = this.Online && other.Online }] : [];
    public IReadOnlyList<NearbyComputer> Nearby => [];
    public string? Code => null;
    public DateTimeOffset CodeExpiresAt => default;
    public IReadOnlyList<INotchoFeature> Features => [];
    public event EventHandler? Changed { add { } remove { } }

    public void BeginPairing() { }
    public void EndPairing() { }
    public Task<string?> PairAsync(string nearbyKey, string code) => Task.FromResult<string?>(null);
    public void Remove(string computerId) { }
    public void Adopt(string fingerprint, string id, string name, IEnumerable<string> featureIds) { }
    public bool IsFeatureOn(string computerId, string featureId) => featureId == SettingsSync.FeatureId && this.SyncOn;
    public void Set(string computerId, string featureId, bool on) => this.SyncOn = on;
    public Task<INotchoPipe?> OpenStreamAsync(string computerId, string streamId, CancellationToken cancellationToken = default) => Task.FromResult<INotchoPipe?>(null);

    public async Task<byte[]?> SendAsync(string computerId, string channelId, byte[] body, CancellationToken cancellationToken = default)
    {
        if (this.Other is not { } other || !this.Online || !other.Online || !this.SyncOn || !other.SyncOn || other.Channel == null)
            return null;
        this.Sent.Add(JsonSerializer.Deserialize(body, SyncJson.Default.SyncMessage)!);
        var reply = await other.Channel.ReceiveAsync(this.Self, body, cancellationToken) ?? [];
        if (reply.Length > 0)
            this.Replies.Add(JsonSerializer.Deserialize(reply, SyncJson.Default.SyncReply)!);
        return reply;
    }
}

/// <summary>A wall clock the test moves, in Unix milliseconds.</summary>
sealed class SyncTestTime(long now) : TimeProvider
{
    public long Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => DateTimeOffset.FromUnixTimeMilliseconds(this.Now);
}

sealed class PrefChip(int version) : NotchoChip
{
    public override string Id => "pref";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddSingleton<PrefLifecycle>();
        // Version 2 keeps the colour in capitals.
        chip.Settings<PrefSettings>(version, m => m.From(1, json =>
        {
            if (json["PrefColour"] is JsonValue colour && colour.TryGetValue<string>(out var text))
                json["PrefColour"] = text.ToUpperInvariant();
        }));
        chip.Tab<ContentView>(t => t.Name = _ => "Prefs");
        chip.Lifecycle<PrefLifecycle>();
    }
}

public sealed class PrefLifecycle : IChipLifecycle
{
    public int Synced { get; private set; }

    public Task StartAsync(CancellationToken ct) => Task.CompletedTask;

    public Task OnSettingsChangedAsync(SettingsChange change)
    {
        if (change.Reason == SettingsChangeReason.Synced)
            this.Synced++;
        return Task.CompletedTask;
    }
}

public sealed class PrefSettings : ChipSettings
{
    static readonly HashSet<string> Local = [nameof(PrefLocal)];
    static readonly HashSet<string> Machine = [nameof(PrefMachine)];

    static readonly HashSet<string> Merged = [nameof(PrefWords)];

    public override IReadOnlySet<string> LocalKeys => Local;
    public override IReadOnlySet<string> MachineKeys => Machine;
    public override IReadOnlySet<string> MergedKeys => Merged;

    /// <summary>Words put together from both computers: every word either has, in order.</summary>
    public override JsonNode? Merge(string key, JsonNode? here, JsonNode? there)
    {
        var words = $"{here?.GetValue<string>()},{there?.GetValue<string>()}"
            .Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Distinct()
            .Order(StringComparer.Ordinal);
        return JsonValue.Create(String.Join(',', words));
    }

    /// <summary>A setting merged rather than the latest taken (see <see cref="Merge"/>).</summary>
    public string PrefWords
    {
        get => this.Text(nameof(this.PrefWords)) ?? "";
        set => this.Set(nameof(this.PrefWords), value);
    }

    public string PrefColour
    {
        get => this.Text(nameof(this.PrefColour)) ?? "";
        set => this.Set(nameof(this.PrefColour), value);
    }

    public string PrefNote
    {
        get => this.Text(nameof(this.PrefNote)) ?? "";
        set => this.Set(nameof(this.PrefNote), value);
    }

    public string PrefLocal
    {
        get => this.Text(nameof(this.PrefLocal)) ?? "";
        set => this.Set(nameof(this.PrefLocal), value);
    }

    public string PrefMachine
    {
        get => this.Text(nameof(this.PrefMachine)) ?? "";
        set => this.Set(nameof(this.PrefMachine), value);
    }
}

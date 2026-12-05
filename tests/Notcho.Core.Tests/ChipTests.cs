using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Maui.Controls;
using Notcho.Chips;
using Notcho.Chips.Weather;
using Notcho.Platform;

namespace Notcho.Core.Tests;

/// <summary>
/// Chips (SPIKE): documents read from today's settings the first time, migrated, refused when newer, backed up and
/// restored; and a chip that fails at launch left out of the run, with one alert.
/// </summary>
public sealed class ChipTests : IDisposable
{
    readonly string folder = Path.Combine(Path.GetTempPath(), "notcho-chips-" + Guid.NewGuid().ToString("N"));
    readonly FakeLegacy legacy = new();
    readonly FakeShell shell = new();

    public ChipTests() => Directory.CreateDirectory(this.folder);

    public void Dispose() => Directory.Delete(this.folder, recursive: true);

    string Db(string name = "chips") => Path.Combine(this.folder, name + ".db");

    (ServiceProvider Services, ChipRegistry Registry, ChipStorage Storage) Host(string db, params NotchoChip[] chips)
    {
        var storage = new ChipStorage(db, this.legacy);
        var services = new ServiceCollection();
        services.AddSingleton<IChipStoreFactory>(storage);
        foreach (var chip in chips)
            services.AddNotchoChip(chip);
        var provider = services.BuildServiceProvider();
        // The weather's start fetches a forecast: tests keep off the network, so only its documents are exercised here.
        var descriptors = provider.GetServices<ChipDescriptor>().Select(d => d.Id == "weather" ? d with { Lifecycles = [] } : d);
        var registry = new ChipRegistry(provider, descriptors, storage, this.shell, NullLogger<ChipRegistry>.Instance, new ChipRegistryLocalized(Strings.For<ChipRegistry>()));
        return (provider, registry, storage);
    }

    [Fact]
    public async Task WeatherReadsTodaysSettingsTheFirstTimeThenItsOwnDocument()
    {
        this.legacy.Lists["WeatherPlaces"] = ["Paris|48.857|2.352", "Montréal|45.5|-73.567"];
        this.legacy.Texts["TemperatureUnit"] = "c";
        this.legacy.Flags["WeatherUseCurrentLocation"] = false;
        this.legacy.Texts["WeatherSelected"] = "48.857,2.352";

        var (services, registry, storage) = this.Host(this.Db(), new WeatherChip());
        await registry.StartAsync();
        var settings = services.GetRequiredService<IChipStore<WeatherSettings>>().Value;
        Assert.Equal("c", settings.TemperatureUnit);
        Assert.False(settings.UseCurrentLocation);
        Assert.Equal(["Paris", "Montréal"], settings.Places.Select(p => p.Name));
        Assert.Equal("48.857,2.352", services.GetRequiredService<IChipStore<WeatherLocal>>().Value.Selected);
        Assert.Empty(registry.Failures);
        storage.Dispose();

        // Next launch: today's settings changed under it, and are no longer read.
        this.legacy.Texts["TemperatureUnit"] = "f";
        var (again, registry2, storage2) = this.Host(this.Db(), new WeatherChip());
        await registry2.StartAsync();
        Assert.Equal("c", again.GetRequiredService<IChipStore<WeatherSettings>>().Value.TemperatureUnit);
        storage2.Dispose();
    }

    [Fact]
    public async Task AnEditIsReadBackStraightAwayAndAfterARestart()
    {
        var (services, registry, storage) = this.Host(this.Db(), new WeatherChip());
        await registry.StartAsync();
        var access = new WeatherSettingsAccess(services.GetRequiredService<IChipStore<WeatherSettings>>(), services.GetRequiredService<IChipStore<WeatherLocal>>());
        access.WeatherPlaces = [new WeatherPlace("Lisbon", 38.72, -9.14)];
        // A setter then a getter, as WeatherService.Add does.
        Assert.Equal("Lisbon", Assert.Single(access.WeatherPlaces).Name);
        await Task.Delay(100);
        storage.Dispose();

        var (again, registry2, storage2) = this.Host(this.Db(), new WeatherChip());
        await registry2.StartAsync();
        Assert.Equal("Lisbon", Assert.Single(again.GetRequiredService<IChipStore<WeatherSettings>>().Value.Places).Name);
        storage2.Dispose();
    }

    [Fact]
    public async Task AnOlderDocumentIsMigratedOnLoad()
    {
        var (_, registry, storage) = this.Host(this.Db(), new CounterChip(version: 1));
        await registry.StartAsync();
        storage.Dispose();

        var (services, registry2, storage2) = this.Host(this.Db(), new CounterChip(version: 2));
        await registry2.StartAsync();
        Assert.Equal("migrated", services.GetRequiredService<IChipStore<CounterSettings>>().Value.Note);
        storage2.Dispose();
    }

    [Fact]
    public async Task ADocumentFromANewerNotchoKeepsItsChipOutAndSaysSo()
    {
        var (_, registry, storage) = this.Host(this.Db(), new CounterChip(version: 2), new WeatherChip());
        await registry.StartAsync();
        storage.Dispose();

        var (_, older, storage2) = this.Host(this.Db(), new CounterChip(version: 1), new WeatherChip());
        await older.StartAsync();
        var failure = Assert.Single(older.Failures);
        Assert.Equal("counter", failure.ChipId);
        Assert.Contains("newer", failure.Error.Message);
        // The other chip runs; the failed one's tab is gone for this run.
        Assert.Equal(["weather"], older.Running.Select(c => c.Id));
        Assert.False(older.IsShown("counter"));
        Assert.True(older.IsShown("weather"));
        Assert.True(older.IsShown("media"));
        // One alert for the launch, naming the chip.
        Assert.Contains("counter", Assert.Single(this.shell.Alerts).Message);
        storage2.Dispose();
    }

    [Fact]
    public async Task AChipWhoseStartThrowsIsLeftOutAndTheRestRun()
    {
        var (_, registry, storage) = this.Host(this.Db(), new CounterChip(version: 1, failStart: true), new WeatherChip());
        await registry.StartAsync();
        Assert.Equal("counter", Assert.Single(registry.Failures).ChipId);
        Assert.Equal(["weather"], registry.Running.Select(c => c.Id));
        Assert.Single(this.shell.Alerts);
        storage.Dispose();
    }

    [Fact]
    public async Task AChipNeedingALibraryThatFailedIsLeftOutWithIt()
    {
        var (_, registry, storage) = this.Host(this.Db(), new CounterChip(version: 1, failStart: true), new NeedsCounterChip(), new WeatherChip());
        await registry.StartAsync();
        Assert.Equal(["counter", "needs-counter"], registry.Failures.Select(f => f.ChipId));
        Assert.Contains("Needs counter", registry.Failures[1].Error.Message);
        Assert.Equal(["weather"], registry.Running.Select(c => c.Id));
        storage.Dispose();
    }

    [Fact]
    public async Task AStopThatHangsDoesntHoldUpTheQuit()
    {
        var (_, registry, storage) = this.Host(this.Db(), new CounterChip(version: 1, hangOnStop: true));
        await registry.StartAsync();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        await registry.StopAsync();
        Assert.InRange(watch.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(3));
        storage.Dispose();
    }

    [Fact]
    public async Task ABackupRoundTripsMigratesAndKeepsChipsThisBuildDoesntHave()
    {
        // Made on a computer with the counter chip at version 1, and a chip this build has never heard of.
        var (made, registry, storage) = this.Host(this.Db("made"), new CounterChip(version: 1), new WeatherChip());
        await registry.StartAsync();
        await made.GetRequiredService<IChipStore<WeatherSettings>>().UpdateAsync(s => s with { TemperatureUnit = "f" });
        var backup = await storage.ExportAsync();
        backup["future/FutureSettings"] = new JsonObject { ["version"] = 3, ["body"] = new JsonObject { ["x"] = 1 } };
        storage.Dispose();

        // Restored where the counter chip is at version 2.
        var (here, registry2, storage2) = this.Host(this.Db("here"), new CounterChip(version: 2), new WeatherChip());
        await registry2.StartAsync();
        var changes = new List<SettingsChangeReason>();
        here.GetRequiredService<IChipStore<WeatherSettings>>().Changed += (_, c) => changes.Add(c.Reason);
        var restore = storage2.Verify(ChipStorage.BackupFormat, backup, null, registry2.All);
        await storage2.RestoreAsync(restore);

        Assert.Equal("f", here.GetRequiredService<IChipStore<WeatherSettings>>().Value.TemperatureUnit);
        Assert.Equal("migrated", here.GetRequiredService<IChipStore<CounterSettings>>().Value.Note);
        Assert.Equal([SettingsChangeReason.Restored], changes);
        // Local documents never travel; the unknown chip's comes along for a build that has it.
        Assert.DoesNotContain(backup, b => b.Key == "weather/WeatherLocal");
        Assert.Contains("future/FutureSettings", (await storage2.ExportAsync()).Select(b => b.Key));
        storage2.Dispose();
    }

    [Fact]
    public async Task ABackupFromBeforeChipsIsReadThroughEachChipsLegacyReader()
    {
        var (here, registry, storage) = this.Host(this.Db(), new WeatherChip());
        await registry.StartAsync();
        var format1 = new JsonObject { ["WeatherPlaces"] = new JsonArray("Oslo|59.91|10.75"), ["TemperatureUnit"] = "f" };
        await storage.RestoreAsync(storage.Verify(1, null, format1, registry.All));
        var settings = here.GetRequiredService<IChipStore<WeatherSettings>>().Value;
        Assert.Equal("Oslo", Assert.Single(settings.Places).Name);
        Assert.Equal("f", settings.TemperatureUnit);
        storage.Dispose();
    }

    [Fact]
    public async Task ABackupFromANewerNotchoIsTurnedAwayBeforeAnythingIsWritten()
    {
        var (here, registry, storage) = this.Host(this.Db(), new CounterChip(version: 1));
        await registry.StartAsync();
        var newer = new JsonObject { ["counter/CounterSettings"] = new JsonObject { ["version"] = 9, ["body"] = new JsonObject() } };
        Assert.Throws<FormatException>(() => storage.Verify(ChipStorage.BackupFormat, newer, null, registry.All));
        Assert.Equal("v1", here.GetRequiredService<IChipStore<CounterSettings>>().Value.Note);
        storage.Dispose();
    }

    sealed class CounterChip(int version, bool failStart = false, bool hangOnStop = false) : NotchoChip
    {
        public override string Id => "counter";

        public override void Configure(ChipBuilder chip)
        {
            chip.Services.AddSingleton(new CounterLifecycle(failStart, hangOnStop));
            chip.Settings(CounterJson.Default.CounterSettings, version, m => m
                .FromLegacy(_ => new JsonObject { ["note"] = "v1" })
                .From(1, json => json["note"] = "migrated"));
            chip.Tab<ContentView>(t => t.Name = _ => "Counter");
            chip.Lifecycle<CounterLifecycle>();
        }
    }

    sealed class NeedsCounterChip : NotchoChip
    {
        public override string Id => "needs-counter";

        public override void Configure(ChipBuilder chip) => chip.Requires("counter");
    }

    sealed class CounterLifecycle(bool failStart, bool hangOnStop) : IChipLifecycle
    {
        public Task StartAsync(CancellationToken ct) => failStart ? throw new InvalidOperationException("no counter today") : Task.CompletedTask;

        public Task StopAsync(CancellationToken ct) => hangOnStop ? Task.Delay(Timeout.Infinite, CancellationToken.None) : Task.CompletedTask;
    }

    sealed class FakeLegacy : ILegacySettings
    {
        public Dictionary<string, string> Texts { get; } = [];
        public Dictionary<string, bool> Flags { get; } = [];
        public Dictionary<string, string[]> Lists { get; } = [];

        public string? Text(string key) => this.Texts.GetValueOrDefault(key);
        public double? Number(string key) => null;
        public bool? Flag(string key) => this.Flags.TryGetValue(key, out var v) ? v : null;
        public string[]? List(string key) => this.Lists.GetValueOrDefault(key);
    }

    sealed class FakeShell : IPlatformShell
    {
        public List<(string Title, string Message)> Alerts { get; } = [];
        public string LoginItemsLocation => "";
        public event EventHandler? ScreensChanged { add { } remove { } }
        public void Hide(Window window) { }
        public void Present(Window window) { }
        public void Quit() { }
        public void PlayAlert() { }
        public bool OpenCalendarPrivacySettings() => false;
        public void ShowAlert(string title, string message) => this.Alerts.Add((title, message));
    }
}

public sealed record CounterSettings
{
    public string Note { get; init; } = "";
}

[JsonSerializable(typeof(CounterSettings))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
partial class CounterJson : JsonSerializerContext;

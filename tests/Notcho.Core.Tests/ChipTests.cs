using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Maui.Controls;
using Notcho.Chips;
using Notcho.Services;
using Notcho.Platform;

namespace Notcho.Core.Tests;

/// <summary>
/// Chips: settings read from today's settings the first time, migrated, refused when newer, backed up and restored;
/// and a chip that fails at launch left out of the run, with one alert.
/// </summary>
public sealed class ChipTests : IDisposable
{
    readonly string folder = Path.Combine(Path.GetTempPath(), "notcho-chips-" + Guid.NewGuid().ToString("N"));
    readonly FakeLegacy legacy = new();
    readonly FakeShell shell = new();

    public ChipTests() => Directory.CreateDirectory(this.folder);

    public void Dispose() => Directory.Delete(this.folder, recursive: true);

    string Db(string name = "chips") => Path.Combine(this.folder, name + ".db");

    sealed record Host(ServiceProvider Services, ChipRegistry Registry, ChipStorage Storage, SettingsBackup Backup) : IDisposable
    {
        public void Dispose() => this.Storage.Dispose();
    }

    Host Start(string db, params NotchoChip[] chips)
    {
        var storage = new ChipStorage(db, this.legacy);
        var services = new ServiceCollection();
        services.AddSingleton<IChipSettingsHost>(storage);
        foreach (var chip in chips)
            services.AddNotchoChip(chip);
        var provider = services.BuildServiceProvider();
        // The weather's start fetches a forecast: tests keep off the network, so only its settings are exercised here.
        var descriptors = provider.GetServices<ChipDescriptor>().Select(d => d.Id == "weather" ? d with { Lifecycles = [] } : d);
        var registry = new ChipRegistry(provider, descriptors, storage, this.shell, NullLogger<ChipRegistry>.Instance, new ChipRegistryLocalized(Strings.For<ChipRegistry>()));
        var backup = new SettingsBackup(storage, registry, new SettingsBackupLocalized(Strings.For<SettingsBackup>()));
        return new Host(provider, registry, storage, backup);
    }

    async Task<Host> StartedAsync(string db, params NotchoChip[] chips)
    {
        var host = this.Start(db, chips);
        await host.Registry.StartAsync();
        return host;
    }

    [Fact]
    public async Task WeatherReadsTodaysSettingsTheFirstTimeThenItsOwn()
    {
        this.legacy.Values["WeatherPlaces"] = new JsonArray("Paris|48.857|2.352", "Montréal|45.5|-73.567");
        this.legacy.Values["TemperatureUnit"] = "c";
        this.legacy.Values["WeatherUseCurrentLocation"] = false;
        this.legacy.Values["WeatherSelected"] = "48.857,2.352";

        using (var host = await this.StartedAsync(this.Db(), new WeatherChip()))
        {
            var settings = host.Services.GetRequiredService<WeatherSettings>();
            Assert.Equal("c", settings.TemperatureUnit);
            Assert.False(settings.WeatherUseCurrentLocation);
            Assert.Equal(["Paris", "Montréal"], settings.WeatherPlaces.Select(p => p.Name));
            Assert.Equal("48.857,2.352", settings.WeatherSelected);
            Assert.Empty(host.Registry.Failures);
        }

        // Next launch: today's settings changed under it, and are no longer read.
        this.legacy.Values["TemperatureUnit"] = "f";
        using var again = await this.StartedAsync(this.Db(), new WeatherChip());
        Assert.Equal("c", again.Services.GetRequiredService<WeatherSettings>().TemperatureUnit);
    }

    [Fact]
    public async Task AChangeIsReadBackStraightAwaySavedAndRaised()
    {
        using (var host = await this.StartedAsync(this.Db(), new WeatherChip()))
        {
            var settings = host.Services.GetRequiredService<WeatherSettings>();
            var changed = new List<string>();
            settings.Changed += (_, key) => changed.Add(key);
            settings.WeatherPlaces = [new WeatherPlace("Lisbon", 38.72, -9.14)];
            settings.WeatherSelected = "38.720,-9.140";
            // A setter then a getter, as WeatherService.Add does.
            Assert.Equal("Lisbon", Assert.Single(settings.WeatherPlaces).Name);
            // Bookkeeping says nothing.
            Assert.Equal([nameof(WeatherSettings.WeatherPlaces)], changed);
        }

        using var again = await this.StartedAsync(this.Db(), new WeatherChip());
        Assert.Equal("Lisbon", Assert.Single(again.Services.GetRequiredService<WeatherSettings>().WeatherPlaces).Name);
    }

    [Fact]
    public async Task SettingsAskedForBeforeTheChipsStartAreLoadedThere()
    {
        // The language is read as the app opens, before the chips start.
        this.legacy.Values["Note"] = "early";
        using var host = this.Start(this.Db(), new CounterChip(version: 1));
        Assert.Equal("early", host.Services.GetRequiredService<CounterSettings>().Note);
        await host.Registry.StartAsync();
        Assert.Empty(host.Registry.Failures);
        Assert.Equal("early", host.Services.GetRequiredService<CounterSettings>().Note);
    }

    [Fact]
    public async Task OlderSettingsAreMigratedOnLoad()
    {
        this.legacy.Values["Note"] = "v1";
        using (await this.StartedAsync(this.Db(), new CounterChip(version: 1))) { }

        using var host = await this.StartedAsync(this.Db(), new CounterChip(version: 2));
        Assert.Equal("migrated", host.Services.GetRequiredService<CounterSettings>().Note);
    }

    [Fact]
    public async Task SettingsFromANewerNotchoKeepTheirChipOutAndSaySo()
    {
        using (await this.StartedAsync(this.Db(), new CounterChip(version: 2), new WeatherChip())) { }

        using var older = await this.StartedAsync(this.Db(), new CounterChip(version: 1), new WeatherChip());
        var failure = Assert.Single(older.Registry.Failures);
        Assert.Equal("counter", failure.ChipId);
        Assert.Contains("newer", failure.Error.Message);
        // The other chip runs; the failed one's tab is gone for this run.
        Assert.Equal(["weather"], older.Registry.Running.Select(c => c.Id));
        Assert.False(older.Registry.IsShown("counter"));
        Assert.True(older.Registry.IsShown("weather"));
        Assert.True(older.Registry.IsShown("media"));
        // One alert for the launch, naming the chip.
        Assert.Contains("counter", Assert.Single(this.shell.Alerts).Message);
    }

    [Fact]
    public async Task AChipWhoseStartThrowsIsLeftOutAndTheRestRun()
    {
        using var host = await this.StartedAsync(this.Db(), new CounterChip(version: 1, failStart: true), new WeatherChip());
        Assert.Equal("counter", Assert.Single(host.Registry.Failures).ChipId);
        Assert.Equal(["weather"], host.Registry.Running.Select(c => c.Id));
        Assert.Single(this.shell.Alerts);
    }

    [Fact]
    public async Task AChipNeedingAChipThatFailedIsLeftOutWithIt()
    {
        using var host = await this.StartedAsync(this.Db(), new CounterChip(version: 1, failStart: true), new NeedsCounterChip(), new WeatherChip());
        Assert.Equal(["counter", "needs-counter"], host.Registry.Failures.Select(f => f.ChipId));
        Assert.Contains("Needs counter", host.Registry.Failures[1].Error.Message);
        Assert.Equal(["weather"], host.Registry.Running.Select(c => c.Id));
    }

    [Fact]
    public async Task ATabsSettingsOpenOnItsChipsOwnPage()
    {
        using var host = await this.StartedAsync(this.Db(), new CounterChip(version: 1), new PagedChip<ShownPage>("paged"), new PagedChip<HiddenPage>("hidden-page"));
        Assert.Equal("Paged", host.Registry.SettingsPageOf("paged"));
        // A chip without a page, or whose page isn't shown here, leaves Settings as it was left.
        Assert.Null(host.Registry.SettingsPageOf("counter"));
        Assert.Null(host.Registry.SettingsPageOf("hidden-page"));
    }

    [Fact]
    public async Task AStopThatHangsDoesntHoldUpTheQuit()
    {
        using var host = await this.StartedAsync(this.Db(), new CounterChip(version: 1, hangOnStop: true));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        await host.Registry.StopAsync();
        Assert.InRange(watch.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(3));
    }

    [Fact]
    public async Task ABackupRoundTripsMigratesAndKeepsChipsThisBuildDoesntHave()
    {
        // Made where the counter chip is at version 1, with a chip this build has never heard of added to the file.
        string file;
        using (var made = await this.StartedAsync(this.Db("made"), new CounterChip(version: 1), new WeatherChip()))
        {
            var weather = made.Services.GetRequiredService<WeatherSettings>();
            weather.TemperatureUnit = "f";
            weather.WeatherSelected = "here";
            made.Services.GetRequiredService<CounterSettings>().Note = "v1";
            var json = JsonNode.Parse(await made.Backup.ExportAsync(DateTimeOffset.UtcNow))!.AsObject();
            var chips = json["chips"]!.AsObject();
            // Local settings never travel.
            Assert.False(chips["weather"]!["settings"]!.AsObject().ContainsKey(nameof(WeatherSettings.WeatherSelected)));
            chips["future"] = new JsonObject { ["version"] = 3, ["settings"] = new JsonObject { ["x"] = 1 } };
            json["checksum"] = Checksum(chips);
            file = json.ToJsonString();
        }

        // Restored where the counter chip is at version 2.
        using var here = await this.StartedAsync(this.Db("here"), new CounterChip(version: 2), new WeatherChip());
        var changed = new List<string>();
        here.Services.GetRequiredService<WeatherSettings>().Changed += (_, key) => changed.Add(key);
        var contents = here.Backup.Verify(file);
        var count = await here.Backup.RestoreAsync(contents);

        Assert.Equal("f", here.Services.GetRequiredService<WeatherSettings>().TemperatureUnit);
        Assert.Null(here.Services.GetRequiredService<WeatherSettings>().WeatherSelected);
        Assert.Equal("migrated", here.Services.GetRequiredService<CounterSettings>().Note);
        Assert.Contains(nameof(WeatherSettings.TemperatureUnit), changed);
        Assert.True(count >= 2);
        // The counter's lifecycle heard about it.
        Assert.Equal(1, here.Services.GetRequiredService<CounterLifecycle>().Restored);
        // The unknown chip's settings come along for a build that has it.
        var exported = JsonNode.Parse(await here.Backup.ExportAsync(DateTimeOffset.UtcNow))!["chips"]!.AsObject();
        Assert.True(exported.ContainsKey("future"));
    }

    [Fact]
    public async Task ABackupFromBeforeChipsIsSharedOutByKey()
    {
        using var here = await this.StartedAsync(this.Db(), new WeatherChip());
        var settings = new JsonObject
        {
            ["WeatherPlaces"] = new JsonArray("Oslo|59.91|10.75"),
            ["TemperatureUnit"] = "f",
            ["SomethingRetired"] = true
        };
        var file = new JsonObject { ["app"] = "Notcho", ["format"] = 1, ["checksum"] = Checksum(settings), ["settings"] = settings }.ToJsonString();
        var contents = here.Backup.Verify(file);
        await here.Backup.RestoreAsync(contents);
        var weather = here.Services.GetRequiredService<WeatherSettings>();
        Assert.Equal("Oslo", Assert.Single(weather.WeatherPlaces).Name);
        Assert.Equal("f", weather.TemperatureUnit);
        Assert.Equal(1, contents.Unknown);
    }

    [Fact]
    public async Task ABackupFromANewerNotchoOrWithTheWrongKindIsTurnedAwayBeforeAnythingIsWritten()
    {
        using var here = await this.StartedAsync(this.Db(), new CounterChip(version: 1), new WeatherChip());
        var newer = new JsonObject { ["counter"] = new JsonObject { ["version"] = 9, ["settings"] = new JsonObject() } };
        Assert.Throws<FormatException>(() => here.Backup.Verify(Envelope(newer)));
        var wrong = new JsonObject { ["weather"] = new JsonObject { ["version"] = 1, ["settings"] = new JsonObject { ["TemperatureUnit"] = 5 } } };
        Assert.Throws<FormatException>(() => here.Backup.Verify(Envelope(wrong)));
        Assert.Equal("auto", here.Services.GetRequiredService<WeatherSettings>().TemperatureUnit);
    }

    static string Envelope(JsonObject chips)
        => new JsonObject { ["app"] = "Notcho", ["format"] = SettingsBackup.Format, ["checksum"] = Checksum(chips), ["chips"] = chips }.ToJsonString();

    static string Checksum(JsonObject values)
        => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(values.ToJsonString())));

    sealed class CounterChip(int version, bool failStart = false, bool hangOnStop = false) : NotchoChip
    {
        public override string Id => "counter";

        public override void Configure(ChipBuilder chip)
        {
            chip.Services.AddSingleton(new CounterLifecycle(failStart, hangOnStop));
            chip.Settings<CounterSettings>(version, m => m.From(1, json => json["Note"] = "migrated"));
            chip.Tab<ContentView>(t => t.Name = _ => "Counter");
            chip.Lifecycle<CounterLifecycle>();
        }
    }

    sealed class PagedChip<TPage>(string id) : NotchoChip where TPage : ChipSettingsPage
    {
        public override string Id => id;

        public override void Configure(ChipBuilder chip) => chip.SettingsPage<TPage>();
    }

    public sealed class ShownPage : ChipSettingsPage
    {
        public override string Id => "Paged";
        public override string Title => "Paged";
        public override void Build(IList<Shiny.Maui.Controls.Sections.TableSection> sections, SettingsPageHost page) { }
    }

    public sealed class HiddenPage : ChipSettingsPage
    {
        public override string Id => "Hidden";
        public override string Title => "Hidden";
        public override bool IsShown => false;
        public override void Build(IList<Shiny.Maui.Controls.Sections.TableSection> sections, SettingsPageHost page) { }
    }

    sealed class NeedsCounterChip : NotchoChip
    {
        public override string Id => "needs-counter";

        public override void Configure(ChipBuilder chip) => chip.Requires("counter");
    }

    public sealed class CounterLifecycle(bool failStart, bool hangOnStop) : IChipLifecycle
    {
        public int Restored { get; private set; }

        public Task StartAsync(CancellationToken ct) => failStart ? throw new InvalidOperationException("no counter today") : Task.CompletedTask;

        public Task StopAsync(CancellationToken ct) => hangOnStop ? Task.Delay(Timeout.Infinite, CancellationToken.None) : Task.CompletedTask;

        public Task OnSettingsChangedAsync(SettingsChange change)
        {
            if (change.Reason == SettingsChangeReason.Restored)
                this.Restored++;
            return Task.CompletedTask;
        }
    }

    sealed class FakeLegacy : ILegacySettings
    {
        public Dictionary<string, JsonNode> Values { get; } = [];

        public JsonNode? Read(string key, SettingKind kind) => this.Values.TryGetValue(key, out var v) && ChipSettings.IsKind(v, kind) ? v.DeepClone() : null;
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

public sealed class CounterSettings : ChipSettings
{
    public string Note
    {
        get => this.Text(nameof(this.Note)) ?? "";
        set => this.Set(nameof(this.Note), value);
    }
}

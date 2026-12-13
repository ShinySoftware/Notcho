using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Notcho.Chips;
using Notcho.Deck;
using Notcho.Lighting;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Services.Deck;

namespace Notcho.Core.Tests;

/// <summary>
/// Presentation modes: each step's options kept per mode (<see cref="PresentationOptionStore"/>), the first mode being the
/// settings presentation mode always had; the modes' list, added, renamed, duplicated and deleted, and the starters; one
/// mode running at a time; the deck key's mode; and the Lights chip's step, turning lights on and putting each back.
/// </summary>
public class PresentationModesTests
{
    // ---------------------------------------------------------------------------------------------
    // Options per mode
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void TheFirstModeIsTheSettingItAlwaysWas_AndAnotherKeepsItsOwn()
    {
        var setting = true;
        string[] lines = [];
        var store = new PresentationOptionStore(() => lines, v => lines = v);
        var keep = store.Flag("PresentKeepAwake", () => setting, v => setting = v);

        // Upgrading: the first mode reads the setting as it is, and nothing else is stored.
        Assert.True(keep[PresentationProfiles.Default]);
        Assert.False(keep["talk"]);
        Assert.Empty(lines);

        keep.Set("talk", true);
        keep.Set(PresentationProfiles.Default, false);
        Assert.False(setting);
        Assert.True(keep["talk"]);
        Assert.Equal(["talk|PresentKeepAwake|true"], lines);

        // Set again to the same: the list isn't written.
        var writes = 0;
        var counted = new PresentationOptionStore(() => lines, v => { writes++; lines = v; });
        counted.Flag("PresentKeepAwake", () => setting, v => setting = v).Set("talk", true);
        Assert.Equal(0, writes);

        keep.Remove("talk");
        Assert.Empty(lines);
        Assert.Throws<ArgumentException>(() => store.Set("Not valid", "PresentKeepAwake", "true"));
    }

    [Fact]
    public void TextAndNumbersAreKeptInvariant_AndAModeGoneTakesItsValuesWithIt()
    {
        string[] lines = [];
        var store = new PresentationOptionStore(() => lines, v => lines = v);
        var brightness = store.Number("LightsPresentBrightness", () => 0.8, _ => { }, 0.5);
        var target = store.Text("LightsPresentTarget", () => "all", _ => { }, "all");

        brightness.Set("call", 0.25);
        target.Set("call", "room:Office");
        target.Set("talk", "elgato:KEY1");
        Assert.Equal(0.25, brightness["call"]);
        Assert.Equal(0.5, brightness["talk"]);
        Assert.Equal("room:Office", target["call"]);
        Assert.Equal("0.25", brightness.Read("call"));

        store.RemoveProfile("call");
        Assert.Equal(["talk|LightsPresentTarget|elgato:KEY1"], lines);

        // A value that can't be read is the fallback, not a failure.
        lines = ["talk|LightsPresentBrightness|bright"];
        Assert.Equal(0.5, brightness["talk"]);
    }

    // ---------------------------------------------------------------------------------------------
    // The list of modes
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void WithNoModesStoredThereIsTheFirst_UnderTheLanguagesName()
    {
        var modes = PresentModes.Parse([], "Presentation");
        Assert.Equal([new PresentMode("default", "Presentation")], modes);
        Assert.Empty(PresentModes.Format(modes, "Presentation"));

        // Renamed, it's kept; unrenamed, it isn't, so it follows the language.
        var renamed = PresentModes.Parse(["talk|Talk", "default|Everyday", "bad line", "Nope|Upper case", "talk|Again", "empty|"], "Presentation");
        Assert.Equal(["default", "talk"], renamed.Select(m => m.Id));
        Assert.Equal("Everyday", renamed[0].Name);
        Assert.Equal(["talk|Talk", "default|Everyday"], PresentModes.Format([renamed[1], renamed[0]], "Presentation"));

        Assert.Equal("mode-2", PresentModes.NewId([new("default", "P"), new("mode-1", "A"), new("mode-3", "B")]));
        Assert.Equal("A b", PresentModes.CleanName("  A|b "));
        Assert.Equal(PresentModes.MaxName, PresentModes.CleanName(new string('x', 80)).Length);
    }

    [Fact]
    public void ModesAreAddedFromStartersDuplicatedRenamedAndDeleted_WithTheirOptions()
    {
        var (presentation, settings, step) = NewService();

        presentation.AddStarter(PresentModes.Talk);
        Assert.Equal(["default", "talk"], presentation.Modes.Select(m => m.Id));
        Assert.Equal("talk", presentation.Selected);
        // The options it names are on; one it doesn't name is off.
        Assert.True(step.Keep["talk"]);
        Assert.False(step.Other["talk"]);
        Assert.DoesNotContain(presentation.StartersLeft, s => s.Id == PresentModes.Talk);

        var copy = presentation.Duplicate("talk")!;
        Assert.Equal("mode-1", copy);
        Assert.True(step.Keep[copy]);
        Assert.Equal(copy, presentation.Selected);

        presentation.Rename(copy, "Keynote");
        Assert.Equal("Keynote", presentation.NameOf(copy));
        presentation.Rename(copy, "   ");
        Assert.Equal("Keynote", presentation.NameOf(copy));

        // Duplicating the first copies its settings, which are the chip's own.
        step.Keep.Set(PresentationProfiles.Default, false);
        var plain = presentation.Duplicate(PresentationProfiles.Default)!;
        Assert.False(step.Keep[plain]);

        presentation.Delete(copy);
        Assert.DoesNotContain(presentation.Modes, m => m.Id == copy);
        Assert.Equal(plain, presentation.Selected);
        Assert.DoesNotContain(step.Lines, l => l.StartsWith(copy + "|", StringComparison.Ordinal));

        // The one picked, deleted: the first is picked.
        presentation.Delete(plain);
        Assert.Equal(PresentationProfiles.Default, presentation.Selected);

        // The first can't be deleted.
        presentation.Delete(PresentationProfiles.Default);
        Assert.Equal("default", presentation.Modes[0].Id);
        Assert.Contains("talk|Talk", settings.PresentProfiles);
    }

    [Fact]
    public void OneModeRunsAtATime_AndAKeyForAnotherStopsIt()
    {
        var (presentation, settings, step) = NewService();
        presentation.AddStarter(PresentModes.VideoCall);
        presentation.Select(PresentationProfiles.Default);
        step.Keep.Set(PresentationProfiles.Default, false);

        presentation.Toggle(PresentModes.VideoCall);
        Assert.True(presentation.IsOn);
        Assert.Equal(PresentModes.VideoCall, presentation.Running);
        Assert.Equal([PresentModes.VideoCall], step.Started);

        // Picking, adding or deleting another while it runs does nothing.
        presentation.Select(PresentModes.VideoCall);
        presentation.Select(PresentationProfiles.Default);
        Assert.Equal(PresentationProfiles.Default, presentation.Selected);
        presentation.Delete(PresentModes.VideoCall);
        Assert.Contains(presentation.Modes, m => m.Id == PresentModes.VideoCall);

        // The first mode's key, pressed now, stops the call rather than switching.
        presentation.Toggle(PresentationProfiles.Default);
        Assert.False(presentation.IsOn);
        Assert.Null(presentation.Running);
        Assert.Equal(1, step.Stopped);

        // The tab's switch starts the one picked, and the step reads that mode's options.
        presentation.Toggle();
        Assert.Equal(PresentationProfiles.Default, presentation.Running);
        Assert.Single(step.Started);
        presentation.Stop();

        // A picked mode that's gone (deleted on another computer) is the first.
        settings.PresentProfile = "gone";
        Assert.Equal(PresentationProfiles.Default, presentation.Selected);
    }

    [Fact]
    public void EveryStartersOptionIsAChipsSetting()
    {
        using var provider = ChipNamesTests.Provider();
        var keys = provider.GetServices<ChipDescriptor>()
            .Where(c => c.Settings != null)
            .SelectMany(c =>
            {
                var noted = new ChipNamesTests.Noting();
                var instance = c.Settings!.Create();
                instance.Bind(noted);
                c.Settings.Sweep(instance);
                return noted.Keys;
            })
            .ToHashSet(StringComparer.Ordinal);
        Assert.All(PresentModes.Starters.SelectMany(s => s.Options.Keys), name => Assert.Contains(name, keys));
    }

    // ---------------------------------------------------------------------------------------------
    // The deck key
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void AModeKeySavedBeforeThereWereModesStartsTheFirst()
    {
        var old = new DeckKey { Id = "k1", ActionId = "present.mode" };
        var talk = old with { Parameters = new Dictionary<string, string> { [PresentationDeckActions.ModeParameter] = "talk" } };
        Assert.Equal(PresentationProfiles.Default, PresentationDeckActions.ModeOf(old));
        Assert.Equal("talk", PresentationDeckActions.ModeOf(talk));
        Assert.Equal("profile", PresentationDeckActions.ModeParameter);
    }

    // ---------------------------------------------------------------------------------------------
    // The lights
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void ALightsRecordReadsBackAsWritten_AndPutsBackWhatItWas()
    {
        var on = new LightPutBack("elgato:KEY1", new LightState(true, 0.4, null, 3200));
        var colour = new LightPutBack("hue:1", new LightState(true, 0.5, new RgbColor(255, 0, 0)));
        var off = new LightPutBack("hue:2", new LightState(false, 1));
        var unknown = new LightPutBack("litra:B", null);
        foreach (var record in new[] { on, colour, off, unknown })
            Assert.Equal(LightsPresentPlan.PutBack(record.Was), LightsPresentPlan.PutBack(LightsPresentPlan.Parse(LightsPresentPlan.Record(record))!.Was));

        Assert.Equal(LightCommand.White(3200, 0.4), LightsPresentPlan.PutBack(on.Was));
        Assert.Equal(LightCommand.Rgb(new RgbColor(255, 0, 0), 0.5), LightsPresentPlan.PutBack(colour.Was));
        Assert.Equal(LightCommand.Off(), LightsPresentPlan.PutBack(off.Was));
        // Not known (a Litra Notcho never sent anything to): Notcho turned it on, so it goes off.
        Assert.Equal(LightCommand.Off(), LightsPresentPlan.PutBack(null));
        Assert.Null(LightsPresentPlan.Parse("nonsense"));

        // A record not put back yet wins: it holds what the light was doing before either run.
        var merged = LightsPresentPlan.Merge([LightsPresentPlan.Record(off)], [new LightPutBack("hue:2", new LightState(true, 1)), unknown]);
        Assert.Equal([LightsPresentPlan.Record(off), LightsPresentPlan.Record(unknown)], merged);
    }

    [Fact]
    public async Task TheLightsGoOnForTheModeAndBackAsTheyWere()
    {
        var hid = new LightsTests.FakeHid();
        hid.Plug(new HidDeviceInfo("/dev/hidraw3", 0x046D, 0xC901, "BEAM1", "Litra Beam"));
        var (lights, settings) = LightsTests.NewService(hid);
        await lights.SearchAsync();
        var beam = Assert.Single(lights.Lights);
        await lights.SetAsync(beam.Key, LightCommand.White(3000, 0.3));
        var step = NewLightsStep(lights, settings);

        // The first mode doesn't turn lights on; the call does, at its own white.
        step.Options.OfType<PresentationOption<bool>>().Single().Set("call", true);
        step.Options.OfType<PresentationOption<double>>().Last().Set("call", 5000);
        Assert.False(step.IsIncluded(PresentationProfiles.Default));
        Assert.True(step.IsIncluded("call"));
        Assert.Null(step.Describe(PresentationProfiles.Default));
        Assert.NotNull(step.Describe("call"));
        Assert.True(step.CanDo);

        // While on: the light at the mode's white and brightness, and the record written first.
        var report = new PresentationReport(() => { });
        await step.StartAsync("call", report, CancellationToken.None);
        await WaitForAsync(() => lights.StateOf(beam)!.ColorTemperatureKelvin == 5000);
        Assert.Equal(LightsPresentPlan.DefaultBrightness, lights.StateOf(beam)!.Brightness);
        Assert.Equal(["litra:BEAM1|1|0.3|3000|"], settings.LightsPresentRestore);
        Assert.Single(report.Done);

        // Stopped: back as it was, and nothing left to put back.
        await step.StopAsync(CancellationToken.None);
        Assert.Equal(new LightState(true, 0.3, null, 3000), lights.StateOf(beam));
        Assert.Empty(settings.LightsPresentRestore);
        lights.Dispose();
    }

    [Fact]
    public async Task ALitraNotchoHadntLitGoesOffAgain_EvenAfterAQuitMidTalk()
    {
        var hid = new LightsTests.FakeHid();
        hid.Plug(new HidDeviceInfo("/dev/hidraw3", 0x046D, 0xC900, "GLOW1", "Litra Glow"));
        var (lights, settings) = LightsTests.NewService(hid);
        await lights.SearchAsync();
        var glow = Assert.Single(lights.Lights);
        settings.LightsPresent = true;
        var step = NewLightsStep(lights, settings);

        await step.StartAsync(PresentationProfiles.Default, new PresentationReport(() => { }), CancellationToken.None);
        await WaitForAsync(() => lights.StateOf(glow)?.On == true);
        Assert.Equal(["litra:GLOW1|?"], settings.LightsPresentRestore);

        // Notcho quit before stopping: the next launch's step finds the record and puts the light back.
        var relaunched = NewLightsStep(lights, settings);
        await relaunched.PutBackLeftoversAsync(CancellationToken.None);
        Assert.False(lights.StateOf(glow)!.On);
        Assert.Empty(settings.LightsPresentRestore);
        lights.Dispose();
    }

    [Fact]
    public async Task WithoutTheChosenLightsItSaysSo_AndChangesNothing()
    {
        var (lights, settings) = LightsTests.NewService(new LightsTests.FakeHid());
        settings.LightsPresent = true;
        var step = NewLightsStep(lights, settings);
        Assert.False(step.CanDo);

        var report = new PresentationReport(() => { });
        await step.StartAsync(PresentationProfiles.Default, report, CancellationToken.None);
        await step.StopAsync(CancellationToken.None);
        Assert.Single(report.Problems);
        Assert.Empty(settings.LightsPresentRestore);
        lights.Dispose();
    }

    static LightsPresentationStep NewLightsStep(LightsService lights, LightsSettings settings)
        => new(lights, settings, new ServiceCollection().BuildServiceProvider(), NullLogger<LightsPresentationStep>.Instance,
            new LightsPresentationStepLocalized(Strings.For<LightsPresentationStep>()));

    static async Task WaitForAsync(Func<bool> done)
    {
        for (var i = 0; i < 100 && !done(); i++)
            await Task.Delay(20);
        Assert.True(done());
    }

    // ---------------------------------------------------------------------------------------------
    // A service over a step of the test's own
    // ---------------------------------------------------------------------------------------------

    static (PresentationService Service, DesktopSettings Settings, FakeStep Step) NewService()
    {
        var settings = new DesktopSettings();
        settings.Bind(new DrawTests.MemorySettings());
        var step = new FakeStep();
        var service = new PresentationService(new Host(step), new Inline(), settings,
            new PresentationServiceLocalized(Strings.For<PresentationService>()), NullLogger<PresentationService>.Instance);
        return (service, settings, step);
    }

    /// <summary>A step with two options in a store of its own, noting the modes it was started with.</summary>
    sealed class FakeStep : IPresentationStep
    {
        bool keep = true;
        bool other;

        public FakeStep()
        {
            var store = new PresentationOptionStore(() => this.Lines, v => this.Lines = v);
            this.Keep = store.Flag("PresentKeepAwake", () => this.keep, v => this.keep = v);
            this.Other = store.Flag("FakeOther", () => this.other, v => this.other = v);
        }

        public string[] Lines { get; private set; } = [];

        public PresentationOption<bool> Keep { get; }

        public PresentationOption<bool> Other { get; }

        public List<string> Started { get; } = [];

        public int Stopped { get; private set; }

        public string Id => "fake.step";
        public int Order => 1;
        public bool CanDo => true;

        public IEnumerable<IPresentationOption> Options => [this.Keep, this.Other];

        public bool IsIncluded(string profileId) => this.Keep[profileId];

        public string? Describe(string profileId) => this.IsIncluded(profileId) ? "keeps awake" : null;

        public void BuildSettings(PresentationSettings settings) { }

        public Task StartAsync(string profileId, PresentationReport report, CancellationToken ct)
        {
            this.Started.Add(profileId);
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken ct)
        {
            this.Stopped++;
            return Task.CompletedTask;
        }

        public void PutBackNow() { }

        public Task PutBackLeftoversAsync(CancellationToken ct) => Task.CompletedTask;
    }

    sealed class Host(IPresentationStep step) : IChipHost
    {
        public IEnumerable<IDeckActionSource> DeckSources => [];

        public event EventHandler? DeckChanged { add { } remove { } }

        public IReadOnlyList<IPresentationStep> PresentationSteps => [step];

        public IReadOnlyList<Notcho.Deck.Modules.IDeckPageModule> DeckPages => [];

        public event EventHandler? Started { add { } remove { } }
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

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Notcho.Chips;
using Notcho.Deck;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Services.Deck;
using static Notcho.Core.Tests.DrawTests;

namespace Notcho.Core.Tests;

/// <summary>
/// Notcho's one watch of keys for actions (<see cref="Presses"/>): bindings stored and given ids, watched as their action
/// allows, each down and up reaching the action through its <see cref="DeckPress"/>, Esc to every bound action once, and
/// every chip's keys carried over once (<see cref="PressesMigration"/>) so nothing a person had stops working.
/// </summary>
public sealed class PressesTests
{
    // ---- The store ----

    [Fact]
    public async Task ABinding_IsGivenTheLowestFreeId_AndReadBackAsWritten()
    {
        var rig = await PressRig.Make();
        var first = rig.Presses.Add(MovedBinding.ForKey("F13", "test.tap"))!;
        var second = rig.Presses.Add(MovedBinding.ForKey("Control+Option+X", "test.tap", new Dictionary<string, string> { ["what"] = "x" }))!;
        rig.Presses.Remove(first.Id);
        var third = rig.Presses.Add(MovedBinding.ForKey("F14", "test.tap"))!;

        Assert.Equal("b-1", first.Id);
        Assert.Equal("b-2", second.Id);
        Assert.Equal("b-1", third.Id);
        Assert.Equal(PressTriggers.Shortcut, second.Trigger);
        Assert.Equal(PressTriggers.Key, third.Trigger);
        var read = PressBinding.Parse(second.Format());
        Assert.NotNull(read);
        Assert.Equal(second.Place, read.Place);
        Assert.Equal("x", read.Parameter("what"));
        Assert.Null(PressBinding.Parse("not json"));
        Assert.Null(PressBinding.Parse("{}"));
    }

    [Fact]
    public async Task AKeyAnotherBindingHas_IsRefused_WrittenAnyWay()
    {
        var rig = await PressRig.Make();
        rig.Presses.Add(MovedBinding.ForKey("option+control+x", "test.tap"));

        Assert.Null(rig.Presses.Add(MovedBinding.ForKey("Control+Option+X", "test.other")));
        Assert.Contains("Control+Option+X", rig.Presses.TakenKeys());
    }

    [Fact]
    public async Task TakenKeys_AreEveryOtherBindings_OnOrOff_AndWhatAnotherFeatureWatchesItself()
    {
        var rig = await PressRig.Make();
        var mine = rig.Presses.Add(MovedBinding.ForKey("F13", "test.tap"))!;
        rig.Presses.Add(MovedBinding.ForKey("F14", "test.tap", on: false));
        rig.Keys.Watch("Sides.Left", "Control+Option+Command+Left");

        var taken = rig.Presses.TakenKeys(mine.Id);

        Assert.DoesNotContain("F13", taken);
        Assert.Contains("F14", taken);
        Assert.Contains("Control+Option+Command+Left", taken);
    }

    // ---- Watching ----

    [Fact]
    public async Task AKeyIsWatched_OnlyWhileItsOn_ItsActionAvailableAndPressable_AndTheHeadOffersIt()
    {
        var action = new FakeAction("test.tap");
        var rig = await PressRig.Make(action);
        var key = rig.Presses.Add(MovedBinding.ForKey("F13", "test.tap"))!;
        var nowhere = rig.Presses.Add(MovedBinding.ForKey("F19", "test.tap"))!;
        var unknown = rig.Presses.Add(MovedBinding.ForKey("F14", "test.gone"))!;

        Assert.Equal("F13", rig.Keys.Watched[Presses.OwnerOf(key.Id)]);
        // The fake head offers no F19, and there's no action test.gone.
        Assert.False(rig.Presses.IsWatching(nowhere.Id));
        Assert.False(rig.Presses.IsWatching(unknown.Id));

        action.IsPressable = false;
        rig.Source.Raise();
        Assert.False(rig.Presses.IsWatching(key.Id));

        action.IsPressable = true;
        action.IsAvailable = false;
        rig.Source.Raise();
        Assert.False(rig.Presses.IsWatching(key.Id));

        action.IsAvailable = true;
        rig.Source.Raise();
        rig.Presses.Update(key.Id, b => b with { On = false });
        Assert.False(rig.Presses.IsWatching(key.Id));
        rig.Presses.Update(key.Id, b => b with { On = true });
        Assert.True(rig.Presses.IsWatching(key.Id));
    }

    [Fact]
    public async Task AKeyAnotherFeatureWatchesItself_IsLeftToIt()
    {
        var rig = await PressRig.Make(new FakeAction("test.tap"));
        rig.Keys.Watch("Sides.Left", "Control+Option+Command+Left");
        var key = rig.Presses.Add(new MovedBinding(PressTriggers.Shortcut, "Control+Option+Command+Left", "test.tap"));

        // Refused as taken: it's never made.
        Assert.Null(key);
    }

    [Fact]
    public async Task AnActionThatCatchesItsOwnKeys_IsNeverWatchedHere()
    {
        var action = new FakeAction("test.own") { Own = true };
        var rig = await PressRig.Make(action);
        var key = rig.Presses.Add(new MovedBinding(PressTriggers.Shortcut, "Control+Option+Command+N", "test.own"))!;

        Assert.False(rig.Presses.IsWatching(key.Id));
        Assert.Contains("Control+Option+Command+N", rig.Presses.TakenKeys());
    }

    [Fact]
    public async Task APress_ReachesItsAction_AsItsStyleSays()
    {
        var tap = new FakeAction("test.tap");
        var held = new FakeAction("test.held", DeckPressStyle.Hold);
        var rig = await PressRig.Make(tap, held);
        var tapKey = rig.Presses.Add(MovedBinding.ForKey("F13", "test.tap"))!;
        var heldKey = rig.Presses.Add(MovedBinding.ForKey("F14", "test.held"))!;

        rig.Keys.Raise(Presses.OwnerOf(tapKey.Id), GlobalKeyEvent.Down);
        rig.Keys.Raise(Presses.OwnerOf(tapKey.Id), GlobalKeyEvent.Up);
        rig.Keys.Raise(Presses.OwnerOf(heldKey.Id), GlobalKeyEvent.Down);
        rig.Clock.Advance(TimeSpan.FromSeconds(1));
        rig.Keys.Raise(Presses.OwnerOf(heldKey.Id), GlobalKeyEvent.Up);
        await Task.Yield();

        Assert.Equal(1, tap.Runs);
        Assert.Equal(1, held.Holds);
        Assert.Equal(1, held.LetGo);
        Assert.Equal(0, held.Runs);
    }

    [Fact]
    public async Task AKeysOwnStyle_IsOverItsActions()
    {
        var held = new FakeAction("test.held", DeckPressStyle.Hold);
        var rig = await PressRig.Make(held);
        var key = rig.Presses.Add(MovedBinding.ForKey("F13", "test.held", new Dictionary<string, string> { [PressRules.StyleParameter] = nameof(DeckPressStyle.Tap) }))!;

        rig.Keys.Raise(Presses.OwnerOf(key.Id), GlobalKeyEvent.Down);
        await Task.Yield();

        Assert.Equal(1, held.Runs);
        Assert.Equal(0, held.Holds);
    }

    [Fact]
    public async Task Esc_ReachesEveryBoundActionOnce_HoweverManyKeysItHas()
    {
        var one = new FakeAction("test.one");
        var two = new FakeAction("test.two");
        var rig = await PressRig.Make(one, two);
        rig.Presses.Add(MovedBinding.ForKey("F13", "test.one"));
        rig.Presses.Add(MovedBinding.ForKey("F14", "test.one"));
        rig.Presses.Add(MovedBinding.ForKey("F15", "test.two"));

        rig.Keys.Escape();
        await Task.Yield();

        Assert.Equal(1, one.Escapes);
        Assert.Equal(1, two.Escapes);
    }

    [Fact]
    public async Task AKeyOfAnotherFeature_ReachesNoAction()
    {
        var tap = new FakeAction("test.tap");
        var rig = await PressRig.Make(tap);
        rig.Presses.Add(MovedBinding.ForKey("F13", "test.tap"));

        rig.Keys.Raise("Sides.Left", GlobalKeyEvent.Down);

        Assert.Equal(0, tap.Runs);
    }

    // ---- Carrying keys over ----

    [Fact]
    public async Task TheMigration_RunsOnce_FirstComeKeepingAKeyTwoHad()
    {
        var stored = new MemorySettings();
        var first = new FakeMigration("a", 100, MovedBinding.ForKey("F13", "test.one"));
        var second = new FakeMigration("b", 100, MovedBinding.ForKey("F13", "test.two"), MovedBinding.ForKey("F14", "test.two"));
        var early = new FakeMigration("z", 0, MovedBinding.ForKey("F15", "test.three"));
        var rig = await PressRig.Make([], stored, [second, early, first]);

        Assert.Equal(["test.three", "test.one", "test.two"], rig.Presses.All.Select(b => b.ActionId));
        Assert.Equal(["F15", "F13", "F14"], rig.Presses.All.Select(b => b.Place));
        Assert.True(rig.Settings.PressesMoved);

        var again = await PressRig.Make([], stored, [new FakeMigration("c", 100, MovedBinding.ForKey("F16", "test.four"))]);
        Assert.Equal(3, again.Presses.All.Count);
    }

    // ---- The chips' migrations ----

    [Fact]
    public void Dictation_CarriesItsKey_OrTheHeadsDefaultItWasWatchedOn()
    {
        var settings = Bound(new DictationSettings());
        Assert.Equal("RightOption", Single(new DictationPressMigration(settings), Here).Place);

        settings.VoiceTypingKey = "F13";
        var moved = Single(new DictationPressMigration(settings), Here);
        Assert.Equal(("F13", VoiceTypingService.TalkId, PressTriggers.Key), (moved.Place, moved.ActionId, moved.Trigger));
        // Left as it was: it syncs, and an older Notcho on another computer still reads it.
        Assert.Equal("F13", settings.VoiceTypingKey);
    }

    [Fact]
    public void TheAssistant_CarriesItsKey_TappedOnTheWayDownAsItAlwaysWas_AndItsDefaultOnlyWhileItsVoiceIsOn()
    {
        var settings = Bound(new AssistantSettings());
        Assert.Empty(new AssistantPressMigration(settings).Move(Here));

        settings.AssistantVoiceOn = true;
        var moved = Single(new AssistantPressMigration(settings), Here);
        Assert.Equal(("RightOption", AssistantVoiceDeckActions.TalkId), (moved.Place, moved.ActionId));
        Assert.Equal(nameof(DeckPressStyle.Tap), moved.Parameters![PressRules.StyleParameter]);
    }

    [Fact]
    public async Task DictationAndTheAssistantOnTheSameDefault_LeaveItToDictation()
    {
        var dictation = Bound(new DictationSettings());
        var assistant = Bound(new AssistantSettings());
        assistant.AssistantVoiceOn = true;
        var rig = await PressRig.Make([], null, [new AssistantPressMigration(assistant), new DictationPressMigration(dictation)]);

        Assert.Equal(VoiceTypingService.TalkId, Assert.Single(rig.Presses.All).ActionId);
    }

    [Fact]
    public void Capture_CarriesItsKey_AsWhatItTook_AndNothingWithoutOne()
    {
        var settings = Bound(new CaptureChoices());
        Assert.Empty(new CapturePressMigration(settings).Move(Here));

        settings.ScreenshotKey = "RightCommand";
        settings.ScreenshotKeyAction = nameof(CaptureKeyAction.Record);
        var moved = Single(new CapturePressMigration(settings), Here);
        Assert.Equal(("RightCommand", CaptureActions.Record), (moved.Place, moved.ActionId));
        Assert.Equal("RightCommand", settings.ScreenshotKey);
    }

    [Fact]
    public void TheMenuBar_CarriesItsKey()
    {
        var settings = Bound(new MenuBarSettings());
        settings.MenuBarKey = "F14";
        Assert.Equal(("F14", MenuBarService.ToggleId), Pair(Single(new MenuBarPressMigration(settings), Here)));
    }

    [Fact]
    public void Minutes_Captions_OnAirAndTheMenu_CarryTheirShortcuts_WhereTheHeadTakesThem()
    {
        var minutes = Bound(new MinutesSettings());
        minutes.MinutesKey = "Control+Option+Command+M";
        Assert.Equal(("Control+Option+Command+M", MinutesService.RecordId), Pair(Single(new MinutesPressMigration(minutes), Here)));

        var captions = Bound(new DesktopSettings());
        captions.CaptionsKey = "Control+Option+Command+C";
        Assert.Equal(("Control+Option+Command+C", PresentationDeckActions.CaptionsId), Pair(Single(new CaptionsPressMigration(captions), Here)));

        var onAir = Bound(new OnAirSettings());
        onAir.OnAirLowerThirdKey = "Control+Option+Command+3";
        onAir.OnAirBrbKey = "Control+Option+Command+B";
        var cards = new OnAirPressMigration(onAir).Move(Here).Select(Pair).ToList();
        Assert.Equal([("Control+Option+Command+3", OnAirService.LowerThirdId), ("Control+Option+Command+B", OnAirService.BrbId)], cards);

        var app = Bound(new AppSettings());
        app.NotchMenuKey = "Control+Option+Command+Space";
        Assert.Equal(("Control+Option+Command+Space", CoreDeckActions.MenuId), Pair(Single(new CorePressMigration(app), Here)));

        // A head without shortcuts in other apps never watched them.
        minutes.MinutesKey = "Control+Option+Command+M";
        Assert.Empty(new MinutesPressMigration(minutes).Move(Here with { Shortcuts = false }));
    }

    [Fact]
    public void Snap_CarriesEveryLayoutsShortcut_TheDefaultsToo_LeavingTheSettingAsItWas()
    {
        var settings = Bound(new SnapSettings());
        var all = settings.Shortcuts.ToDictionary(p => p.Key, p => p.Value);
        all[SnapLayout.Centre] = null;
        settings.Shortcuts = all;

        var moved = new SnapPressMigration(settings).Move(Here).ToList();

        Assert.Equal(SnapGeometry.All.Count - 1, moved.Count);
        var left = Assert.Single(moved, m => m.Parameters![SnapService.LayoutParameter] == nameof(SnapLayout.LeftHalf));
        Assert.Equal(("Control+Option+Left", SnapService.LayoutId), Pair(left));
        Assert.DoesNotContain(moved, m => m.Parameters![SnapService.LayoutParameter] == nameof(SnapLayout.Centre));
        Assert.Null(settings.Shortcuts[SnapLayout.Centre]);
        Assert.NotNull(settings.Shortcuts[SnapLayout.LeftHalf]);
    }

    [Fact]
    public void Draw_CarriesEachToolsKey_OnOrOff_AndClears_LeavingTheToolsAsTheyWere()
    {
        var settings = Bound(new DrawSettings());
        settings.Tools = settings.Tools.Select(t => t.Id == "arrow" ? t with { Key = "F13" } : t).ToList();
        settings.DrawClearKey = "F15";

        var moved = new DrawPressMigration(settings).Move(Here).ToList();

        Assert.Equal([("F13", DrawActions.ToolId), ("F15", DrawActions.ClearId)], moved.Select(Pair));
        Assert.Equal("arrow", moved[0].Parameters![DrawActions.ToolParameter]);
        Assert.Equal("F13", settings.Tools.Single(t => t.Id == "arrow").Key);
        Assert.Equal("F15", settings.DrawClearKey);
    }

    [Fact]
    public void TheKvm_CarriesItsShortcuts_TheDefaultsToo()
    {
        var settings = Bound(new KvmSettings());
        settings.KvmLockKey = "";

        var moved = new KvmPressMigration(settings).Move(Here).Select(Pair).ToList();

        Assert.Equal([(KvmSettings.DefaultHomeKey, KvmActions.Home), (KvmSettings.DefaultNextKey, KvmActions.Next)], moved);
        Assert.Equal(KvmSettings.DefaultHomeKey, settings.KvmHomeKey);
    }

    /// <summary>
    /// Every setting a chip kept a key in is carried over by its migration: a setting named for a key that isn't in any
    /// migration's list fails here, so a key added to a chip's settings later is noticed.
    /// </summary>
    [Fact]
    public void EveryKeySetting_IsCarriedOver()
    {
        var moved = new HashSet<string>(StringComparer.Ordinal)
        {
            nameof(DictationSettings.VoiceTypingKey), nameof(AssistantSettings.AssistantVoiceKey), nameof(CaptureChoices.ScreenshotKey),
            nameof(CaptureChoices.ScreenshotKeyAction), nameof(MenuBarSettings.MenuBarKey), nameof(MinutesSettings.MinutesKey),
            nameof(DesktopSettings.CaptionsKey), nameof(OnAirSettings.OnAirLowerThirdKey), nameof(OnAirSettings.OnAirBrbKey),
            nameof(SnapSettings.SnapKeys), nameof(DrawSettings.DrawClearKey), nameof(KvmSettings.KvmHomeKey),
            nameof(KvmSettings.KvmNextKey), nameof(KvmSettings.KvmLockKey), nameof(AppSettings.NotchMenuKey)
        };
        var migrations = new IPressMigration[]
        {
            new DictationPressMigration(Bound(new DictationSettings())), new AssistantPressMigration(Bound(new AssistantSettings())),
            new CapturePressMigration(Bound(new CaptureChoices())), new MenuBarPressMigration(Bound(new MenuBarSettings())),
            new MinutesPressMigration(Bound(new MinutesSettings())), new CaptionsPressMigration(Bound(new DesktopSettings())),
            new OnAirPressMigration(Bound(new OnAirSettings())), new SnapPressMigration(Bound(new SnapSettings())),
            new DrawPressMigration(Bound(new DrawSettings())), new KvmPressMigration(Bound(new KvmSettings())),
            new CorePressMigration(Bound(new AppSettings()))
        };
        Assert.Equal(moved.Order(), migrations.SelectMany(m => m.Settings).Where(moved.Contains).Distinct().Order());

        // Keys that aren't carried over, each for a reason: the sides' are the other edge feature's, still its own;
        // the decorations' were handed to Draw before; a drag key is held with the mouse, not a press; the gamepad's are a phone's buttons.
        string[] notPresses = ["DecorConfettiKey", "DecorNachosKey", "DecorFireworksKey", "SnapDragKey", "SideNotchLeftKey", "SideNotchRightKey", "GamepadKeys"];
        var keyed = typeof(DictationSettings).Assembly.GetTypes()
            .Concat(AppDomain.CurrentDomain.GetAssemblies().Where(a => a.GetName().Name?.StartsWith("Notcho.", StringComparison.Ordinal) == true).SelectMany(Types))
            .Where(t => t.IsSubclassOf(typeof(ChipSettings)))
            .SelectMany(t => t.GetProperties())
            .Where(p => p.PropertyType == typeof(string) || p.PropertyType == typeof(string[]))
            .Select(p => p.Name)
            .Where(n => n.EndsWith("Key", StringComparison.Ordinal) || n.EndsWith("Keys", StringComparison.Ordinal))
            .Distinct()
            .Where(n => !notPresses.Contains(n) && !n.EndsWith("MachineKeys", StringComparison.Ordinal) && !n.EndsWith("LocalKeys", StringComparison.Ordinal))
            .ToList();
        Assert.All(keyed, n => Assert.Contains(n, migrations.SelectMany(m => m.Settings)));
    }

    static IEnumerable<Type> Types(System.Reflection.Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (System.Reflection.ReflectionTypeLoadException ex)
        {
            return ex.Types.OfType<Type>();
        }
    }

    static readonly PressKeysHere Here = new(["RightOption", "RightCommand", "F13", "F14", "F15"], true);

    static T Bound<T>(T settings) where T : ChipSettings
    {
        settings.Bind(new MemorySettings());
        return settings;
    }

    static MovedBinding Single(IPressMigration migration, PressKeysHere here) => Assert.Single(migration.Move(here));

    static (string, string) Pair(MovedBinding moved) => (moved.Place, moved.ActionId);

    sealed class FakeMigration(string chip, int order, params MovedBinding[] moved) : IPressMigration
    {
        public string ChipId => chip;
        public int Order => order;
        public IReadOnlyList<string> Settings => [];
        public IEnumerable<MovedBinding> Move(PressKeysHere here) => moved;
    }

    /// <summary>An action counting what it's given, available and pressable as the test says.</summary>
    internal sealed class FakeAction(string id, DeckPressStyle style = DeckPressStyle.Tap)
    {
        public bool IsAvailable { get; set; } = true;
        public bool IsPressable { get; set; } = true;
        public bool Own { get; init; }
        public int Runs { get; private set; }
        public int Holds { get; private set; }
        public int LetGo { get; private set; }
        public int Escapes { get; private set; }

        public DeckAction Action => new()
        {
            Id = id, Name = id, Group = "Test", Look = DeckKit.Look("home"),
            Available = () => this.IsAvailable,
            Pressable = _ => this.IsPressable,
            CatchesOwnKeys = this.Own,
            PressStyle = _ => style,
            Run = (_, _) => DeckKit.Done(() => this.Runs++),
            Hold = style == DeckPressStyle.Hold ? (_, _) =>
            {
                this.Holds++;
                return DeckHold.Of(() => this.LetGo++);
            } : null,
            Escape = _ => DeckKit.Done(() => this.Escapes++),
            Describe = _ => id
        };
    }
}

/// <summary>
/// A real <see cref="Presses"/> over a fake head's keys and a source of actions, for any test of a feature whose keys are
/// bindings. <see cref="OwnerFor"/> finds a binding's owner by what it presses.
/// </summary>
internal sealed class PressRig
{
    public required Presses Presses { get; init; }
    public required FakeKeys Keys { get; init; }
    public required AppSettings Settings { get; init; }
    public required FakeSource Source { get; init; }
    public required FakeHost Host { get; init; }
    public required TimeProvider Time { get; init; }

    /// <summary>The rig's own clock, when the test didn't hand one over.</summary>
    public ManualClock Clock => (ManualClock)this.Time;

    public static Task<PressRig> Make(params PressesTests.FakeAction[] actions) => Make(actions.Select(a => (Func<DeckAction>)(() => a.Action)), null, []);

    public static async Task<PressRig> Make(IEnumerable<Func<DeckAction>> actions, MemorySettings? stored, IEnumerable<IPressMigration> migrations, FakeKeys? keys = null, bool start = true, TimeProvider? time = null)
    {
        var settings = new AppSettings();
        settings.Bind(stored ?? new MemorySettings());
        keys ??= new FakeKeys();
        var source = new FakeSource(actions);
        var host = new FakeHost { Sources = { source } };
        source.Changed += (_, _) => host.Raise();
        var clock = time ?? new ManualClock();
        var presses = new Presses(settings, [keys], new ServiceCollection().BuildServiceProvider(), host, NullLogger<Presses>.Instance, migrations, clock);
        if (start)
            await presses.StartAsync(CancellationToken.None);
        return new PressRig { Presses = presses, Keys = keys, Settings = settings, Source = source, Host = host, Time = clock };
    }

    /// <summary>The owner of the first binding pressing <paramref name="actionId"/> (with that parameter), as the head is told.</summary>
    public string OwnerFor(string actionId, string? parameter = null, string? value = null)
        => Presses.OwnerOf(this.Presses.KeysFor(actionId, parameter, value).First().Id);

    internal sealed class FakeSource(IEnumerable<Func<DeckAction>> actions) : IDeckActionSource
    {
        public List<Func<DeckAction>> More { get; } = [];
        public int Order => 0;
        public IEnumerable<DeckAction> Actions => actions.Concat(this.More).Select(a => a()).ToList();
        public event EventHandler? Changed;
        public void Raise() => this.Changed?.Invoke(this, EventArgs.Empty);
    }

    internal sealed class FakeHost : IChipHost
    {
        public List<IDeckActionSource> Sources { get; } = [];
        public IEnumerable<IDeckActionSource> DeckSources => this.Sources;
        public event EventHandler? DeckChanged;
        public IReadOnlyList<IPresentationStep> PresentationSteps => [];
        public IReadOnlyList<Notcho.Deck.Modules.IDeckPageModule> DeckPages => [];
        public event EventHandler? Started
        {
            add { }
            remove { }
        }
        public void Raise() => this.DeckChanged?.Invoke(this, EventArgs.Empty);
    }

    internal sealed class ManualClock : TimeProvider
    {
        DateTimeOffset now = new(2026, 3, 2, 9, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => this.now;
        public void Advance(TimeSpan by) => this.now += by;
    }
}

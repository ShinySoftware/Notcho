using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Notcho.Chips;
using Notcho.Platform;
using Notcho.Screen;
using Notcho.Services;
using Notcho.Services.Deck;
using Shiny.AiConversation;

namespace Notcho.Core.Tests;

/// <summary>
/// "Take a screenshot" and "what am I looking at?" for the Assistant: Capture's <c>capture_screenshot</c> against a fake
/// screen and the real <see cref="CaptureService"/> (given only with writing on, taken as the quick tool takes it, the
/// panel folded away, waited for, cancelled by Esc, refused while presenting, busy or not allowed, and never asking for
/// the permission itself), Capture's Deck keys left to that tool, and what the model is told of a source it isn't given
/// (the screen switched off, or on and not allowed).
/// </summary>
public sealed class CaptureAiToolsTests : IDisposable
{
    readonly string folder = Path.Combine(Path.GetTempPath(), "notcho-captureai-" + Guid.NewGuid().ToString("N"));

    public CaptureAiToolsTests() => Directory.CreateDirectory(this.folder);

    public void Dispose() => Directory.Delete(this.folder, recursive: true);

    sealed class Rig
    {
        public FakeCapture Screen { get; } = new();
        public FakeNotches Notches { get; } = new();
        public FakePresentation Presentation { get; } = new();
        public CaptureService Capture { get; }
        public CaptureAiTools Tools { get; }

        public Rig(string folder)
        {
            var memory = new DrawTests.MemorySettings();
            var choices = new CaptureChoices();
            choices.Bind(memory);
            var shelfSettings = new CaptureShelfSettings();
            shelfSettings.Bind(memory);
            shelfSettings.CaptureFolder = folder;
            var traySettings = new TraySettings();
            traySettings.Bind(memory);
            var convertSettings = new ConvertSettings();
            convertSettings.Bind(memory);
            var dispatcher = new Inline();
            var shelf = new CaptureShelf([this.Screen], shelfSettings, dispatcher);
            var tray = new FileTrayService(traySettings, new NoFileActions(), new FileTrayServiceLocalized(Strings.For<FileTrayService>()));
            var converter = new ConverterService(dispatcher, NullLogger<ConverterService>.Instance, TimeProvider.System, convertSettings);
            this.Capture = new CaptureService([this.Screen], choices, shelf, new NoClipboard(), new NoDialogs(), tray, converter, dispatcher,
                TimeProvider.System, NullLogger<CaptureService>.Instance, new ServiceCollection().BuildServiceProvider(),
                new CaptureServiceLocalized(Strings.For<CaptureService>()));
            this.Tray = tray;
            this.Tools = new CaptureAiTools(this.Capture, this.Notches, dispatcher, [this.Presentation], new CaptureAiToolsLocalized(Strings.For<CaptureAiTools>()));
        }

        public FileTrayService Tray { get; }

        public async Task<JsonElement> Shoot(string scope, bool tray = false)
        {
            var tool = (AIFunction)this.Tools.GetTools(write: true).Single(t => t.Name == CaptureAiTools.ScreenshotTool);
            var args = new AIFunctionArguments { ["scope"] = scope };
            if (tray)
                args["tray"] = true;
            var text = (string)(await tool.InvokeAsync(args, TestContext.Current.CancellationToken))!;
            return JsonDocument.Parse(text).RootElement.Clone();
        }
    }

    [Fact]
    public void TheScreenshotIsAWritingTool_NamedForItsSource_OnByDefault()
    {
        var rig = new Rig(this.folder);
        Assert.Equal("capture", rig.Tools.Id);
        Assert.True(rig.Tools.HasWriteTools);
        Assert.True(((IAiToolSource)rig.Tools).OnByDefault);
        Assert.Empty(rig.Tools.GetTools(write: false));
        var tool = (AIFunction)Assert.Single(rig.Tools.GetTools(write: true));
        Assert.Equal("capture_screenshot", tool.Name);
        Assert.StartsWith(rig.Tools.Id + "_", tool.Name);
        var scope = tool.JsonSchema.GetProperty("properties").GetProperty("scope");
        Assert.Equal(["window", "screen", "area"], scope.GetProperty("enum").EnumerateArray().Select(e => e.GetString()));
        Assert.Equal(["scope"], tool.JsonSchema.GetProperty("required").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public async Task AnArea_IsDraggedOutByThePerson_WithThePanelFoldedAway_AndSaidWhereItWent()
    {
        var rig = new Rig(this.folder);
        var shot = await rig.Shoot("area");

        Assert.True(shot.GetProperty("taken").GetBoolean());
        Assert.Equal("area", shot.GetProperty("scope").GetString());
        Assert.Equal(this.folder, shot.GetProperty("folder").GetString());
        var name = shot.GetProperty("name").GetString()!;
        Assert.True(File.Exists(Path.Combine(this.folder, name)));
        Assert.False(shot.GetProperty("in_tray").GetBoolean());
        Assert.False(shot.GetProperty("on_clipboard").GetBoolean());
        // As the quick tool does: folded away, picked on the screen, held and taken, listed on the Capture tab.
        Assert.Equal(1, rig.Notches.Folded);
        Assert.Equal([CaptureScope.Area], rig.Screen.Chosen);
        Assert.Equal(CaptureState.Idle, rig.Capture.State);
        Assert.Equal(Path.Combine(this.folder, name), rig.Capture.Recent[0].Path);
    }

    [Fact]
    public async Task TheWindowInFront_IsTakenWithoutPointingAtIt()
    {
        var rig = new Rig(this.folder);
        rig.Screen.Front = new CaptureWindow("77", "Pages · Report", null);
        var shot = await rig.Shoot("window", tray: true);

        Assert.True(shot.GetProperty("taken").GetBoolean());
        Assert.Empty(rig.Screen.Chosen);
        Assert.Equal("77", rig.Screen.Taken!.WindowId);
        Assert.True(shot.GetProperty("in_tray").GetBoolean());
        Assert.Single(rig.Tray.Files);

        rig.Screen.Front = null;
        var none = await rig.Shoot("window");
        Assert.False(none.GetProperty("taken").GetBoolean());
        Assert.Equal("no_window", none.GetProperty("reason").GetString());
    }

    [Fact]
    public async Task Esc_ComesBackCancelled_WithNothingSaved()
    {
        var rig = new Rig(this.folder);
        rig.Screen.Escape = true;
        var shot = await rig.Shoot("area");

        Assert.False(shot.GetProperty("taken").GetBoolean());
        Assert.Equal("cancelled", shot.GetProperty("reason").GetString());
        Assert.Empty(Directory.GetFiles(this.folder));
        Assert.Equal(CaptureState.Idle, rig.Capture.State);
    }

    [Fact]
    public async Task ItsRefused_WhilePresenting_WhileBusy_AndWithoutPermission_NeverAskingForIt()
    {
        var rig = new Rig(this.folder);
        rig.Presentation.IsOn = true;
        Assert.False(rig.Tools.IsAvailable);
        Assert.NotNull(rig.Tools.Unavailable);
        Assert.Equal("presenting", (await rig.Shoot("screen")).GetProperty("reason").GetString());
        rig.Presentation.IsOn = false;
        Assert.True(rig.Tools.IsAvailable);

        // A capture already being picked: the person's own, from the tab.
        rig.Screen.Hold = new TaskCompletionSource<CaptureTarget?>();
        var theirs = rig.Capture.StartAsync(CaptureScope.Area, () => { });
        Assert.True(rig.Capture.IsBusy);
        Assert.Equal("busy", (await rig.Shoot("screen")).GetProperty("reason").GetString());
        rig.Screen.Hold.SetResult(null);
        await theirs;

        rig.Screen.Permission = CapturePermission.NotDetermined;
        var refused = await rig.Shoot("screen");
        Assert.Equal("permission", refused.GetProperty("reason").GetString());
        Assert.Contains("Screen Recording", refused.GetProperty("message").GetString());
        Assert.Equal(0, rig.Screen.Asked);
        Assert.Empty(Directory.GetFiles(this.folder));

        Assert.Equal("scope", (await rig.Shoot("everything")).GetProperty("reason").GetString());
    }

    [Fact]
    public void TheSourceIsRegisteredOnce_ByTheCaptureChip()
    {
        var builder = MauiApp.CreateBuilder(useDefaults: false);
        builder.AddNotchoDefaultChips();

        var sources = builder.Services.Where(s => s.ServiceType == typeof(IAiToolSource)).ToList();
        Assert.Single(sources, s => s.ImplementationType == typeof(CaptureAiTools));
        Assert.Empty(sources.GroupBy(s => s.ImplementationType).Where(g => g.Count() > 1).Select(g => g.Key?.Name));
        Assert.DoesNotContain(builder.Services, s => s.ServiceType == typeof(CaptureAiTools));
        // A chip's Deck keys are its own service, listed in its descriptor.
        Assert.Single(builder.Services, s => s.ServiceType == typeof(CaptureDeckActions));
    }

    // ---- Capture's Deck keys ----

    [Fact]
    public void TheScreenshotKeys_AreTheButtons_LeftToTheAssistantsOwnTool()
    {
        var rig = new Rig(this.folder);
        var l = new CaptureDeckActionsLocalized(Strings.For<CaptureDeckActions>());
        var chip = new CaptureChipLocalized(Strings.For<CaptureChip>());
        var actions = new CaptureDeckActions(rig.Capture, rig.Notches, l, chip).Actions.ToList();
        Assert.Equal(["capture.area", "capture.window", "capture.screen", "capture.record", "capture.text", "capture.colour"], actions.Select(a => a.Id));
        // Each has the button its quick tool had (the quick tools' ids were these actions').
        var key = new Notcho.Deck.DeckKey { Id = "k", ActionId = "capture.area" };
        Assert.Equal(["rectangle.dashed", "macwindow", "display", "record.circle", "text.viewfinder", "eyedropper"], actions.Select(a => a.Button(key)?.Symbol));
        // Every one is taken on the way up, as Capture's key always took it.
        Assert.All(actions, a => Assert.Equal(DeckPressStyle.TapOnUp, a.PressStyle(new Notcho.Deck.DeckKey { Id = "k", ActionId = a.Id })));

        Assert.All(actions.Where(a => a.Id is "capture.area" or "capture.window" or "capture.screen"), a =>
        {
            Assert.False(DeckAiRules.IsListed(a));
            Assert.Equal(DeckAiRefusal.OwnTool, DeckAiRules.Refusal(a, isOn: false));
            Assert.Equal(CaptureAiTools.ScreenshotTool, DeckAiRules.OwnTools[a.Id]);
        });
    }

    [Fact]
    public async Task AScreenshotKey_TakesIt_ThePanelFoldedAway()
    {
        var rig = new Rig(this.folder);
        var actions = new CaptureDeckActions(rig.Capture, rig.Notches, new CaptureDeckActionsLocalized(Strings.For<CaptureDeckActions>()), new CaptureChipLocalized(Strings.For<CaptureChip>())).Actions;
        var screen = actions.Single(a => a.Id == "capture.screen");
        await screen.Run(new Notcho.Deck.DeckKey { Id = "k", ActionId = screen.Id }, TestContext.Current.CancellationToken);
        // The capture goes on after the press.
        for (var i = 0; i < 100 && rig.Capture.Recent.Count == 0; i++)
            await Task.Delay(20, TestContext.Current.CancellationToken);
        Assert.Equal(1, rig.Notches.Folded);
        Assert.Equal([CaptureScope.Screen], rig.Screen.Chosen);
        Assert.Single(rig.Capture.Recent);
    }

    // ---- What the model is told of a source it isn't given ----

    static AssistantSettings Settings()
    {
        var settings = new AssistantSettings();
        settings.Bind(new DrawTests.MemorySettings());
        return settings;
    }

    sealed class ScreenRig
    {
        public FakeFeed Feed { get; } = new();
        public FakePresentation Presentation { get; } = new();
        public ScreenTools Tools { get; }

        public ScreenRig(bool feed = true)
        {
            var l = new ScreenToolsLocalized(Strings.For<ScreenTools>());
            var task = new ScreenTask([], [], TimeProvider.System, l);
            this.Tools = new ScreenTools(task, new NoChats(), feed ? [this.Feed] : [], [], [this.Presentation], l);
        }
    }

    static async Task<IList<string>> PromptsAsync(IEnumerable<IAiToolSource> sources, AssistantSettings settings)
    {
        var interceptor = new AssistantInterceptor(sources, settings, TimeProvider.System, NullLogger<AssistantInterceptor>.Instance);
        var context = new TurnContext(null!, "turn", new AiInput([], MessageSource.Typed));
        await interceptor.OnBeforeTurn(context);
        return context.SystemPrompts;
    }

    [Fact]
    public async Task TheScreenSwitchedOff_TellsTheModelWhereItsSwitchedOn_AndToAllowScreenRecording()
    {
        var screen = new ScreenRig();
        screen.Feed.Permission = CapturePermission.NotDetermined;
        var settings = Settings();

        var prompts = await PromptsAsync([screen.Tools], settings);
        var hint = Assert.Single(prompts, p => p.Contains("screen tools are switched off"));
        Assert.Contains("Settings ▸ Assistant ▸ Screen", hint);
        Assert.Contains("Screen Recording", hint);

        // Allowed already: only the switch.
        screen.Feed.Permission = CapturePermission.Granted;
        hint = Assert.Single(await PromptsAsync([screen.Tools], settings), p => p.Contains("switched off"));
        Assert.DoesNotContain("Screen Recording", hint);

        // A head that can't see the screen says nothing of it.
        Assert.DoesNotContain(await PromptsAsync([new ScreenRig(feed: false).Tools], settings), p => p.Contains("screen tools"));
    }

    [Fact]
    public async Task TheScreenOnButNotAllowed_TellsTheModelWhy_AndOnIt_SaysToLookFirst()
    {
        var screen = new ScreenRig();
        var settings = Settings();
        settings.SetToolsOn(screen.Tools, true);

        var given = await PromptsAsync([screen.Tools], settings);
        Assert.Contains(given, p => p.Contains("call screen_look first"));
        Assert.DoesNotContain(given, p => p.Contains("switched off") || p.Contains("can't be used right now"));

        screen.Feed.Permission = CapturePermission.Denied;
        var why = Assert.Single(await PromptsAsync([screen.Tools], settings), p => p.Contains("can't be used right now"));
        Assert.Contains(screen.Tools.Unavailable!, why);

        screen.Feed.Permission = CapturePermission.Granted;
        screen.Presentation.IsOn = true;
        why = Assert.Single(await PromptsAsync([screen.Tools], settings), p => p.Contains("can't be used right now"));
        Assert.Contains(screen.Tools.Unavailable!, why);
    }

    [Fact]
    public async Task WritingNotAllowed_TellsTheModelWhereItsAllowed()
    {
        var rig = new Rig(this.folder);
        var settings = Settings();
        var prompts = await PromptsAsync([rig.Tools], settings);
        Assert.Contains(prompts, p => p.Contains("Allow changes for") && p.Contains(rig.Tools.Name));

        settings.AssistantToolsWrite = ["capture"];
        prompts = await PromptsAsync([rig.Tools], settings);
        Assert.Contains(prompts, p => p.Contains("capture_screenshot only when the user asks"));
        Assert.DoesNotContain(prompts, p => p.Contains("Allow changes for"));
    }

    // ---- Fakes ----

    /// <summary>A screen that's always allowed unless told otherwise: an area or a display picked at once (or Esc), each screenshot a small file.</summary>
    sealed class FakeCapture : IScreenCapture
    {
        public CapturePermission Permission { get; set; } = CapturePermission.Granted;
        public CaptureWindow? Front { get; set; }
        public bool Escape { get; set; }
        public TaskCompletionSource<CaptureTarget?>? Hold { get; set; }
        public List<CaptureScope> Chosen { get; } = [];
        public CaptureTarget? Taken { get; private set; }
        public int Asked { get; private set; }

        public bool Supports(CaptureMode mode, CaptureScope scope) => mode == CaptureMode.Screenshot;
        public CaptureExtras Extras(CaptureMode mode) => CaptureExtras.None;
        public string? Note => null;
        public bool ChoosesWindowsOnScreen => true;
        public Task<CaptureWindow?> FrontWindowAsync() => Task.FromResult(this.Front);

        public Task<bool> RequestPermissionAsync()
        {
            this.Asked++;
            return Task.FromResult(false);
        }

        public string? PermissionSettingsName => null;
        public bool OpenPermissionSettings() => false;
        public IReadOnlyList<CaptureDisplay> Displays => [new CaptureDisplay("1", "Built-in", true)];
        public string? SystemFolder => null;
        public string MovieExtension => ".mov";

        public Task<CaptureTarget?> ChooseAsync(CaptureScope scope, string? displayId, CancellationToken cancellationToken)
        {
            if (this.Hold is { } hold)
            {
                this.Hold = null;
                return hold.Task;
            }
            this.Chosen.Add(scope);
            return Task.FromResult<CaptureTarget?>(this.Escape ? null : new CaptureTarget(scope, displayId ?? "1", scope == CaptureScope.Area ? new CaptureRect(10, 10, 200, 100) : null));
        }

        public Task ScreenshotAsync(CaptureTarget target, CaptureSettings settings, string path, CancellationToken cancellationToken)
        {
            this.Taken = target;
            File.WriteAllBytes(path, [0x89, 0x50, 0x4E, 0x47]);
            return Task.CompletedTask;
        }

        public Task<ICaptureRecording> RecordAsync(CaptureTarget target, CaptureSettings settings, string path, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    sealed class FakeNotches : INotches
    {
        public int Folded { get; private set; }
        public IReadOnlyList<NotchTabInfo> AvailableTabs => [];
        public void OpenPinned(string tab) { }
        public void FoldAway() => this.Folded++;
        public void OpenSettings(string? page = null) { }
    }

    sealed class FakePresentation : IPresentationMode
    {
        public bool IsOn { get; set; }
        public string Summary => "";
        public string ModeName => "";
        public IReadOnlyList<string> Done => [];
        public IReadOnlyList<string> Problems => [];
        public void Toggle() => this.IsOn = !this.IsOn;
        public event EventHandler? Changed { add { } remove { } }
    }

    sealed class FakeFeed : IScreenFeed
    {
        public CapturePermission Permission { get; set; } = CapturePermission.Granted;
        public Task<bool> RequestPermissionAsync() => Task.FromResult(true);
        public Task<ScreenFrame> LookAsync(IReadOnlyCollection<string> hiddenApps, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    sealed class NoChats : IChatClientProvider
    {
        public Task<IChatClient> GetChatClient(CancellationToken cancelToken = default) => throw new NotSupportedException();
        public int? ContextWindow => null;
        public bool SupportsImagesInToolResults => true;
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

    sealed class NoClipboard : IClipboardWatcher
    {
        public event EventHandler<string>? TextCopied { add { } remove { } }
        public event EventHandler<byte[]>? ImageCopied { add { } remove { } }
        public void Start() { }
        public void SetText(string text, bool concealed = false) { }
        public void SetImage(byte[] png) { }
    }

    sealed class NoDialogs : IFileDialogs
    {
        public Task<string?> SaveAsync(string title, string suggestedName) => Task.FromResult<string?>(null);
        public Task<string?> OpenAsync(string title) => Task.FromResult<string?>(null);
        public Task<string?> PickAnyAsync(string title) => Task.FromResult<string?>(null);
        public Task<string?> PickFolderAsync(string title) => Task.FromResult<string?>(null);
    }

    sealed class NoFileActions : IFileActions
    {
        public void Copy(IReadOnlyList<string> paths) { }
        public void Reveal(IReadOnlyList<string> paths) { }
        public string FileManagerName => "Finder";
        public void Open(string path) { }
        public string? ShareName => null;
        public string ShareSymbol => "square.and.arrow.up";
        public void Share(IReadOnlyList<string> paths) { }
    }
}

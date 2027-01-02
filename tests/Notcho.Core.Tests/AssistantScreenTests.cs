using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Notcho.Chips;
using Notcho.Deck;
using Notcho.Platform;
using Notcho.Screen;
using Notcho.Services;
using Shiny.AiConversation;
using Shiny.AiConversation.Infrastructure;

namespace Notcho.Core.Tests;

/// <summary>
/// The Assistant's Screen tools (Guide: look, point, mark) against a fake screen and a fake overlay: the picture's
/// pixels mapped to the desktop across displays and scales, the shapes drawn round a control, what a look tells the
/// model, only the newest picture sent in a turn, the tools offered and what they do, the source off until it's
/// switched on, and no picture of the screen ever stored with the conversation.
/// </summary>
public sealed class AssistantScreenTests
{
    /// <summary>A Retina laptop's display (1512 × 982 points, 2 pixels a point) with a 1920 × 1080 monitor at 1 to its left.</summary>
    internal static readonly ScreenDisplay Laptop = new("1", new CaptureRect(0, 0, 1512, 982), 2);
    static readonly ScreenDisplay Monitor = new("2", new CaptureRect(-1920, -98, 1920, 1080), 1);

    static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4];

    internal static ScreenFrame Frame(ScreenDisplay? display = null, ScreenWindow? window = null, DrawPoint? pointer = null)
    {
        var on = display ?? Laptop;
        var (width, height) = ScreenMap.PictureSize(on);
        return new ScreenFrame(Jpeg, width, height, on, window, pointer);
    }

    internal static readonly ScreenWindow Pages = new("Pages", 4242, new CaptureRect(100, 50, 1000, 700), "Report");

    // ---- ScreenMap ----

    [Fact]
    public void APictureIsTheDisplaysPixels_MadeSmallerToTheLongSide()
    {
        Assert.Equal((1280, 831), ScreenMap.PictureSize(Laptop));
        Assert.Equal((1280, 720), ScreenMap.PictureSize(Monitor));
        // Never larger than the display's own pixels.
        Assert.Equal((1024, 768), ScreenMap.PictureSize(new ScreenDisplay("3", new CaptureRect(0, 0, 1024, 768), 1)));
        Assert.Equal((768, 1024), ScreenMap.PictureSize(new ScreenDisplay("4", new CaptureRect(0, 0, 768, 1024), 1)));
    }

    [Fact]
    public void APixelOfThePicture_IsAPointOnItsDisplay()
    {
        var laptop = Frame(Laptop);
        var middle = ScreenMap.ToDesktop(laptop, 640, 415.5);
        Assert.Equal(756, middle.X, 3);
        Assert.Equal(491, middle.Y, 3);

        // A display left of and above the primary one: its points are negative.
        var monitor = Frame(Monitor);
        var corner = ScreenMap.ToDesktop(monitor, 0, 0);
        Assert.Equal(new DrawPoint(-1920, -98), corner);
        var far = ScreenMap.ToDesktop(monitor, 1280, 720);
        Assert.Equal(0, far.X, 3);
        Assert.Equal(982, far.Y, 3);
    }

    [Fact]
    public void AnyPoint_GoesThereAndBack()
    {
        foreach (var frame in new[] { Frame(Laptop), Frame(Monitor) })
        {
            var point = ScreenMap.ToDesktop(frame, 333, 222);
            var (x, y) = ScreenMap.ToPicture(frame, point);
            Assert.Equal(333, x, 6);
            Assert.Equal(222, y, 6);
        }
    }

    [Fact]
    public void ABoxOnTheDesktop_IsCutToThePicture_OrNullOffIt()
    {
        var frame = Frame(Laptop);
        var window = ScreenMap.ToPicture(frame, Pages.Frame);
        Assert.Equal(new CaptureRect(85, 42, 846, 593), window);
        // Half off the right edge: what's on the picture.
        var half = ScreenMap.ToPicture(frame, new CaptureRect(1412, 0, 200, 100))!.Value;
        Assert.Equal(1280, half.Right, 0);
        // On the other display: not on this picture.
        Assert.Null(ScreenMap.ToPicture(frame, new CaptureRect(-500, 100, 200, 100)));
    }

    [Fact]
    public void TheDisplayAPointOrWindowIsOn()
    {
        IReadOnlyList<ScreenDisplay> displays = [Laptop, Monitor];
        Assert.Equal("1", ScreenMap.DisplayAt(displays, new DrawPoint(10, 10))!.Id);
        Assert.Equal("2", ScreenMap.DisplayAt(displays, new DrawPoint(-10, 10))!.Id);
        // Below the laptop, where there's no display: the nearest.
        Assert.Equal("1", ScreenMap.DisplayAt(displays, new DrawPoint(700, 1200))!.Id);
        // A window mostly on the monitor goes by its middle.
        Assert.Equal("2", ScreenMap.DisplayOf(displays, new CaptureRect(-1500, 100, 1600, 600))!.Id);
        Assert.Null(ScreenMap.DisplayAt([], new DrawPoint(0, 0)));
    }

    // ---- Marks ----

    [Fact]
    public void ACircleGoesRoundIt_AndSomethingTinyIsStillMarkedPlainly()
    {
        var display = Laptop.Frame;
        var circle = ScreenMarks.Shape(ScreenMarkKind.Circle, new CaptureRect(200, 100, 100, 40), display, Colors.Purple);
        Assert.Equal(DrawTool.Circle, circle.Tool);
        Assert.Equal(new DrawPoint(185, 85), circle.Points[0]);
        Assert.Equal(new DrawPoint(315, 155), circle.Points[^1]);

        var dot = ScreenMarks.Shape(ScreenMarkKind.Box, new CaptureRect(400, 300, 0, 0), display, Colors.Purple);
        Assert.Equal(DrawTool.Rectangle, dot.Tool);
        Assert.Equal(ScreenMarks.Smallest, dot.Points[^1].X - dot.Points[0].X, 6);
        Assert.Equal(400, (dot.Points[0].X + dot.Points[^1].X) / 2, 6);
    }

    [Fact]
    public void AnArrowComesFromTheLeft_OrTheRightWhereTheresNoRoom()
    {
        var display = Laptop.Frame;
        var arrow = ScreenMarks.Shape(ScreenMarkKind.Arrow, new CaptureRect(400, 300, 80, 20), display, Colors.Purple);
        Assert.Equal(DrawTool.Arrow, arrow.Tool);
        Assert.True(arrow.Points[0].X < arrow.Points[^1].X);
        Assert.Equal(394, arrow.Points[^1].X, 6);
        Assert.Equal(310, arrow.Points[^1].Y, 6);

        var atEdge = ScreenMarks.Shape(ScreenMarkKind.Arrow, new CaptureRect(20, 300, 80, 20), display, Colors.Purple);
        Assert.True(atEdge.Points[0].X > atEdge.Points[^1].X);
    }

    [Fact]
    public void AHighlightIsAsTallAsTheText_WithinTheHighlightersSizes()
    {
        var mark = ScreenMarks.Shape(ScreenMarkKind.Highlight, new CaptureRect(100, 100, 300, 120), Laptop.Frame, Colors.Purple);
        Assert.Equal(DrawTool.Highlighter, mark.Tool);
        Assert.Equal(PointerTools.Size(DrawTool.Highlighter).Max, mark.Style.Width);
        Assert.All(mark.Points, p => Assert.Equal(160, p.Y));
        Assert.Equal(ScreenMarkKind.Box, ScreenMarks.Parse(" Rectangle "));
        Assert.Null(ScreenMarks.Parse("star"));
    }

    // ---- What a look says ----

    [Fact]
    public void ALook_SaysTheAppTheWindowThePointerAndTheControls_InThePicturesPixels()
    {
        var frame = Frame(Laptop, Pages, new DrawPoint(756, 491));
        IReadOnlyList<ScreenElement> controls =
        [
            new("e1", "button", "Export", null, new CaptureRect(200, 100, 80, 24), Secure: false, Enabled: true),
            new("e2", "secure text field", "Password", "hunter2", new CaptureRect(200, 200, 200, 24), Secure: true, Enabled: true),
            new("e3", "button", "Elsewhere", null, new CaptureRect(-600, 100, 80, 24), Secure: false, Enabled: false)
        ];
        using var json = JsonDocument.Parse(ScreenLook.Describe(frame, controls, pictureFollows: false));
        var root = json.RootElement;

        Assert.Equal(1280, root.GetProperty("picture").GetProperty("width").GetInt32());
        Assert.Equal("Pages", root.GetProperty("app").GetProperty("name").GetString());
        Assert.Equal("Report", root.GetProperty("app").GetProperty("window_title").GetString());
        Assert.Equal(85, root.GetProperty("app").GetProperty("window").GetProperty("x").GetDouble());
        Assert.Equal(640, root.GetProperty("pointer").GetProperty("x").GetDouble());

        var listed = root.GetProperty("controls").EnumerateArray().ToList();
        Assert.Equal(2, listed.Count);
        Assert.Equal("Export", listed[0].GetProperty("label").GetString());
        Assert.Equal(169, listed[0].GetProperty("x").GetDouble());
        // A password field is its role alone: never what's typed, nor even its label.
        Assert.True(listed[1].GetProperty("secure").GetBoolean());
        Assert.False(listed[1].TryGetProperty("value", out _));
        Assert.False(listed[1].TryGetProperty("label", out _));
        Assert.DoesNotContain("hunter2", json.RootElement.GetRawText());
    }

    [Fact]
    public void ALookWhosePictureFollows_SaysSo()
    {
        var follows = ScreenLook.Describe(Frame(), [], pictureFollows: true);
        Assert.Contains("next message", follows);
        Assert.DoesNotContain("controls", follows);
        Assert.DoesNotContain("next message", ScreenLook.Describe(Frame(), [], pictureFollows: false));
    }

    // ---- Only the newest picture is sent ----

    [Fact]
    public void OnlyTheNewestPictureOfTheScreenIsSent_AndTheTurnsHistoryIsLeftAlone()
    {
        AIContent[] first = [new TextContent("{}"), ScreenFrames.Frame(Jpeg)];
        AIContent[] second = [new TextContent("{}"), ScreenFrames.Frame(Jpeg)];
        var history = new List<ChatMessage>
        {
            new(ChatRole.User, "where's export?"),
            new(ChatRole.Assistant, [new FunctionCallContent("1", ScreenTools.LookTool)]),
            new(ChatRole.Tool, [new FunctionResultContent("1", first)]),
            new(ChatRole.Assistant, [new FunctionCallContent("2", ScreenTools.LookTool)]),
            new(ChatRole.Tool, [new FunctionResultContent("2", second)])
        };

        var sent = ScreenFrames.KeepNewest(history);

        var older = Parts(sent[2]);
        Assert.DoesNotContain(older, ScreenFrames.IsFrame);
        Assert.Contains(older, c => c is TextContent { Text: ScreenFrames.Earlier });
        Assert.Contains(Parts(sent[4]), ScreenFrames.IsFrame);
        Assert.Same(history[0], sent[0]);
        Assert.Same(history[4], sent[4]);
        // The history the next round sends again still has its picture.
        Assert.Contains(Parts(history[2]), ScreenFrames.IsFrame);

        static IEnumerable<AIContent> Parts(ChatMessage message)
            => (IEnumerable<AIContent>)message.Contents.OfType<FunctionResultContent>().Single().Result!;
    }

    [Fact]
    public void MessagesWithoutPicturesAreSentAsTheyAre()
    {
        var history = new List<ChatMessage> { new(ChatRole.User, "hi"), new(ChatRole.Tool, [new FunctionResultContent("1", "done")]) };
        Assert.Same(history, ScreenFrames.KeepNewest(history));
    }

    // ---- The tools ----

    internal sealed class Rig
    {
        public FakeFeed Feed { get; } = new();
        public FakeDrawing Drawing { get; } = new();
        public FakeHighlight Highlight { get; } = new();
        public FakeElements Elements { get; } = new();
        public FakePresentation Presentation { get; } = new();
        public FakeKeys Keys { get; } = new();
        public FakeIdle Idle { get; } = new();
        public FakeLauncher Launcher { get; } = new();
        public FakeInput Input { get; } = new();
        public FakeCapture Capture { get; } = new();
        public AssistantSettings Settings { get; } = AssistantScreenTests.Settings();
        public ScreenTask Task { get; }
        public ScreenTools Tools { get; }
        public Provider Chats { get; }
        public FakeThumbnails Thumbnails { get; } = new();
        public ScreenLive? Live { get; }

        public Rig(bool drawing = true, bool imagesInToolResults = true, bool highlight = true, ScreenTalk? talk = null, bool live = false)
        {
            var l = new ScreenToolsLocalized(Strings.For<ScreenTools>());
            this.Task = new ScreenTask(highlight ? [this.Highlight] : [], drawing ? [this.Drawing] : [], TimeProvider.System, l, [this.Keys], [this.Idle], this.Settings, captures: [this.Capture]);
            this.Chats = new Provider(new ScriptedChat(), imagesInToolResults);
            this.Live = live ? new ScreenLive([this.Feed], this.Task, this.Thumbnails, this.Settings) : null;
            this.Tools = new ScreenTools(this.Task, this.Chats, [this.Feed], [this.Elements], [this.Presentation], l, [this.Launcher], this.Settings,
                inputs: [this.Input], captures: [this.Capture], live: this.Live, talk: talk, instant: new InstantPhrasesLocalized(Strings.For<InstantPhrases>()));
        }

        public AIFunction Tool(string name) => this.Tools.GetTools(write: true).OfType<AIFunction>().Single(t => t.Name == name);

        public async Task<object?> Call(string name, Dictionary<string, object?>? args = null)
            => await this.Tool(name).InvokeAsync(new AIFunctionArguments(args ?? []), TestContext.Current.CancellationToken);
    }

    [Fact]
    public void TheToolsAreTheGuides_OffUntilSwitchedOn_AndReadOnly()
    {
        var rig = new Rig();
        Assert.Equal("screen", rig.Tools.Id);
        Assert.False(rig.Tools.OnByDefault);
        Assert.Equal([ScreenTools.LookTool, ScreenTools.PointTool, ScreenTools.MarkTool], rig.Tools.GetTools(write: false).Select(t => t.Name));
        // Without an overlay to draw on, there's only looking.
        Assert.Equal([ScreenTools.LookTool], new Rig(drawing: false).Tools.GetTools(write: false).Select(t => t.Name));
    }

    [Fact]
    public void TheToolsCantBeUsed_WithoutSeeingTheScreen_OrWhilePresenting()
    {
        var rig = new Rig();
        Assert.True(rig.Tools.IsAvailable);
        rig.Feed.Permission = CapturePermission.Denied;
        Assert.False(rig.Tools.IsAvailable);
        Assert.NotNull(rig.Tools.Unavailable);
        rig.Feed.Permission = CapturePermission.Granted;
        rig.Presentation.IsOn = true;
        Assert.False(rig.Tools.IsAvailable);
    }

    [Fact]
    public async Task ALook_GivesThePictureWithWhatItsOf_AndLightsTheWindow()
    {
        var rig = new Rig();
        rig.Feed.Next = Frame(Laptop, Pages, new DrawPoint(10, 10));
        rig.Elements.Found = [new("e1", "button", "Export", null, new CaptureRect(200, 100, 80, 24), false, true)];

        var result = Assert.IsAssignableFrom<IEnumerable<AIContent>>(await rig.Call(ScreenTools.LookTool)).ToList();

        var text = Assert.IsType<TextContent>(result[0]);
        Assert.Contains("\"Export\"", text.Text);
        var picture = Assert.IsType<DataContent>(result[1]);
        Assert.True(ScreenFrames.IsFrame(picture));
        Assert.Equal("image/jpeg", picture.MediaType);
        Assert.Equal(4242, rig.Elements.AskedFor);
        Assert.Same(rig.Feed.Next, rig.Task.Frame);

        var (target, state, caption) = Assert.Single(rig.Highlight.Shown);
        Assert.True(target.IsWindow);
        Assert.Equal(Pages.Frame, target.Frame);
        Assert.Equal(HighlightState.Looking, state);
        Assert.Contains("Pages", caption);
    }

    [Fact]
    public async Task ALookWithoutAnotherAppsWindow_LightsTheDisplay_AndReadsNoControls()
    {
        var rig = new Rig();
        rig.Feed.Next = Frame(Monitor);
        await rig.Call(ScreenTools.LookTool);
        Assert.False(rig.Highlight.Shown.Single().Target.IsWindow);
        Assert.Equal(Monitor.Frame, rig.Highlight.Shown.Single().Target.Frame);
        Assert.Null(rig.Elements.AskedFor);
    }

    [Fact]
    public async Task ALook_WithoutBeingAllowed_SaysSoAndTakesNoPicture()
    {
        var rig = new Rig();
        rig.Feed.Permission = CapturePermission.Denied;
        var result = Assert.IsType<string>(await rig.Call(ScreenTools.LookTool));
        Assert.Contains("allow", result, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, rig.Feed.Looks);
        Assert.Empty(rig.Highlight.Shown);
    }

    [Fact]
    public async Task PointingNeedsALookFirst_ThenGoesByAControlOrThePicture()
    {
        var rig = new Rig();
        Assert.Contains("screen_look", Assert.IsType<string>(await rig.Call(ScreenTools.PointTool, new() { ["x"] = 10, ["y"] = 10 })));
        Assert.Empty(rig.Drawing.Pointed);

        rig.Feed.Next = Frame(Laptop, Pages);
        rig.Elements.Found = [new("e7", "button", "Export", null, new CaptureRect(200, 100, 80, 24), false, true)];
        await rig.Call(ScreenTools.LookTool);

        Assert.Equal("Shown.", await rig.Call(ScreenTools.PointTool, new() { ["element"] = "E7" }));
        Assert.Equal(new DrawPoint(240, 112), rig.Drawing.Pointed.Single().At);
        Assert.Equal(DrawTool.Laser, rig.Drawing.Pointed.Single().Tool);
        Assert.Equal(1, rig.Drawing.Located);

        // A pixel of the picture, as the model sends it: JSON numbers.
        using var args = JsonDocument.Parse("""{"x":640,"y":415.5}""");
        await rig.Call(ScreenTools.PointTool, new() { ["x"] = args.RootElement.GetProperty("x"), ["y"] = args.RootElement.GetProperty("y") });
        Assert.Equal(756, rig.Drawing.Pointed[^1].At.X, 3);
        Assert.Equal(491, rig.Drawing.Pointed[^1].At.Y, 3);

        Assert.Contains("e99", Assert.IsType<string>(await rig.Call(ScreenTools.PointTool, new() { ["element"] = "e99" })));
        Assert.Contains("off the picture", Assert.IsType<string>(await rig.Call(ScreenTools.PointTool, new() { ["x"] = 5000, ["y"] = 10 })));
        Assert.Equal(2, rig.Drawing.Pointed.Count);
    }

    [Fact]
    public async Task AMark_IsDrawnUntilTheNextLook()
    {
        var rig = new Rig();
        rig.Feed.Next = Frame(Laptop, Pages);
        rig.Elements.Found = [new("e1", "button", "Export", null, new CaptureRect(200, 100, 80, 24), false, true)];
        await rig.Call(ScreenTools.LookTool);

        Assert.Equal("Marked.", await rig.Call(ScreenTools.MarkTool, new() { ["kind"] = "circle", ["element"] = "e1" }));
        Assert.Equal("Marked.", await rig.Call(ScreenTools.MarkTool, new() { ["kind"] = "box", ["x"] = 100, ["y"] = 100, ["width"] = 50, ["height"] = 20 }));
        Assert.Equal([DrawTool.Circle, DrawTool.Rectangle], rig.Drawing.Sketched.Select(s => s.Tool));
        Assert.Equal([false, false], rig.Drawing.Ended);
        Assert.Equal(0, rig.Drawing.LetGo);
        Assert.Contains("kind", Assert.IsType<string>(await rig.Call(ScreenTools.MarkTool, new() { ["kind"] = "star", ["element"] = "e1" })));

        await rig.Call(ScreenTools.LookTool);
        Assert.Equal(1, rig.Drawing.LetGo);
    }

    [Fact]
    public void TheTurnEnding_PutsTheHighlightAway_AndForgetsTheLook()
    {
        var rig = new Rig();
        rig.Feed.Next = Frame(Laptop, Pages);
        rig.Task.Looked("turn-1", null, rig.Feed.Next, []);
        rig.Task.Ended("another-turn");
        Assert.NotNull(rig.Task.Frame);
        Assert.Equal(0, rig.Highlight.Hidden);

        rig.Task.Ended("turn-1");
        Assert.Null(rig.Task.Frame);
        Assert.Equal(1, rig.Highlight.Hidden);
    }

    [Fact]
    public async Task PresentationModeStarting_PutsEverythingAway()
    {
        var rig = new Rig();
        rig.Feed.Next = Frame(Laptop, Pages);
        await rig.Call(ScreenTools.LookTool);
        await rig.Call(ScreenTools.MarkTool, new() { ["kind"] = "arrow", ["x"] = 10, ["y"] = 10 });
        // A look outside a turn has no turn to end; presentation mode puts it all away anyway.
        rig.Presentation.Turn(on: true);
        Assert.Equal(1, rig.Drawing.LetGo);
    }

    // ---- Off by default ----

    sealed class Source(string id, bool onByDefault = true, bool available = true, bool writes = false) : IAiToolSource
    {
        public string Id => id;
        public string Name => id;
        public string Description => id;
        public string Symbol => "star";
        public Color Tint => Colors.Blue;
        public bool IsAvailable => available;
        public bool HasWriteTools => writes;
        public bool OnByDefault => onByDefault;
        public IEnumerable<AITool> GetTools(bool write) => [];
    }

    internal static AssistantSettings Settings()
    {
        var settings = new AssistantSettings();
        settings.Bind(new DrawTests.MemorySettings());
        return settings;
    }

    [Fact]
    public void ASourceThatStartsOff_IsGivenOnlyOnceSwitchedOn()
    {
        var settings = Settings();
        IAiToolSource[] sources = [new Source("contacts"), new Source("screen", onByDefault: false), new Source("calendar", available: false), new Source("tasks", writes: true)];

        Assert.Equal(["contacts", "tasks"], AssistantInterceptor.Given(sources, settings).Select(g => g.Source.Id));

        settings.SetToolsOn(sources[1], true);
        settings.SetToolsOn(sources[0], false);
        settings.AssistantToolsWrite = ["tasks", "screen"];
        var given = AssistantInterceptor.Given(sources, settings);
        Assert.Equal(["screen", "tasks"], given.Select(g => g.Source.Id));
        // Writing only where a source has writing tools.
        Assert.Equal([false, true], given.Select(g => g.Write));
        Assert.Equal(["screen"], settings.AssistantToolsOn);
        Assert.Equal(["contacts"], settings.AssistantToolsOff);

        settings.SetToolsOn(sources[1], false);
        Assert.DoesNotContain(AssistantInterceptor.Given(sources, settings), g => g.Source.Id == "screen");
    }

    // ---- Never stored ----

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APictureOfTheScreen_ReachesTheModel_ButNeverTheStore(bool imagesInToolResults)
    {
        var rig = new Rig();
        rig.Feed.Next = Frame(Laptop, Pages);
        var chat = new ScriptedChat()
            .Reply(new FunctionCallContent("look1", ScreenTools.LookTool, new Dictionary<string, object?>()))
            .Reply(new TextContent("It's top right."));
        var provider = new Provider(chat, imagesInToolResults);
        var l = new ScreenToolsLocalized(Strings.For<ScreenTools>());
        var tools = new ScreenTools(rig.Task, provider, [rig.Feed], [rig.Elements], [rig.Presentation], l);
        var settings = Settings();
        settings.SetToolsOn(tools, true);
        var interceptor = new AssistantInterceptor([tools], settings, TimeProvider.System, NullLogger<AssistantInterceptor>.Instance);
        var store = new InMemoryAiSessionStore();
        var attachments = new CountingAttachments();
        var manager = new AiSessionManager(store, provider, [interceptor], TimeProvider.System,
            memoryOptions: new AiMemoryOptions { Enabled = false }, compactor: new NoCompactor(), attachmentStore: attachments);

        await using var session = await manager.Start(ct: TestContext.Current.CancellationToken);
        var result = await session.Send(AiInput.Text("where's the export button?"), TestContext.Current.CancellationToken).Completion;

        Assert.Equal(AiTurnOutcome.Completed, result.Outcome);
        Assert.Equal(1, rig.Feed.Looks);
        // The model had the picture: in the tool's result, or as the next message of the same turn.
        var second = chat.Requests[1];
        var sentPictures = second.SelectMany(m => m.Contents)
            .SelectMany(c => c is FunctionResultContent { Result: IEnumerable<AIContent> parts } ? parts : [c])
            .OfType<DataContent>()
            .ToList();
        Assert.Single(sentPictures);
        if (!imagesInToolResults)
            Assert.Equal(ChatRole.User, second.Last(m => m.Contents.OfType<DataContent>().Any()).Role);

        // The store has the call and a line where the picture was, never the picture.
        var stored = await store.GetMessages(new MessageQuery(session.SessionId), TestContext.Current.CancellationToken);
        var json = JsonSerializer.Serialize(stored.SelectMany(m => m.Parts).Select(p => p.ToString()).ToList());
        Assert.DoesNotContain(Convert.ToBase64String(Jpeg), json);
        // A picture sent on its own leaves only where it was (its bytes went to the model from memory), and the
        // conversation read back doesn't show it.
        Assert.All(stored.SelectMany(m => m.Parts).OfType<ImagePart>(), p => Assert.Equal(ImageRetention.DontStore, p.Retention));
        Assert.Equal(imagesInToolResults ? 0 : 1, stored.Count(ScreenFrames.IsFollowUp));
        Assert.DoesNotContain(stored.Where(m => !ScreenFrames.IsFollowUp(m)), m => m.Parts.Any(p => p is ImagePart));
        Assert.Contains(stored.SelectMany(m => m.Parts), p => p is ToolResultPart { Name: ScreenTools.LookTool });
        // Nor kept among the attachments.
        Assert.Equal(0, attachments.Saved);
        // The turn's done: the highlight's gone.
        Assert.True(rig.Highlight.Hidden >= 1);
        Assert.Null(rig.Task.Frame);
    }

    // ---- Fakes ----

    /// <summary>Every picture's thumbnail is all one grey, <see cref="Grey"/>: a test changes it to change the screen.</summary>
    internal sealed class FakeThumbnails : IScreenThumbnails
    {
        public byte Grey { get; set; } = 100;

        public byte[]? Of(byte[] jpeg) => Enumerable.Repeat(this.Grey, FrameDiff.Columns * FrameDiff.Rows).ToArray();
    }

    internal sealed class FakeFeed : IScreenFeed
    {
        public CapturePermission Permission { get; set; } = CapturePermission.Granted;
        public ScreenFrame Next { get; set; } = Frame();
        public int Looks { get; private set; }
        public IReadOnlyCollection<string> Hidden { get; private set; } = [];

        public Task<bool> RequestPermissionAsync() => Task.FromResult(this.Permission == CapturePermission.Granted);

        public Task<ScreenFrame> LookAsync(IReadOnlyCollection<string> hiddenApps, CancellationToken cancellationToken)
        {
            this.Looks++;
            this.Hidden = hiddenApps;
            return Task.FromResult(this.Next);
        }
    }

    internal sealed class FakeElements : IScreenElements
    {
        public IReadOnlyList<ScreenElement> Found { get; set; } = [];
        public int? AskedFor { get; private set; }
        public bool IsTrusted => true;
        public bool CanAct { get; set; } = true;
        public (string App, int ProcessId)? Front { get; set; }
        public List<(string? Id, ScreenAction Action)> Acted { get; } = [];
        /// <summary>What <see cref="Act"/> answers for a control, by its id: a problem; none for done.</summary>
        public Dictionary<string, string> Fails { get; } = [];
        /// <summary>Done as a step is acted on: for a test that does something meanwhile.</summary>
        public Action<string?>? OnAct { get; set; }
        public void RequestTrust() { }

        public IReadOnlyList<ScreenElement> Read(int processId, int most)
        {
            this.AskedFor = processId;
            return this.Found.Take(most).ToList();
        }

        public (string App, int ProcessId)? FrontApp() => this.Front;

        public bool CanTellFocus { get; set; }
        /// <summary>The control with the keyboard, for Drive's key steps.</summary>
        public ScreenFocus? Focus { get; set; }
        /// <summary>The app under a point, for Drive's places; null where it can't say.</summary>
        public Func<DrawPoint, (string App, int ProcessId)?> Under { get; set; } = _ => ("Pages", 4242);
        public ScreenFocus? Focused() => this.Focus;
        public (string App, int ProcessId)? AppAt(DrawPoint at) => this.Under(at);

        public string? Act(string? id, ScreenAction action)
        {
            this.Acted.Add((id, action));
            this.OnAct?.Invoke(id);
            return id != null && this.Fails.TryGetValue(id, out var problem) ? problem : null;
        }
    }

    internal sealed class FakeHighlight : IAgentHighlight
    {
        public List<(HighlightTarget Target, HighlightState State, string Caption)> Shown { get; } = [];
        /// <summary>Every showing, restyles included, with the buttons' words.</summary>
        public List<(HighlightState State, string Caption, string Stop, string? Go)> All { get; } = [];
        public int Hidden { get; private set; }
        /// <summary>Done whenever the pill asks (a second button is shown): a test answers there.</summary>
        public Action<FakeHighlight>? OnAsk { get; set; }

        public void Show(HighlightTarget target, HighlightState state, Color colour, string caption, string stop, string? go = null)
        {
            // Only a new target is a new showing: restyling the one up counts once.
            if (this.Shown.Count == 0 || this.Shown[^1].Target != target)
                this.Shown.Add((target, state, caption));
            this.All.Add((state, caption, stop, go));
            if (go != null)
                this.OnAsk?.Invoke(this);
        }

        public void Hide() => this.Hidden++;

        public event EventHandler? StopPressed;
        public event EventHandler? GoPressed;

        public void Stop() => this.StopPressed?.Invoke(this, EventArgs.Empty);
        public void Go() => this.GoPressed?.Invoke(this, EventArgs.Empty);
    }

    internal sealed class FakeKeys : IGlobalKey
    {
        public IReadOnlyList<string> Bindings => [];
        public bool IsTrusted => true;
        public void RequestTrust() { }
        public bool Watch(string owner, string binding) => true;
        public void Stop(string owner) { }
        public IReadOnlyDictionary<string, string> Watched => new Dictionary<string, string>();
        public HashSet<string> WatchingAll { get; } = [];
        public event EventHandler<GlobalKeyEventArgs>? Changed { add { } remove { } }
        public event EventHandler<KeyStroke>? Typed;

        public bool WatchAll(string owner) => this.WatchingAll.Add(owner) || true;
        public void StopAll(string owner) => this.WatchingAll.Remove(owner);
        public void Type(string key, bool posted = false) => this.Typed?.Invoke(this, new KeyStroke(KeyStrokeModifiers.None, key, posted));
    }

    /// <summary>The mouse and keyboard as the Assistant's Drive posts them, written down; the pointer where it was put.</summary>
    internal sealed class FakeInput : IRemoteInput
    {
        public List<string> Posted { get; } = [];
        public Point? At { get; set; } = new Point(50, 60);
        public Action<string>? OnPost { get; set; }
        public bool IsAvailable => true;
        public bool IsTrusted => true;
        public string? TrustLocation => null;
        public void RequestTrust() { }
        public void Move(double dx, double dy) { }
        public void Button(int which, bool down, int clicks) => this.Post($"button {which} {(down ? "down" : "up")} {clicks}");
        public void Wheel(double dx, double dy) { }
        public void Key(InputKey key, IReadOnlyList<string> modifiers) { }
        public void Text(string text) => this.Post($"text {text}");
        public void MoveTo(double x, double y)
        {
            this.At = new Point(x, y);
            this.Post($"move {Math.Round(x)},{Math.Round(y)}");
        }
        public void Press(InputKey key, bool down) => this.Post($"key {key.Code} {(down ? "down" : "up")}");
        public void Scroll(double dx, double dy, bool lines) => this.Post($"scroll {dx},{dy}");
        public Point? PointerAt => this.At;

        void Post(string what)
        {
            this.Posted.Add(what);
            this.OnPost?.Invoke(what);
        }
    }

    /// <summary>The person's own hands, watched for the Assistant's Drive.</summary>
    internal sealed class FakeCapture : IInputCapture
    {
        public HashSet<string> Watching { get; } = [];
        public bool IsSupported => true;
        public bool IsTrusted => true;
        public bool SecureInput { get; set; }
        public bool IsSecureInput => this.SecureInput;
        public bool CanWatchOwnInput => true;
        public void RequestTrust() { }
        public bool WatchPointer(bool on) => true;
        public bool WatchOwnInput(bool on) => this.WatchOwnInput("Kvm", on);
        public bool WatchOwnInput(string owner, bool on) => on ? this.Watching.Add(owner) || true : this.Watching.Remove(owner) || true;
        public void Touch() => this.OwnInput?.Invoke();
        public event Action<PointerMove>? PointerMoved { add { } remove { } }
        public event Action? OwnInput;
        public bool IsCapturing => false;
        public bool Start(TimeSpan limit) => false;
        public void Extend(TimeSpan limit) { }
        public void Stop(Point? pointer = null) { }
        public event Action<CapturedInput>? Captured { add { } remove { } }
        public event EventHandler? Ended { add { } remove { } }
    }

    internal sealed class FakeIdle : IIdleTime
    {
        public TimeSpan? Quiet { get; set; } = TimeSpan.FromMinutes(5);
        public TimeSpan? SinceInput() => this.Quiet;
    }

    internal sealed class FakeLauncher : IAppLauncher
    {
        public List<string> Opened { get; } = [];

        public Task<string?> OpenAsync(string target, CancellationToken cancellationToken)
        {
            this.Opened.Add(target);
            return Task.FromResult<string?>(null);
        }
    }

    internal sealed class FakePresentation : IPresentationMode
    {
        public bool IsOn { get; set; }
        public string Summary => "";
        public string ModeName => "";
        public IReadOnlyList<string> Done => [];
        public IReadOnlyList<string> Problems => [];
        public void Toggle() => this.Turn(!this.IsOn);
        public event EventHandler? Changed;

        public void Turn(bool on)
        {
            this.IsOn = on;
            this.Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    internal sealed class FakeDrawing : IScreenDrawing
    {
        public List<(DrawTool Tool, DrawPoint At)> Pointed { get; } = [];
        public List<DrawShape> Sketched { get; } = [];
        public List<bool> Ended { get; } = [];
        public int Located { get; private set; }
        public int LetGo { get; private set; }

        public void Start(DrawTool tool, DrawStyle style) { }
        public void Stop(bool discard) { }
        public void Clear() { }
        public void ShowInput(bool on) { }
        public List<string> Keys { get; } = [];
        public void ShowKeys(string text) => this.Keys.Add(text);

        public void Sketch(DrawShape? shape)
        {
            if (shape != null)
                this.Sketched.Add(shape);
        }

        public void EndSketch(bool untilCleared) => this.Ended.Add(untilCleared);
        public void LetGoSketches() => this.LetGo++;

        public void PointAt(DrawTool? tool, DrawStyle style, DrawPoint at)
        {
            if (tool is { } shown)
                this.Pointed.Add((shown, at));
        }

        public void Pin(bool pinned) { }
        public void Locate(DrawStyle style) => this.Located++;
        public void React(string glyph, string? displayId) { }

        public event EventHandler<DrawStyle>? Restyled { add { } remove { } }
        public event EventHandler? Drawn { add { } remove { } }
        public event EventHandler? StopRequested { add { } remove { } }
    }

    internal sealed class Provider(IChatClient client, bool imagesInToolResults) : IChatClientProvider, IComputerUseService
    {
        public bool TakesComputerUse { get; set; }
        public Task<IChatClient> GetChatClient(CancellationToken cancelToken = default) => Task.FromResult<IChatClient>(new NewestScreenOnly(client));
        public int? ContextWindow => null;
        public bool SupportsImagesInToolResults => imagesInToolResults;
    }

    /// <summary>The attachments, counting what's saved: a picture of the screen never is.</summary>
    sealed class CountingAttachments : IAiAttachmentStore
    {
        readonly InMemoryAiAttachmentStore inner = new();

        public int Saved { get; private set; }

        public Task<AttachmentRef> Save(ReadOnlyMemory<byte> content, string mediaType, string sessionId, CancellationToken ct = default)
        {
            this.Saved++;
            return this.inner.Save(content, mediaType, sessionId, ct);
        }

        public Task<byte[]?> Load(string attachmentId, CancellationToken ct = default) => this.inner.Load(attachmentId, ct);
        public Task Delete(string attachmentId, CancellationToken ct = default) => this.inner.Delete(attachmentId, ct);
        public Task DeleteForSession(string sessionId, CancellationToken ct = default) => this.inner.DeleteForSession(sessionId, ct);
    }

    sealed class NoCompactor : IContextCompactor
    {
        public Task<string> Summarize(string? previousSummary, IReadOnlyList<AiMessageDocument> messages, CancellationToken ct) => Task.FromResult("");
    }

    /// <summary>A model that answers each request with the next reply given, keeping what it was sent.</summary>
    internal sealed class ScriptedChat : IChatClient
    {
        readonly Queue<AIContent[]> replies = new();

        public List<List<ChatMessage>> Requests { get; } = [];

        public ScriptedChat Reply(params AIContent[] contents)
        {
            this.replies.Enqueue(contents);
            return this;
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            this.Requests.Add(messages.ToList());
            return Stream(this.replies.Dequeue(), $"m{this.Requests.Count}", cancellationToken);
        }

        static async IAsyncEnumerable<ChatResponseUpdate> Stream(AIContent[] contents, string id, [EnumeratorCancellation] CancellationToken ct)
        {
            await Task.Yield();
            foreach (var content in contents)
                yield return new ChatResponseUpdate(ChatRole.Assistant, [content]) { MessageId = id };
        }

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            => this.GetStreamingResponseAsync(messages, options, cancellationToken).ToChatResponseAsync(cancellationToken);

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose() { }
    }
}

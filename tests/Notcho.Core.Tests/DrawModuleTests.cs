using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Notcho.Deck;
using Notcho.Deck.Modules;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>The Deck's Draw page, as the computer hears it: a phone's touches drawn on the right display, with Draw's tools.</summary>
public sealed class DrawModuleTests
{
    static readonly ShowDisplay Main = new("main", "Built-in", true, new Rect(0, 0, 1000, 500));
    static readonly ShowDisplay Second = new("second", "Projector", false, new Rect(1000, 0, 2000, 1000));

    [Fact]
    public void AShareOfTheDisplayIsTheSamePointOnTheScreenKeptOnIt()
    {
        Assert.Equal(new DrawPoint(2000, 250), DrawModule.Place(Second.Frame, 0.5, 0.25));
        Assert.Equal(new DrawPoint(3000, 0), DrawModule.Place(Second.Frame, 7, -1));
        Assert.Equal(new DrawPoint(500, 250), DrawModule.Place(Main.Frame, Double.NaN, Double.PositiveInfinity));
    }

    [Fact]
    public void AColourGoesToThePhoneAsCss() => Assert.Equal("#FF8000", DrawModule.Hex(Color.FromRgb(255, 128, 0)));

    [Fact]
    public async Task APhoneIsToldTheToolsAndDisplaysThenDrawsOnThePickedDisplay()
    {
        var (module, drawing, _) = Make();
        var phone = new Phone(module);

        var ready = await phone.Next();
        Assert.Equal(DrawMessages.Ready, ready.T);
        Assert.Equal(["pen", "circle", "arrow", "rectangle"], ready.Tools!.Select(t => t.Id));
        Assert.Equal("main", ready.Screen);
        Assert.Equal(2, ready.Screens!.Count);

        phone.Say(new DrawFrame(DrawMessages.Screen, Id: "second"));
        Assert.Equal("second", (await phone.Next()).Screen);
        phone.Say(new DrawFrame(DrawMessages.Down, X: 0, Y: 0));
        phone.Say(new DrawFrame(DrawMessages.Move, X: 0.5, Y: 0.5));
        phone.Say(new DrawFrame(DrawMessages.Up));
        phone.End();

        var drawn = drawing.Sketches.OfType<DrawShape>().Last();
        Assert.Equal(DrawTool.Pen, drawn.Tool);
        Assert.Equal(new DrawPoint(1000, 0), drawn.Points[0]);
        Assert.Equal(new DrawPoint(2000, 500), drawn.Points[^1]);
        // The pen's drawings stay while it's held: the phone leaving lets go of them.
        Assert.Equal([false], drawing.Ends);
        Assert.Equal(1, drawing.LetGos);
    }

    [Fact]
    public async Task PickingAnotherToolLetsGoOfWhatTheLastHeldAndAShapeIsKeptToTwoPoints()
    {
        var (module, drawing, _) = Make();
        var phone = new Phone(module);
        await phone.Next();

        phone.Say(new DrawFrame(DrawMessages.Down, X: 0.1, Y: 0.1));
        phone.Say(new DrawFrame(DrawMessages.Up));
        phone.Say(new DrawFrame(DrawMessages.Tool, Id: "arrow"));
        phone.Say(new DrawFrame(DrawMessages.Down, X: 0.1, Y: 0.1));
        phone.Say(new DrawFrame(DrawMessages.Move, X: 0.3, Y: 0.2));
        phone.Say(new DrawFrame(DrawMessages.Move, X: 0.6, Y: 0.4));
        phone.End();

        // Picking the arrow let go of the pen's line; the arrow never finished, so leaving has nothing held to let go of.
        Assert.Equal(1, drawing.LetGos);
        var arrow = drawing.Sketches.OfType<DrawShape>().Last();
        Assert.Equal(DrawTool.Arrow, arrow.Tool);
        Assert.Equal(2, arrow.Points.Count);
        Assert.Equal(new DrawPoint(600, 200), arrow.Points[1]);
        // Left mid-stroke: the shape in progress goes too.
        Assert.Null(drawing.Sketches[^1]);
    }

    [Fact]
    public async Task TiltingPointsWithALaserEvenWithNoLaserAmongTheTools()
    {
        var (module, drawing, _) = Make();
        var phone = new Phone(module);
        await phone.Next();

        phone.Say(new DrawFrame(DrawMessages.Point, X: 0.5, Y: 0.5));
        phone.Say(new DrawFrame(DrawMessages.Hide));
        phone.End();

        Assert.Equal((DrawTool.Laser, new DrawPoint(500, 250)), (drawing.Pointed[0].Tool, drawing.Pointed[0].At));
        Assert.Null(drawing.Pointed[1].Tool);
    }

    [Fact]
    public async Task TurnedOffInSettingsAPhoneIsToldWhyAndDrawsNothing()
    {
        var (module, drawing, settings) = Make();
        settings.DrawFromPhones = false;
        var phone = new Phone(module);

        Assert.Equal(DrawMessages.Denied, (await phone.Next()).T);
        phone.Say(new DrawFrame(DrawMessages.Down, X: 0.5, Y: 0.5));
        phone.End();

        Assert.Empty(drawing.Sketches.OfType<DrawShape>());
    }

    [Fact]
    public async Task FramesSentTogetherAreDrawnInTheOrderTheyHappened()
    {
        var (module, drawing, _) = Make();
        var phone = new Phone(module);
        await phone.Next();

        // One call, as the page sends what piled up while the last was on its way.
        phone.Say(
            new DrawFrame(DrawMessages.Tool, Id: "rectangle"),
            new DrawFrame(DrawMessages.Down, X: 0.1, Y: 0.2),
            new DrawFrame(DrawMessages.Move, X: 0.2, Y: 0.3),
            new DrawFrame(DrawMessages.Move, X: 0.4, Y: 0.6),
            new DrawFrame(DrawMessages.Up));

        var shape = drawing.Sketches.OfType<DrawShape>().Last();
        Assert.Equal(DrawTool.Rectangle, shape.Tool);
        Assert.Equal(new DrawPoint(100, 100), shape.Points[0]);
        Assert.Equal(new DrawPoint(400, 300), shape.Points[1]);
        Assert.Equal([false], drawing.Ends);
        Assert.Equal(1, module.Listeners);
        phone.End();
        Assert.Equal(0, module.Listeners);
    }

    [Fact]
    public void APhoneThatHasntJoinedOrHasLeftDrawsNothing()
    {
        var (module, drawing, _) = Make();
        module.Send("stranger", [new DrawFrame(DrawMessages.Down, X: 0.5, Y: 0.5), new DrawFrame(DrawMessages.Up)]);
        module.Send("stranger", null);

        var phone = new Phone(module);
        phone.End();
        phone.Say(new DrawFrame(DrawMessages.Down, X: 0.5, Y: 0.5));

        Assert.Empty(drawing.Sketches.OfType<DrawShape>());
    }

    [Fact]
    public void OnlyTheFirstBatchsWorthOfFramesIsTakenFromOneCall()
    {
        var (module, drawing, _) = Make();
        var phone = new Phone(module);

        // The pen keeps a point only when it moved enough: each one here moves along.
        var frames = new List<DrawFrame> { new(DrawMessages.Down, X: 0, Y: 0) };
        frames.AddRange(Enumerable.Range(1, DrawFrame.MaxBatch + 50).Select(i => new DrawFrame(DrawMessages.Move, X: i * 3 / 1000.0, Y: 0)));
        phone.Say([.. frames]);

        var pen = drawing.Sketches.OfType<DrawShape>().Last();
        // The down and the first 255 moves, three points apart: the last taken is 765 points across.
        Assert.Equal((DrawFrame.MaxBatch - 1) * 3, pen.Points[^1].X, 3);
    }

    [Fact]
    public async Task APhoneMagnifiesWhereItsFingerIsAtItsOwnZoomAndLensKeptToTheLoupes()
    {
        var (module, drawing, _) = Make();
        var phone = new Phone(module);

        var magnifier = (await phone.Next()).Magnifier!;
        Assert.True(magnifier.Can);
        Assert.Null(magnifier.Why);
        Assert.Equal((2, 1.5, 6, PointerTools.LoupeRadius), (magnifier.Zoom, magnifier.MinZoom, magnifier.MaxZoom, magnifier.Lens));

        phone.Say(new DrawFrame(DrawMessages.Magnify, X: 0.5, Y: 0.5, Zoom: 3, Lens: 150));
        phone.Say(new DrawFrame(DrawMessages.Magnify, X: 0.25, Y: 0.5, Zoom: 40, Lens: 1));
        phone.Say(new DrawFrame(DrawMessages.Hide));

        Assert.Equal((DrawTool.Magnifier, new DrawPoint(500, 250)), (drawing.Pointed[0].Tool, drawing.Pointed[0].At));
        Assert.Equal((3, 150), (drawing.Pointed[0].Style.Width, drawing.Pointed[0].Style.Lens));
        // Past what the loupe draws: kept to its most and least.
        Assert.Equal((6, PointerTools.Lens.Min), (drawing.Pointed[1].Style.Width, drawing.Pointed[1].Style.Lens));
        Assert.Equal(new DrawPoint(250, 250), drawing.Pointed[1].At);
        Assert.Null(drawing.Pointed[2].Tool);
    }

    [Fact]
    public async Task APhoneStartsFromTheComputersMagnifierWhichIsntAmongItsTools()
    {
        var (module, drawing, service, _) = MakeWithService();
        var added = service.Add(DrawTool.Magnifier);
        service.Update(added.Id, t => t with { Width = 3.5, Lens = 180 });
        var phone = new Phone(module);

        var ready = await phone.Next();
        Assert.DoesNotContain(ready.Tools!, t => t.Kind == nameof(DrawTool.Magnifier));
        Assert.Equal((3.5, 180), (ready.Magnifier!.Zoom, ready.Magnifier.Lens));

        // A magnify frame with no zoom or lens of its own has the magnifier's.
        phone.Say(new DrawFrame(DrawMessages.Magnify, X: 0.5, Y: 0.5));
        Assert.Equal(3.5, drawing.Pointed[0].Style.Width);
    }

    [Fact]
    public async Task APhoneLeavingWhileMagnifyingPutsTheLoupeAway()
    {
        var (module, drawing, _) = Make();
        var phone = new Phone(module);
        await phone.Next();

        phone.Say(new DrawFrame(DrawMessages.Magnify, X: 0.5, Y: 0.5, Zoom: 2, Lens: 110));
        phone.End();

        Assert.Equal(DrawTool.Magnifier, drawing.Pointed[0].Tool);
        Assert.Null(drawing.Pointed[^1].Tool);
    }

    [Fact]
    public async Task WithoutScreenRecordingThePhoneIsToldWhyAndNothingIsMagnifiedUntilItsAllowed()
    {
        var capture = new DrawTests.FakeCapture(CapturePermission.Denied);
        var (module, drawing, service, _) = MakeWithService(capture);
        var phone = new Phone(module);

        var magnifier = (await phone.Next()).Magnifier!;
        Assert.False(magnifier.Can);
        Assert.Contains("Screen Recording", magnifier.Why);

        // Tried anyway (a page from before it was told): nothing shows, and it's told again why.
        phone.Say(new DrawFrame(DrawMessages.Magnify, X: 0.5, Y: 0.5, Zoom: 2, Lens: 110));
        Assert.Empty(drawing.Pointed);
        Assert.False((await phone.Next()).Magnifier!.Can);

        // Allowed, as Draw asked for it: the phone hears at once.
        capture.Permission = CapturePermission.Granted;
        await service.RequestMagnifierAccessAsync();
        var now = await phone.Next();
        Assert.Equal(DrawMessages.Ready, now.T);
        Assert.True(now.Magnifier!.Can);
        phone.Say(new DrawFrame(DrawMessages.Magnify, X: 0.5, Y: 0.5, Zoom: 2, Lens: 110));
        Assert.Equal(DrawTool.Magnifier, drawing.Pointed[0].Tool);
    }

    [Fact]
    public void ThePhonesZoomAndLensAreTakenOnlyWhenTheyreNumbers()
    {
        var style = DrawModule.MagnifierStyle(null, Double.NaN, Double.PositiveInfinity);
        Assert.Equal((PointerTools.Size(DrawTool.Magnifier).Default, PointerTools.LoupeRadius), (style.Width, style.Lens));
    }

    static (DrawModule Module, DrawTests.FakeDrawing Drawing, DrawSettings Settings) Make()
    {
        var made = MakeWithService();
        return (made.Module, made.Drawing, made.Settings);
    }

    /// <summary>The module with Draw's own service, for what the computer does there; with a capture that may see the screen or not.</summary>
    static (DrawModule Module, DrawTests.FakeDrawing Drawing, DrawService Service, DrawSettings Settings) MakeWithService(IScreenCapture? capture = null)
    {
        var settings = new DrawSettings();
        settings.Bind(new DrawTests.MemorySettings());
        var drawing = new DrawTests.FakeDrawing();
        IScreenCapture[] captures = capture == null ? [] : [capture];
        var service = new DrawService([drawing], [], captures, settings, new Inline(), NullLogger<DrawService>.Instance);
        var module = new DrawModule(service, settings, [drawing], [new TwoDisplays()], new ServiceCollection().BuildServiceProvider(), new Inline(),
            NullLogger<DrawModule>.Instance, new DrawModuleLocalized(Strings.For<DrawModule>()));
        return (module, drawing, service, settings);
    }

    /// <summary>A paired phone on the hub: what it says goes to the module as the hub would send it, what it's told is kept in order.</summary>
    sealed class Phone : IDrawListener
    {
        readonly DrawModule module;
        readonly Channel<DrawFrame> told = Channel.CreateUnbounded<DrawFrame>();

        public Phone(DrawModule module)
        {
            this.module = module;
            module.Join(this);
        }

        public string Id => "c1";

        public void Say(params DrawFrame[] frames) => this.module.Send(this.Id, frames);

        public void End() => this.module.Leave(this.Id);

        public async Task<DrawFrame> Next() => await this.told.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));

        public Task ToldAsync(DrawFrame frame)
        {
            this.told.Writer.TryWrite(frame);
            return Task.CompletedTask;
        }
    }

    sealed class TwoDisplays : IShowWindows
    {
        public IReadOnlyList<ShowDisplay> Displays => [Main, Second];
        public event EventHandler? DisplaysChanged { add { } remove { } }
        public void Configure(Window window, ShowWindowRole role) { }
        public void FullScreen(Window window, string displayId) { }
        public void Windowed(Window window, string? displayId, Size size) { }
        public void Present(Window window) { }
        public IDisposable BeginShow(Func<string, bool> key) => throw new NotSupportedException();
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

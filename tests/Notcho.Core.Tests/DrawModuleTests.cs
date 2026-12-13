using System.Text.Json.Serialization.Metadata;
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
        var phone = new Phone();
        var run = module.RunAsync(phone, CancellationToken.None);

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
        await run;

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
        var phone = new Phone();
        var run = module.RunAsync(phone, CancellationToken.None);
        await phone.Next();

        phone.Say(new DrawFrame(DrawMessages.Down, X: 0.1, Y: 0.1));
        phone.Say(new DrawFrame(DrawMessages.Up));
        phone.Say(new DrawFrame(DrawMessages.Tool, Id: "arrow"));
        phone.Say(new DrawFrame(DrawMessages.Down, X: 0.1, Y: 0.1));
        phone.Say(new DrawFrame(DrawMessages.Move, X: 0.3, Y: 0.2));
        phone.Say(new DrawFrame(DrawMessages.Move, X: 0.6, Y: 0.4));
        phone.End();
        await run;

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
        var phone = new Phone();
        var run = module.RunAsync(phone, CancellationToken.None);
        await phone.Next();

        phone.Say(new DrawFrame(DrawMessages.Point, X: 0.5, Y: 0.5));
        phone.Say(new DrawFrame(DrawMessages.Hide));
        phone.End();
        await run;

        Assert.Equal((DrawTool.Laser, new DrawPoint(500, 250)), (drawing.Pointed[0].Tool, drawing.Pointed[0].At));
        Assert.Null(drawing.Pointed[1].Tool);
    }

    [Fact]
    public async Task TurnedOffInSettingsAPhoneIsToldWhyAndDrawsNothing()
    {
        var (module, drawing, settings) = Make();
        settings.DrawFromPhones = false;
        var phone = new Phone();
        var run = module.RunAsync(phone, CancellationToken.None);

        Assert.Equal(DrawMessages.Denied, (await phone.Next()).T);
        phone.Say(new DrawFrame(DrawMessages.Down, X: 0.5, Y: 0.5));
        phone.End();
        await run;

        Assert.Empty(drawing.Sketches.OfType<DrawShape>());
    }

    static (DrawModule Module, DrawTests.FakeDrawing Drawing, DrawSettings Settings) Make()
    {
        var settings = new DrawSettings();
        settings.Bind(new DrawTests.MemorySettings());
        var drawing = new DrawTests.FakeDrawing();
        var service = new DrawService([drawing], [], [], settings, new Inline(), NullLogger<DrawService>.Instance);
        var module = new DrawModule(service, settings, [drawing], [new TwoDisplays()], new ServiceCollection().BuildServiceProvider(), new Inline(),
            NullLogger<DrawModule>.Instance, new DrawModuleLocalized(Strings.For<DrawModule>()));
        return (module, drawing, settings);
    }

    /// <summary>A paired phone: what it says is queued, what it's told is kept in order.</summary>
    sealed class Phone : IDeckPeer
    {
        readonly Channel<DrawFrame> said = Channel.CreateUnbounded<DrawFrame>();
        readonly Channel<DrawFrame> told = Channel.CreateUnbounded<DrawFrame>();

        public string DeviceId => "d1";

        public string DeviceName => "Phone";

        public void Say(DrawFrame frame) => this.said.Writer.TryWrite(frame);

        public void End() => this.said.Writer.TryComplete();

        public async Task<DrawFrame> Next() => await this.told.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));

        public ValueTask SendAsync<T>(T frame, JsonTypeInfo<T> type)
        {
            if (frame is DrawFrame f)
                this.told.Writer.TryWrite(f);
            return ValueTask.CompletedTask;
        }

        public async IAsyncEnumerable<T> ReceiveAsync<T>(JsonTypeInfo<T> type)
        {
            await foreach (var frame in this.said.Reader.ReadAllAsync())
                yield return (T)(object)frame;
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

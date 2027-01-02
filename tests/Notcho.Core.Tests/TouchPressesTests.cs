using Microsoft.Extensions.Logging.Abstractions;
using Notcho.Chips;
using Notcho.Deck;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Services.Deck;

namespace Notcho.Core.Tests;

/// <summary>
/// The trackpad's bindings pressed over a pretend pad: read only while something's bound, a slide moving a dial or
/// pressing an action each way with the pointer held, a corner's double tap only while taps don't click, and nothing while
/// presenting.
/// </summary>
public class TouchPressesTests
{
    sealed class FakePad : ITouchSource
    {
        Action<TouchFrame>? handler;
        public bool IsSupported => true;
        public bool TapsClick { get; set; }
        public TouchModifiers Modifiers { get; set; }
        public List<bool> Holds { get; } = [];
        public bool Watched => this.handler != null;
        double ms;

        public IDisposable Watch(Action<TouchFrame> frame)
        {
            this.handler = frame;
            return new Gone(() => this.handler = null);
        }

        public void HoldPointer(bool hold) => this.Holds.Add(hold);

        public List<bool> Scrolls { get; } = [];
        public TouchPadKind Kind { get; set; } = TouchPadKind.Trackpad;

        public void HoldScroll(bool hold) => this.Scrolls.Add(hold);

        public void Finger(double x, double y, bool touching = true, int id = 1, double after = 10)
        {
            this.ms += after;
            this.handler?.Invoke(new TouchFrame("pad", this.Kind, 1.6, TimeSpan.FromMilliseconds(this.ms), [new TouchContact(id, x, y, 9, touching)]));
        }

        sealed class Gone(Action gone) : IDisposable
        {
            public void Dispose() => gone();
        }
    }

    sealed class Presenting : IPresentationMode
    {
        public bool IsOn { get; set; }
        public string Summary => "";
        public string ModeName => "";
        public IReadOnlyList<string> Done => [];
        public IReadOnlyList<string> Problems => [];
        public void Toggle() { }
        public event EventHandler? Changed { add { } remove { } }
    }

    sealed class DialSource(params DeckDialAction[] dials) : IDeckActionSource
    {
        public IEnumerable<DeckAction> Actions => [];
        public IEnumerable<DeckDialAction> Dials => dials;
        public event EventHandler? Changed { add { } remove { } }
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

    double volume = 40;

    DeckDialAction Volume => new()
    {
        Id = "media.volume", Name = "Volume", Look = DeckKit.Look("volume-2"), Minimum = () => 0, Maximum = () => 100,
        Value = () => this.volume, Format = v => $"{v:0}%", Set = v => DeckKit.Done(() => this.volume = v)
    };

    async Task<(PressRig Rig, TouchPresses Touch, FakePad Pad, Presenting Presenting)> Make(params PressesTests.FakeAction[] actions)
    {
        var rig = await PressRig.Make(actions);
        rig.Host.Sources.Add(new DialSource(this.Volume));
        var pad = new FakePad();
        var presenting = new Presenting();
        var touch = new TouchPresses([pad], rig.Presses, rig.Settings, rig.Host, new Inline(), [presenting], [], NullLogger<TouchPresses>.Instance);
        await touch.StartAsync(CancellationToken.None);
        return (rig, touch, pad, presenting);
    }

    static Dictionary<string, string> Slide(string how) => new() { [TouchPresses.SlideParameter] = how };

    [Fact]
    public async Task ThePadIsRead_OnlyWhileSomethingsBoundToIt()
    {
        var (rig, _, pad, _) = await Make();
        Assert.False(pad.Watched);

        var bound = rig.Presses.Add(new MovedBinding(PressTriggers.Edge, "right", "media.volume", Slide(TouchPresses.SlideDial)));
        Assert.True(pad.Watched);

        rig.Presses.Remove(bound!.Id);
        Assert.False(pad.Watched);
    }

    [Fact]
    public async Task SlidingUpTheRightEdge_RaisesTheDial_FromWhereItWas_ThePointerHeldMeanwhile()
    {
        var (rig, touch, pad, _) = await Make();
        rig.Presses.Add(new MovedBinding(PressTriggers.Edge, "right", "media.volume", Slide(TouchPresses.SlideDial)));
        var shown = new List<SlideShown>();
        touch.Shown += (_, s) => shown.Add(s);

        pad.Finger(0.98, 0.30);
        pad.Finger(0.98, 0.42);
        pad.Finger(0.98, 0.52);
        Assert.Equal(60, this.volume, 6);
        Assert.Equal([true], pad.Holds);

        pad.Finger(0.98, 0.52, touching: false);
        Assert.Equal([true, false], pad.Holds);
        Assert.Equal(0.6, shown[^1].Level!.Value, 6);
        Assert.Equal("Volume 60%", shown[^1].Text);
    }

    [Fact]
    public async Task AnActionEachWay_IsPressedOnceAStep()
    {
        var up = new PressesTests.FakeAction("media.next");
        var down = new PressesTests.FakeAction("media.previous");
        var (rig, _, pad, _) = await Make(up, down);
        rig.Presses.Add(new MovedBinding(PressTriggers.Edge, "left", "media.next", Slide(TouchPresses.SlideMore)));
        rig.Presses.Add(new MovedBinding(PressTriggers.Edge, "left", "media.previous", Slide(TouchPresses.SlideLess)));

        pad.Finger(0.02, 0.50);
        pad.Finger(0.02, 0.61);
        pad.Finger(0.02, 0.72);
        pad.Finger(0.02, 0.60);
        pad.Finger(0.02, 0.60, touching: false);

        Assert.Equal(2, up.Runs);
        Assert.Equal(2, down.Runs);
    }

    [Fact]
    public async Task ACorner_IsTappedOnlyWhileATapDoesntClick()
    {
        var action = new PressesTests.FakeAction("awake.toggle");
        var (rig, touch, pad, _) = await Make(action);
        pad.TapsClick = true;
        rig.Presses.Add(new MovedBinding(PressTriggers.Corner, "top-right", "awake.toggle"));

        void TapTwice()
        {
            pad.Finger(0.97, 0.97, after: 500);
            pad.Finger(0.97, 0.97, touching: false, after: 60);
            pad.Finger(0.97, 0.97, id: 2, after: 100);
            pad.Finger(0.97, 0.97, touching: false, id: 2, after: 60);
        }

        TapTwice();
        Assert.False(pad.Watched);

        pad.TapsClick = false;
        touch.Follow();
        TapTwice();
        await Task.Delay(50);
        Assert.Equal(1, action.Runs);
    }

    [Fact]
    public async Task NothingIsPressed_WhilePresenting()
    {
        var (rig, _, pad, presenting) = await Make();
        rig.Presses.Add(new MovedBinding(PressTriggers.Edge, "right", "media.volume", Slide(TouchPresses.SlideDial)));
        presenting.IsOn = true;

        pad.Finger(0.98, 0.30);
        pad.Finger(0.98, 0.52);

        Assert.Equal(40, this.volume);
        Assert.Empty(pad.Holds);
    }

    [Fact]
    public async Task AMagicMouseSlide_HoldsTheScrolls_NotThePointer_AndItsCornersDontWaitForTapToClick()
    {
        var (rig, _, pad, _) = await Make();
        rig.Settings.TouchMagicMouse = true;
        pad.Kind = TouchPadKind.MagicMouse;
        pad.TapsClick = true;
        rig.Presses.Add(new MovedBinding(PressTriggers.MouseEdge, "right", "media.volume", Slide(TouchPresses.SlideDial)));
        rig.Presses.Add(new MovedBinding(PressTriggers.MouseCorner, "top-left", "media.volume"));

        pad.Finger(0.98, 0.30);
        pad.Finger(0.98, 0.52);
        pad.Finger(0.98, 0.52, touching: false);

        Assert.Equal([true, false], pad.Scrolls);
        Assert.Equal([false], pad.Holds);
        Assert.Equal([TouchCorner.TopLeft], TouchPresses.FeelOf(rig.Presses.All, rig.Settings, tapsClick: true).Mouse.Corners);
    }

    [Fact]
    public async Task TheMagicMousesBindings_CountOnlyWhileItsSwitchedOn()
    {
        var (rig, _, _, _) = await Make();
        rig.Presses.Add(new MovedBinding(PressTriggers.MouseEdge, "top", "media.volume", Slide(TouchPresses.SlideDial)));

        var off = TouchPresses.FeelOf(rig.Presses.All, rig.Settings, tapsClick: false);
        rig.Settings.TouchMagicMouse = true;
        var on = TouchPresses.FeelOf(rig.Presses.All, rig.Settings, tapsClick: false);

        Assert.Empty(off.Mouse.Edges);
        Assert.Equal([TouchEdge.Top], on.Mouse.Edges);
        Assert.Empty(on.Trackpad.Edges);
    }
}

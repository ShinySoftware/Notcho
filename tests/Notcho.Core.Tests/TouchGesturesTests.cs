using Notcho.Platform;
using Notcho.Services.Deck;

namespace Notcho.Core.Tests;

/// <summary>
/// Edge slides and corner taps from a pad's frames: a slide only once it's gone far enough along a bound edge, a second
/// finger cancelling it, palms passed over, corners as two quick still taps, and a slide's value and steps.
/// </summary>
public class TouchGesturesTests
{
    const double Aspect = 1.6;
    static readonly TouchFeel Everything = new([TouchEdge.Left, TouchEdge.Right, TouchEdge.Top, TouchEdge.Bottom], [TouchCorner.TopLeft, TouchCorner.TopRight, TouchCorner.BottomLeft, TouchCorner.BottomRight]);

    static TouchFrame Frame(double ms, params TouchContact[] contacts) => new("pad", TouchPadKind.Trackpad, Aspect, TimeSpan.FromMilliseconds(ms), contacts);

    static TouchContact Finger(double x, double y, bool touching = true, int id = 1) => new(id, x, y, 9, touching);

    static List<TouchGesture> Play(TouchGestures gestures, TouchFeel feel, params TouchFrame[] frames)
        => frames.SelectMany(f => gestures.Feed(f, feel)).ToList();

    [Fact]
    public void AFingerSlidingUpTheRightEdge_IsASlide_OnceItsGoneFarEnough()
    {
        var said = Play(new TouchGestures(), Everything,
            Frame(0, Finger(0.98, 0.30)),
            Frame(10, Finger(0.98, 0.35)),
            Frame(20, Finger(0.98, 0.42)),
            Frame(30, Finger(0.97, 0.50)),
            Frame(40, Finger(0.97, 0.50, touching: false)));

        Assert.Equal(
        [
            new SlideBegan("pad", TouchPadKind.Trackpad, TouchEdge.Right),
            new Slid("pad", TouchPadKind.Trackpad, TouchEdge.Right, 0.08),
            new SlideEnded("pad", TouchPadKind.Trackpad, TouchEdge.Right, false)
        ], said.Select(g => g is Slid s ? s with { By = Math.Round(s.By, 3) } : g));
    }

    [Fact]
    public void ABrush_AndAFingerHeadingIntoThePad_AreNothing()
    {
        var brush = Play(new TouchGestures(), Everything,
            Frame(0, Finger(0.02, 0.5)), Frame(10, Finger(0.02, 0.55)), Frame(20, Finger(0.02, 0.55, touching: false)));
        var pointer = Play(new TouchGestures(), Everything,
            Frame(0, Finger(0.02, 0.5)), Frame(10, Finger(0.2, 0.52)), Frame(20, Finger(0.3, 0.7)), Frame(30, Finger(0.3, 0.7, touching: false)));

        Assert.Empty(brush);
        Assert.Empty(pointer);
    }

    [Fact]
    public void OnlyABoundEdge_InItsPart_StartsASlide()
    {
        var feel = new TouchFeel([TouchEdge.Left], [], Left: EdgePart.LowerHalf);

        var upper = Play(new TouchGestures(), feel, Frame(0, Finger(0.02, 0.7)), Frame(10, Finger(0.02, 0.9)));
        var lower = Play(new TouchGestures(), feel, Frame(0, Finger(0.02, 0.2)), Frame(10, Finger(0.02, 0.4)));
        var right = Play(new TouchGestures(), feel, Frame(0, Finger(0.98, 0.2)), Frame(10, Finger(0.98, 0.4)));

        Assert.Empty(upper);
        Assert.IsType<SlideBegan>(Assert.Single(lower));
        Assert.Empty(right);
    }

    [Fact]
    public void ASecondFinger_CancelsASlide_AndNothingStartsUntilAllHaveLifted()
    {
        var said = Play(new TouchGestures(), Everything,
            Frame(0, Finger(0.5, 0.98)),
            Frame(10, Finger(0.65, 0.98)),
            Frame(20, Finger(0.7, 0.98), Finger(0.4, 0.5, id: 2)),
            Frame(30, Finger(0.8, 0.98)),
            Frame(40, Finger(0.9, 0.98)),
            Frame(50, Finger(0.9, 0.98, touching: false)),
            Frame(60, Finger(0.5, 0.98, id: 3)),
            Frame(70, Finger(0.7, 0.98, id: 3)));

        Assert.Equal(
        [
            new SlideBegan("pad", TouchPadKind.Trackpad, TouchEdge.Top),
            new SlideEnded("pad", TouchPadKind.Trackpad, TouchEdge.Top, true),
            new SlideBegan("pad", TouchPadKind.Trackpad, TouchEdge.Top)
        ], said);
    }

    [Fact]
    public void APalmOnTheEdge_IsPassedOver_AndDoesntCancelTheFinger()
    {
        var palm = new TouchContact(9, 0.5, 0.02, 40, true);
        var said = Play(new TouchGestures(), Everything,
            Frame(0, Finger(0.98, 0.3), palm),
            Frame(10, Finger(0.98, 0.5), palm));

        Assert.IsType<SlideBegan>(Assert.Single(said));
    }

    [Fact]
    public void TwoQuickStillTapsInACorner_AreACornerTap()
    {
        var gestures = new TouchGestures();
        var said = Play(gestures, Everything,
            Frame(0, Finger(0.97, 0.97)), Frame(80, Finger(0.97, 0.97, touching: false)),
            Frame(250, Finger(0.97, 0.96, id: 2)), Frame(320, Finger(0.97, 0.96, touching: false, id: 2)));

        Assert.Equal([new CornerTapped("pad", TouchPadKind.Trackpad, TouchCorner.TopRight)], said);
    }

    [Fact]
    public void OneTap_ASlowTap_TapsTooFarApart_OrInAnotherCorner_AreNothing()
    {
        Assert.Empty(Play(new TouchGestures(), Everything, Frame(0, Finger(0.02, 0.02)), Frame(80, Finger(0.02, 0.02, touching: false))));
        Assert.Empty(Play(new TouchGestures(), Everything,
            Frame(0, Finger(0.02, 0.02)), Frame(400, Finger(0.02, 0.02, touching: false)),
            Frame(500, Finger(0.02, 0.02, id: 2)), Frame(900, Finger(0.02, 0.02, touching: false, id: 2))));
        Assert.Empty(Play(new TouchGestures(), Everything,
            Frame(0, Finger(0.02, 0.02)), Frame(80, Finger(0.02, 0.02, touching: false)),
            Frame(700, Finger(0.02, 0.02, id: 2)), Frame(780, Finger(0.02, 0.02, touching: false, id: 2))));
        Assert.Empty(Play(new TouchGestures(), Everything,
            Frame(0, Finger(0.02, 0.02)), Frame(80, Finger(0.02, 0.02, touching: false)),
            Frame(200, Finger(0.98, 0.02, id: 2)), Frame(280, Finger(0.98, 0.02, touching: false, id: 2))));
    }

    [Fact]
    public void ACornerNothingsBoundTo_IsNeverTapped()
    {
        var feel = new TouchFeel([], [TouchCorner.BottomLeft]);

        Assert.Empty(Play(new TouchGestures(), feel,
            Frame(0, Finger(0.97, 0.97)), Frame(80, Finger(0.97, 0.97, touching: false)),
            Frame(250, Finger(0.97, 0.97, id: 2)), Frame(320, Finger(0.97, 0.97, touching: false, id: 2))));
    }

    [Fact]
    public void ASlideKeptForTheGate_StartsOnlyWhileItsHeld()
    {
        var without = new TouchFeel([TouchEdge.Right], [], Gated: true);
        var with = without with { GateHeld = true };

        Assert.Empty(Play(new TouchGestures(), without, Frame(0, Finger(0.98, 0.3)), Frame(10, Finger(0.98, 0.5))));
        Assert.IsType<SlideBegan>(Assert.Single(Play(new TouchGestures(), with, Frame(0, Finger(0.98, 0.3)), Frame(10, Finger(0.98, 0.5)))));
    }

    [Fact]
    public void ACorner_IsSquareOnTheSurface()
    {
        // Eight percent of a wide pad's width is more of its height.
        Assert.Equal(TouchCorner.TopLeft, TouchGestures.CornerAt(0.05, 0.9, Aspect));
        Assert.Null(TouchGestures.CornerAt(0.05, 0.85, Aspect));
        Assert.Null(TouchGestures.CornerAt(0.5, 0.99, Aspect));
    }

    [Fact]
    public void AnAbsoluteDial_GoesAcrossItsRangeInHalfThePad_AQuarterAsFarWhenFine()
    {
        var slide = new EdgeSlide(start: 40, minimum: 0, maximum: 100);

        slide.Move(0.1, fine: false);
        Assert.Equal(60, slide.Value, 6);
        slide.Move(0.4, fine: true);
        Assert.Equal(80, slide.Value, 6);
        slide.Move(1, fine: false);
        Assert.Equal(100, slide.Value);
        Assert.Equal(0, slide.Move(-0.1, fine: false));
    }

    [Fact]
    public void Steps_AreOneEachFifthOfATenth_EachWay()
    {
        var slide = new EdgeSlide();

        Assert.Equal(0, slide.Move(0.04, fine: false));
        Assert.Equal(1, slide.Move(0.02, fine: false));
        Assert.Equal(2, slide.Move(0.1, fine: false));
        Assert.Equal(-3, slide.Move(-0.15, fine: false));
        Assert.Equal(0, slide.Move(0.1, fine: true));
    }
}

using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Services.Deck;

namespace Notcho.Core.Tests;

/// <summary>
/// Drawing on the screen: the shapes' arithmetic, and the service between the keys, the notch's buttons and the overlay
/// (driven through fakes of both, as the heads' own windows can't run in a test).
/// </summary>
public sealed class DrawTests
{
    // ---------------------------------------------------------------------------------------------
    // Geometry
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void End_WithoutShift_IsWhereThePointerIs()
        => Assert.Equal(new DrawPoint(37, 12), DrawGeometry.End(DrawTool.Rectangle, new DrawPoint(0, 0), new DrawPoint(37, 12), shift: false));

    [Theory]
    [InlineData(100, 10, 100.498756, 0)]
    [InlineData(100, 90, 95.131488, 95.131488)]
    [InlineData(-5, 100, 0, 100.124922)]
    public void End_ShiftKeepsAnArrowTo45Degrees(double x, double y, double expectedX, double expectedY)
    {
        var end = DrawGeometry.End(DrawTool.Arrow, new DrawPoint(0, 0), new DrawPoint(x, y), shift: true);
        Assert.Equal(expectedX, end.X, 4);
        Assert.Equal(expectedY, end.Y, 4);
    }

    [Theory]
    [InlineData(DrawTool.Circle)]
    [InlineData(DrawTool.Rectangle)]
    public void End_ShiftKeepsACircleOrRectangleSquare_TowardsThePointer(DrawTool tool)
    {
        Assert.Equal(new DrawPoint(150, 150), DrawGeometry.End(tool, new DrawPoint(50, 50), new DrawPoint(150, 80), shift: true));
        Assert.Equal(new DrawPoint(-30, 130), DrawGeometry.End(tool, new DrawPoint(50, 50), new DrawPoint(-30, 70), shift: true));
    }

    [Fact]
    public void End_ShiftLeavesThePenAlone()
        => Assert.Equal(new DrawPoint(3, 9), DrawGeometry.End(DrawTool.Pen, new DrawPoint(0, 0), new DrawPoint(3, 9), shift: true));

    [Fact]
    public void Box_IsTheSameWhicheverWayTheDragWent()
    {
        Assert.Equal((10.0, 20.0, 30.0, 40.0), DrawGeometry.Box(new DrawPoint(10, 20), new DrawPoint(40, 60)));
        Assert.Equal((10.0, 20.0, 30.0, 40.0), DrawGeometry.Box(new DrawPoint(40, 60), new DrawPoint(10, 20)));
    }

    [Fact]
    public void IsShape_AClickDrawsNothingButAPenDot()
    {
        Assert.False(DrawGeometry.IsShape(DrawTool.Arrow, new DrawPoint(5, 5), new DrawPoint(6, 6)));
        Assert.False(DrawGeometry.IsShape(DrawTool.Rectangle, new DrawPoint(5, 5), new DrawPoint(5, 5)));
        Assert.True(DrawGeometry.IsShape(DrawTool.Circle, new DrawPoint(5, 5), new DrawPoint(15, 5)));
        Assert.True(DrawGeometry.IsShape(DrawTool.Pen, new DrawPoint(5, 5), new DrawPoint(5, 5)));
    }

    [Fact]
    public void Keeps_SkipsPenPointsTooCloseToMatter()
    {
        Assert.False(DrawGeometry.Keeps(new DrawPoint(0, 0), new DrawPoint(1, 0)));
        Assert.True(DrawGeometry.Keeps(new DrawPoint(0, 0), new DrawPoint(2, 0)));
    }

    [Fact]
    public void ArrowHead_PointsBackFromTheTip_AndTheLineStopsInsideIt()
    {
        var (left, right, end) = DrawGeometry.ArrowHead(new DrawPoint(0, 0), new DrawPoint(100, 0), width: 4);

        // A head 14 points long (3.5 × the width) at 26° either side of the line.
        Assert.Equal(100 - 14 * Math.Cos(26 * Math.PI / 180), left.X, 6);
        Assert.Equal(-right.Y, left.Y, 6);
        Assert.True(left.Y != 0);
        Assert.Equal(left.X, end.X, 6);
        Assert.Equal(0, end.Y, 6);
    }

    [Fact]
    public void ArrowHead_OnAShortArrow_IsNoLongerThanHalfOfIt()
    {
        var (left, _, _) = DrawGeometry.ArrowHead(new DrawPoint(0, 0), new DrawPoint(10, 0), width: 8);
        Assert.Equal(5, DrawGeometry.Distance(new DrawPoint(10, 0), left), 6);
    }

    // ---------------------------------------------------------------------------------------------
    // The tools as stored
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void ATool_IsReadBackAsItWasWritten()
    {
        var tool = new DrawToolEntry("arrow-2", DrawTool.Arrow, Color.FromArgb("#0A84FF"), 7.5, "F13", DrawKeep.UntilCleared, true);
        Assert.Equal(tool, DrawToolEntry.Parse(tool.Format()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("arrow|Arrow|#FF0000|5|F13|1")]
    [InlineData("arrow|Lasso|#FF0000|5|F13|UntilReleased|1")]
    [InlineData("|Arrow|#FF0000|5||UntilReleased|1")]
    public void AToolThatCantBeRead_IsLeftOut(string text) => Assert.Null(DrawToolEntry.Parse(text));

    [Fact]
    public void TheFirstTools_AreDrawCircleArrowAndRectangle_AllOff()
    {
        var settings = new DrawSettings();
        settings.Bind(new MemorySettings());

        Assert.Equal([DrawTool.Pen, DrawTool.Circle, DrawTool.Arrow, DrawTool.Rectangle], settings.Tools.Select(t => t.Type));
        Assert.All(settings.Tools, t => Assert.False(t.On));
        Assert.All(settings.Tools, t => Assert.True(t.IsDefault));
        Assert.False(settings.DrawClearOn);
    }

    [Fact]
    public void TheFirstTools_AreAlwaysThere_WhateverWasStored()
    {
        var settings = new DrawSettings();
        settings.Bind(new MemorySettings());
        var blue = new DrawToolEntry("arrow-2", DrawTool.Arrow, Colors.Blue, 5, "", DrawKeep.UntilReleased, true);
        settings.DrawTools = ["Draw.Pen", "nonsense", blue.Format()];

        Assert.Equal(["pen", "circle", "arrow", "rectangle", "arrow-2"], settings.Tools.Select(t => t.Id));
    }

    // ---------------------------------------------------------------------------------------------
    // The service
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task EveryTool_AndClear_AreOffUntilTurnedOn()
    {
        var (service, drawing, keys, _) = await Make(allOn: false);
        service.SetKey("Draw.arrow", "F13");
        service.SetKey(DrawService.ClearOwner, "F15");

        Assert.Empty(service.ToolsOn);
        Assert.False(service.ClearOn);
        Assert.Empty(keys.Watched);
        service.Start("pen");
        Assert.Null(service.Active);
        Assert.False(drawing.Drawing);
    }

    [Fact]
    public async Task ATurnedOnTool_StaysOnAcrossARestart()
    {
        var stored = new MemorySettings();
        var (service, _, _, _) = await Make(allOn: false, stored: stored);
        service.Update("rectangle", t => t with { On = true });
        service.SetClearOn(true);

        var (again, _, _, _) = await Make(allOn: false, stored: stored);

        Assert.Equal(["rectangle"], again.ToolsOn.Select(t => t.Id));
        Assert.True(again.ClearOn);
    }

    [Fact]
    public async Task AToolsKey_DrawsWhileHeld_InItsOwnColour_AndWhatItDrewGoesWhenLetGo()
    {
        var (service, drawing, keys, _) = await Make();
        service.Update("arrow", t => t with { Colour = Color.FromArgb("#0A84FF"), Width = 9 });
        service.SetKey("Draw.arrow", "F13");

        keys.Raise("Draw.arrow", GlobalKeyEvent.Down);
        Assert.Equal("arrow", service.Active);
        Assert.Equal(DrawTool.Arrow, drawing.Tool);
        Assert.Equal(Color.FromArgb("#0A84FF").ToArgbHex(), drawing.Style!.Colour.ToArgbHex());
        Assert.Equal(9, drawing.Style.Width);
        drawing.FinishShape();
        Assert.True(service.HasDrawing);

        keys.Raise("Draw.arrow", GlobalKeyEvent.Up);
        Assert.Null(service.Active);
        Assert.False(drawing.Drawing);
        Assert.True(drawing.Discarded);
        Assert.False(service.HasDrawing);
    }

    [Fact]
    public async Task TwoArrows_EachHaveTheirOwnColourAndKey()
    {
        var (service, drawing, keys, _) = await Make();
        var blue = service.Add(DrawTool.Arrow);
        service.SetKey("Draw.arrow", "F13");
        service.SetKey(DrawService.KeyOwner(blue.Id), "F14");

        Assert.Equal("arrow-2", blue.Id);
        Assert.NotEqual(service.Find("arrow")!.Colour.ToArgbHex(), blue.Colour.ToArgbHex());
        Assert.Equal("F14", keys.WatchedAs(DrawService.KeyOwner(blue.Id)));
        Assert.Equal("Arrow 2", service.NameOf(blue, k => k.ToString()));
        Assert.Equal("Arrow", service.NameOf(service.Find("arrow")!, k => k.ToString()));

        keys.Raise(DrawService.KeyOwner(blue.Id), GlobalKeyEvent.Down);
        Assert.Equal(blue.Id, service.Active);
        Assert.Equal(blue.Colour.ToArgbHex(), drawing.Style!.Colour.ToArgbHex());
    }

    [Fact]
    public async Task UntilCleared_KeepsWhatsDrawn_UntilTheClearKey()
    {
        var (service, drawing, keys, _) = await Make();
        service.Update("circle", t => t with { Keep = DrawKeep.UntilCleared });
        service.SetKey("Draw.circle", "F14");
        service.SetKey(DrawService.ClearOwner, "F15");

        keys.Raise("Draw.circle", GlobalKeyEvent.Down);
        drawing.FinishShape();
        keys.Raise("Draw.circle", GlobalKeyEvent.Up);
        Assert.False(drawing.Drawing);
        Assert.False(drawing.Discarded);
        Assert.True(service.HasDrawing);

        keys.Raise(DrawService.ClearOwner, GlobalKeyEvent.Down);
        Assert.Equal(1, drawing.Clears);
        Assert.False(service.HasDrawing);
    }

    [Fact]
    public async Task AToolKeptUntilCleared_StaysWhenAToolKeptUntilReleasedIsLetGo()
    {
        var (service, drawing, keys, _) = await Make();
        service.Update("arrow", t => t with { Keep = DrawKeep.UntilCleared });
        service.SetKey("Draw.arrow", "F13");
        service.SetKey("Draw.circle", "F14");

        keys.Raise("Draw.arrow", GlobalKeyEvent.Down);
        drawing.FinishShape();
        keys.Raise("Draw.arrow", GlobalKeyEvent.Up);
        keys.Raise("Draw.circle", GlobalKeyEvent.Down);
        drawing.FinishShape();
        keys.Raise("Draw.circle", GlobalKeyEvent.Up);

        // Only what the circle drew goes; the arrow's stays.
        Assert.True(drawing.Discarded);
        Assert.Equal(0, drawing.Clears);
        Assert.True(service.HasDrawing);
    }

    [Fact]
    public async Task SwitchingTools_EndsTheFirst_AsItSays()
    {
        var (service, drawing, _, _) = await Make();
        service.Start("rectangle");
        drawing.FinishShape();

        service.Start("pen");

        Assert.Equal("pen", service.Active);
        Assert.True(drawing.Discarded);
        Assert.Equal(DrawTool.Pen, drawing.Tool);
        Assert.True(drawing.Drawing);
    }

    [Fact]
    public async Task TheNotchsButton_DrawsUntilARightClick_OrTheButtonAgain()
    {
        var (service, drawing, _, _) = await Make();
        service.Update("pen", t => t with { Keep = DrawKeep.UntilCleared });

        service.Toggle("pen");
        Assert.Equal("pen", service.Active);
        Assert.False(service.IsHeld);
        drawing.FinishShape();
        drawing.RightClick();
        Assert.Null(service.Active);
        Assert.True(service.HasDrawing);

        service.Toggle("circle");
        service.Toggle("circle");
        Assert.Null(service.Active);
    }

    [Fact]
    public async Task LettingGoAKey_DoesntStopDrawingStartedFromTheNotch()
    {
        var (service, _, keys, _) = await Make();
        service.SetKey("Draw.pen", "F13");

        service.Start("pen");
        keys.Raise("Draw.pen", GlobalKeyEvent.Up);

        Assert.Equal("pen", service.Active);
    }

    [Fact]
    public async Task Esc_StopsDrawing_ThenClears_HeardOnceHoweverManyKeysAreWatched()
    {
        var clock = new Clock();
        var (service, drawing, keys, _) = await Make(clock);
        service.Update("arrow", t => t with { Keep = DrawKeep.UntilCleared });
        service.SetKey("Draw.arrow", "F13");
        service.SetKey(DrawService.ClearOwner, "F14");
        service.Start("arrow");
        drawing.FinishShape();

        keys.Escape();
        Assert.Null(service.Active);
        Assert.Equal(0, drawing.Clears);
        Assert.True(service.HasDrawing);

        clock.Now += TimeSpan.FromSeconds(1);
        keys.Escape();
        Assert.Equal(1, drawing.Clears);
        Assert.False(service.HasDrawing);
    }

    [Fact]
    public async Task Esc_HeardByTheOverlayAndTheKeys_OnlyStops()
    {
        var clock = new Clock();
        var (service, drawing, keys, _) = await Make(clock);
        service.Update("arrow", t => t with { Keep = DrawKeep.UntilCleared });
        service.SetKey("Draw.arrow", "F13");
        service.Start("arrow");
        drawing.FinishShape();

        // The overlay's Esc, then the same press from the keys a moment later.
        drawing.RightClick();
        clock.Now += TimeSpan.FromMilliseconds(50);
        keys.Escape();

        Assert.Equal(0, drawing.Clears);
        Assert.True(service.HasDrawing);
    }

    [Fact]
    public async Task ANewColour_IsWhatTheToolDrawingDrawsNext()
    {
        var (service, drawing, _, _) = await Make();
        service.Start("circle");

        service.Update("circle", t => t with { Colour = Color.FromArgb("#30D158"), Width = 3 });

        Assert.Equal(Color.FromArgb("#30D158").ToArgbHex(), drawing.Style!.Colour.ToArgbHex());
        Assert.Equal(3, drawing.Style.Width);
    }

    [Fact]
    public async Task TurningAToolOff_StopsIt_AndLetsGoItsKey_KeepingItForLater()
    {
        var (service, drawing, keys, _) = await Make();
        service.SetKey("Draw.circle", "F14");
        service.Start("circle");

        service.Update("circle", t => t with { On = false });

        Assert.Null(service.Active);
        Assert.False(drawing.Drawing);
        Assert.False(keys.Watches("Draw.circle"));
        Assert.Equal("F14", service.KeyFor("Draw.circle"));
        service.Update("circle", t => t with { On = true });
        Assert.Equal("F14", keys.WatchedAs("Draw.circle"));
    }

    [Fact]
    public async Task AnAddedTool_CanBeRemoved_AndItsKeyGoes_ButTheFirstFourCant()
    {
        var (service, _, keys, _) = await Make();
        var second = service.Add(DrawTool.Rectangle);
        service.SetKey(DrawService.KeyOwner(second.Id), "F13");

        service.Remove(second.Id);
        service.Remove("rectangle");

        Assert.Null(service.Find(second.Id));
        Assert.NotNull(service.Find("rectangle"));
        Assert.False(keys.Watches(DrawService.KeyOwner(second.Id)));
    }

    [Fact]
    public async Task TheClearKey_DoesNothingWhileClearIsOff()
    {
        var (service, drawing, keys, _) = await Make();
        service.SetKey(DrawService.ClearOwner, "F15");
        service.SetClearOn(false);

        keys.Raise(DrawService.ClearOwner, GlobalKeyEvent.Down);

        Assert.False(keys.Watches(DrawService.ClearOwner));
        Assert.Equal(0, drawing.Clears);
    }

    [Fact]
    public async Task TakenFrom_IsDrawsOtherKeys_ClearsToo_AndOtherFeaturesKeys()
    {
        var (service, _, keys, _) = await Make();
        service.SetKey("Draw.pen", "F13");
        service.SetKey(DrawService.ClearOwner, "F15");
        keys.Watch("Dictation", "RightOption");

        var taken = service.TakenFrom("Draw.arrow");
        Assert.Contains("F13", taken);
        Assert.Contains("F15", taken);
        Assert.Contains("RightOption", taken);
        Assert.DoesNotContain("F13", service.TakenFrom("Draw.pen"));
    }

    [Fact]
    public async Task Stopping_LetsGoWhatsDrawn_AndTheKeysAreLeftToNotchosPresses()
    {
        var (service, drawing, keys, _) = await Make();
        service.SetKey("Draw.arrow", "F13");
        service.Start("arrow");

        await service.StopAsync(CancellationToken.None);

        // The key is a binding: Notcho's presses let it go as they stop, not Draw.
        Assert.True(keys.Watches("Draw.arrow"));
        Assert.False(drawing.Drawing);
        Assert.Equal(1, drawing.Clears);
    }

    [Fact]
    public void WithoutAnOverlay_ThereIsNothingToDraw()
    {
        var settings = new DrawSettings();
        settings.Bind(new MemorySettings());
        var service = new DrawService([], [], [], settings, new Inline(), NullLogger<DrawService>.Instance);

        service.Start("arrow");

        Assert.False(service.IsSupported);
        Assert.Null(service.Active);
    }

    // ---------------------------------------------------------------------------------------------
    // The pointer tools, and showing keys and clicks: the arithmetic
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void OnlyTheSpotlightMagnifierAndLaser_FollowThePointer()
    {
        Assert.All([DrawTool.Spotlight, DrawTool.Magnifier, DrawTool.Laser], t => Assert.True(t.FollowsPointer()));
        Assert.All([DrawTool.Pen, DrawTool.Circle, DrawTool.Arrow, DrawTool.Rectangle], t => Assert.False(t.FollowsPointer()));
        Assert.False(DrawTool.Spotlight.HasColour());
        Assert.False(DrawTool.Magnifier.HasColour());
        Assert.True(DrawTool.Laser.HasColour());
    }

    [Fact]
    public void EachKind_KeepsItsSizeToItsOwnRange()
    {
        var red = Colors.Red;
        Assert.Equal(400, new DrawStyle(red, 1000).Clamped(DrawTool.Spotlight).Width);
        Assert.Equal(1.5, new DrawStyle(red, 1).Clamped(DrawTool.Magnifier).Width);
        Assert.Equal(6, new DrawStyle(red, 2).Clamped(DrawTool.Laser).Width);
        Assert.Equal(DrawStyle.MaxWidth, new DrawStyle(red, 100).Clamped(DrawTool.Arrow).Width);
        Assert.Equal(2, PointerTools.Size(DrawTool.Magnifier).Default);
    }

    [Fact]
    public void TheLoupe_ShowsTheSquareAroundThePointer_ThatItsZoomFillsItWith()
    {
        Assert.Equal((445.0, 245.0, 110.0, 110.0), PointerTools.LoupeSource(new DrawPoint(500, 300), 110, 2));
        Assert.Equal((390.0, 190.0, 220.0, 220.0), PointerTools.LoupeSource(new DrawPoint(500, 300), 110, 0.5));
    }

    [Fact]
    public void Dirty_CoversWhereItWasAndWhereItIs()
        => Assert.Equal((0.0, 0.0, 60.0, 30.0), PointerTools.Dirty(new DrawPoint(10, 10), new DrawPoint(50, 20), 6));

    [Fact]
    public void TheLasersTrail_FadesAndIsGoneWithinHalfASecond()
    {
        var start = new DateTimeOffset(2026, 12, 11, 9, 0, 0, TimeSpan.Zero);
        var trail = new LaserTrail();
        trail.Add(new DrawPoint(0, 0), start);
        trail.Add(new DrawPoint(10, 0), start.AddMilliseconds(200));

        var later = trail.Visible(start.AddMilliseconds(600));

        var (point, fade) = Assert.Single(later);
        Assert.Equal(new DrawPoint(10, 0), point);
        Assert.Equal(0.2, fade, 6);
        Assert.Empty(trail.Visible(start.AddMilliseconds(700)));
        Assert.True(trail.IsEmpty);
    }

    [Fact]
    public void ThePointerStandingStill_KeepsOnePointFresh()
    {
        var start = new DateTimeOffset(2026, 12, 11, 9, 0, 0, TimeSpan.Zero);
        var trail = new LaserTrail();
        trail.Add(new DrawPoint(5, 5), start);
        trail.Add(new DrawPoint(5.2, 5), start.AddMilliseconds(400));

        var (_, fade) = Assert.Single(trail.Visible(start.AddMilliseconds(450)));
        Assert.Equal(0.9, fade, 6);
    }

    [Fact]
    public void AClicksRing_GrowsAndFades_ThenIsGone()
    {
        var first = InputEcho.Ripple(TimeSpan.Zero)!.Value;
        var middle = InputEcho.Ripple(InputEcho.RippleLife / 2)!.Value;

        Assert.Equal(1, first.Alpha);
        Assert.True(middle.Radius > first.Radius);
        Assert.Equal(0.5, middle.Alpha, 6);
        Assert.Null(InputEcho.Ripple(InputEcho.RippleLife));
    }

    [Fact]
    public void ThePill_StaysWhole_ThenFades()
    {
        Assert.Equal(1, InputEcho.PillAlpha(TimeSpan.Zero));
        Assert.Equal(1, InputEcho.PillAlpha(InputEcho.PillLife - InputEcho.PillFade));
        // A third of the fade left, a third of the pill left.
        Assert.Equal(1 / 3.0, InputEcho.PillAlpha(InputEcho.PillLife - InputEcho.PillFade / 3), 6);
        Assert.Equal(0, InputEcho.PillAlpha(InputEcho.PillLife));
    }

    [Theory]
    [InlineData(KeyStrokeModifiers.None, "a", false)]
    [InlineData(KeyStrokeModifiers.Shift, "A", false)]
    [InlineData(KeyStrokeModifiers.None, "Space", false)]
    [InlineData(KeyStrokeModifiers.None, "Delete", false)]
    [InlineData(KeyStrokeModifiers.Shift, "Tab", false)]
    [InlineData(KeyStrokeModifiers.Command, "4", true)]
    [InlineData(KeyStrokeModifiers.Control, "c", true)]
    [InlineData(KeyStrokeModifiers.Option, "Space", true)]
    [InlineData(KeyStrokeModifiers.None, "Return", true)]
    [InlineData(KeyStrokeModifiers.None, "Escape", true)]
    [InlineData(KeyStrokeModifiers.None, "Left", true)]
    [InlineData(KeyStrokeModifiers.None, "F5", true)]
    public void OnlyShortcutsAndKeysThatTypeNothing_AreShown_NeverTyping(KeyStrokeModifiers modifiers, string key, bool shown)
        => Assert.Equal(shown, KeyStrokes.IsWorthShowing(new KeyStroke(modifiers, key)));

    [Theory]
    [InlineData(KeyStrokeModifiers.Shift | KeyStrokeModifiers.Command, "4", true, "⇧ ⌘ 4")]
    [InlineData(KeyStrokeModifiers.Shift | KeyStrokeModifiers.Command, "4", false, "Shift + Win + 4")]
    [InlineData(KeyStrokeModifiers.Command | KeyStrokeModifiers.Option | KeyStrokeModifiers.Control, "Escape", true, "⌃ ⌥ ⌘ ⎋")]
    [InlineData(KeyStrokeModifiers.Control, "c", false, "Ctrl + C")]
    [InlineData(KeyStrokeModifiers.None, "PageDown", false, "Page Down")]
    [InlineData(KeyStrokeModifiers.None, "f5", true, "F5")]
    [InlineData(KeyStrokeModifiers.Command, "Return", true, "⌘ ↩")]
    public void AKey_IsShownAsThePlatformWritesIt(KeyStrokeModifiers modifiers, string key, bool mac, string expected)
        => Assert.Equal(expected, KeyStrokes.Label(new KeyStroke(modifiers, key), mac));

    [Fact]
    public void TheSameShortcutAgain_IsCounted_UntilThePillHasGone()
    {
        var start = new DateTimeOffset(2026, 12, 11, 9, 0, 0, TimeSpan.Zero);
        var pill = new KeyPill();

        Assert.Equal("⌘ Z", pill.Press("⌘ Z", start));
        Assert.Equal("⌘ Z ×2", pill.Press("⌘ Z", start.AddMilliseconds(300)));
        Assert.Equal("⌘ Z ×3", pill.Press("⌘ Z", start.AddMilliseconds(600)));
        Assert.Equal("⇧ ⌘ Z", pill.Press("⇧ ⌘ Z", start.AddMilliseconds(700)));
        Assert.Equal("⇧ ⌘ Z", pill.Press("⇧ ⌘ Z", start.AddSeconds(5)));
    }

    // ---------------------------------------------------------------------------------------------
    // The pointer tools, and showing keys and clicks: the service
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task APointerTool_IsAdded_NotThereToStartWith_NumberedFromOne_AtItsOwnSize()
    {
        var (service, _, _, _) = await Make();

        Assert.DoesNotContain(service.Tools, t => t.FollowsPointer);
        var laser = service.Add(DrawTool.Laser);
        var second = service.Add(DrawTool.Laser);
        var spotlight = service.Add(DrawTool.Spotlight);

        Assert.Equal("laser-1", laser.Id);
        Assert.Equal("laser-2", second.Id);
        Assert.Equal("spotlight-1", spotlight.Id);
        Assert.Equal(PointerTools.Size(DrawTool.Laser).Default, laser.Width);
        Assert.Equal(PointerTools.Size(DrawTool.Spotlight).Default, spotlight.Width);
        Assert.Equal(DrawKeep.UntilReleased, laser.Keep);
        Assert.Equal("Laser", service.NameOf(laser, k => k.ToString()));
        Assert.Equal("Laser 2", service.NameOf(second, k => k.ToString()));
        Assert.Equal(laser, DrawToolEntry.Parse(laser.Format()));
    }

    [Fact]
    public async Task APointerToolsKey_ShowsItWhileHeld_AndNothingStays()
    {
        var (service, drawing, keys, _) = await Make();
        var laser = service.Add(DrawTool.Laser);
        service.SetKey(DrawService.KeyOwner(laser.Id), "F13");

        keys.Raise(DrawService.KeyOwner(laser.Id), GlobalKeyEvent.Down);
        Assert.Equal(laser.Id, service.Active);
        Assert.Equal(DrawTool.Laser, drawing.Tool);
        Assert.Equal(laser.Width, drawing.Style!.Width);

        keys.Raise(DrawService.KeyOwner(laser.Id), GlobalKeyEvent.Up);
        Assert.Null(service.Active);
        Assert.False(drawing.Drawing);
        Assert.False(service.HasDrawing);
    }

    [Fact]
    public async Task TheRuler_IsAdded_NumberedFromOne_AndItsKeyShowsItWhileHeld_KeepingNothing()
    {
        var (service, drawing, keys, settings) = await Make();
        Assert.DoesNotContain(service.Tools, t => t.Type == DrawTool.Ruler);
        var ruler = service.Add(DrawTool.Ruler);
        Assert.Equal("ruler-1", ruler.Id);
        Assert.Equal(PointerTools.Size(DrawTool.Ruler).Default, ruler.Width);
        Assert.Equal(DrawKeep.UntilReleased, ruler.Keep);
        Assert.True(ruler.LeavesNothing);
        Assert.Equal(ruler, DrawToolEntry.Parse(ruler.Format()));
        Assert.Contains(DrawTool.Ruler, DrawService.Kinds);

        var owner = DrawService.KeyOwner(ruler.Id);
        Assert.Equal("Draw.ruler-1", owner);
        service.SetKey(owner, "F13");
        keys.Raise(owner, GlobalKeyEvent.Down);
        Assert.Equal(ruler.Id, service.Active);
        Assert.Equal(DrawTool.Ruler, drawing.Tool);

        keys.Raise(owner, GlobalKeyEvent.Up);
        Assert.Null(service.Active);
        Assert.False(drawing.Drawing);
        Assert.True(drawing.Discarded);
        Assert.False(service.HasDrawing);
    }

    [Fact]
    public async Task AToggledRuler_StaysAfterItsKeyIsLetGo_UntilPressedAgain()
    {
        var clock = new Clock();
        var (service, drawing, keys, _) = await Make(time: clock);
        var ruler = service.Add(DrawTool.Ruler);
        var owner = DrawService.KeyOwner(ruler.Id);
        service.SetKey(owner, "F14");
        service.Update(ruler.Id, t => t with { Toggles = true });

        keys.Raise(owner, GlobalKeyEvent.Down);
        clock.Now += TimeSpan.FromSeconds(1);
        keys.Raise(owner, GlobalKeyEvent.Up);
        Assert.Equal(ruler.Id, service.Active);

        keys.Raise(owner, GlobalKeyEvent.Down);
        clock.Now += TimeSpan.FromSeconds(1);
        keys.Raise(owner, GlobalKeyEvent.Up);
        Assert.Null(service.Active);
        Assert.False(drawing.Drawing);
        Assert.False(service.IsPinned);
    }

    [Fact]
    public async Task TheMagnifier_DoesntStart_UntilTheScreenCanBeSeen()
    {
        var capture = new FakeCapture(CapturePermission.NotDetermined);
        var (service, drawing, _, _) = await Make(capture: capture);
        var magnifier = service.Add(DrawTool.Magnifier);

        service.Start(magnifier.Id);
        Assert.Null(service.Active);
        Assert.False(drawing.Drawing);
        Assert.True(service.MagnifierNeedsAccess);

        await service.RequestMagnifierAccessAsync();
        Assert.Equal(1, capture.Requests);

        capture.Permission = CapturePermission.Granted;
        service.Start(magnifier.Id);
        Assert.Equal(magnifier.Id, service.Active);
        Assert.Equal(DrawTool.Magnifier, drawing.Tool);
        Assert.False(service.MagnifierNeedsAccess);
    }

    // ---------------------------------------------------------------------------------------------
    // The magnifier: zoom and lens as scrolled, toggled keys and pinning
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void AToolStoredBeforeTogglesAndLenses_IsHeld_AtTheFirstLens_AndOneWithoutThemIsWrittenAsBefore()
    {
        var old = DrawToolEntry.Parse("magnifier-1|Magnifier|#FF0A84FF|2.5|F13|UntilReleased|1")!;
        Assert.False(old.Toggles);
        Assert.Equal(PointerTools.LoupeRadius, old.Lens);
        // Written back as it was, so a Notcho from before them still reads it.
        Assert.Equal(7, old.Format().Split('|').Length);

        var sized = old with { Toggles = true, Lens = 180 };
        Assert.Equal(9, sized.Format().Split('|').Length);
        Assert.Equal(sized, DrawToolEntry.Parse(sized.Format()));
        Assert.Equal(180, sized.Style.Lens);
        Assert.Null(DrawToolEntry.Parse("magnifier-1|Magnifier|#FF0A84FF|2.5|F13|UntilReleased|1|1"));
        Assert.Null(DrawToolEntry.Parse("magnifier-1|Magnifier|#FF0A84FF|2.5|F13|UntilReleased|1|1|big"));
    }

    [Fact]
    public void Scrolling_ZoomsByTheSameShareEachNotch_WithinItsLimits()
    {
        var size = PointerTools.Size(DrawTool.Magnifier);
        var (zoom, lens) = PointerTools.Scrolled(2, 110, 1, resize: false);
        Assert.Equal(2.24, zoom, 6);
        Assert.Equal(110, lens);
        Assert.Equal(2, PointerTools.Scrolled(zoom, lens, -1, resize: false).Zoom, 2);
        Assert.Equal(size.Max, PointerTools.Scrolled(5.9, 110, 20, resize: false).Zoom);
        Assert.Equal(size.Min, PointerTools.Scrolled(1.6, 110, -20, resize: false).Zoom);
        // Nothing to scroll by changes nothing.
        Assert.Equal((2.0, 110.0), PointerTools.Scrolled(2, 110, Double.NaN, resize: false));
    }

    [Fact]
    public void ScrollingWithTheModifier_SizesTheLens_WithinItsLimits_LeavingTheZoom()
    {
        Assert.Equal((2.0, 130.0), PointerTools.Scrolled(2, 110, 2, resize: true));
        Assert.Equal((2.0, 100.0), PointerTools.Scrolled(2, 110, -1, resize: true));
        Assert.Equal(PointerTools.Lens.Max, PointerTools.Scrolled(2, 250, 5, resize: true).Lens);
        Assert.Equal(PointerTools.Lens.Min, PointerTools.Scrolled(2, 70, -5, resize: true).Lens);
        Assert.Equal(PointerTools.Lens.Max, new DrawStyle(Colors.Red, 2) { Lens = 900 }.Clamped(DrawTool.Magnifier).Lens);
    }

    [Fact]
    public void TheReadout_SaysTheZoom_ThenFades()
    {
        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        Assert.Equal("2.5×", PointerTools.ZoomLabel(2.5, invariant));
        Assert.Equal("2×", PointerTools.ZoomLabel(2.01, invariant));
        Assert.Equal("2,2×", PointerTools.ZoomLabel(2.24, System.Globalization.CultureInfo.GetCultureInfo("fr-FR")));
        Assert.Equal(1, PointerTools.ReadoutAlpha(TimeSpan.Zero));
        Assert.Equal(0.5, PointerTools.ReadoutAlpha(PointerTools.ReadoutLife - PointerTools.ReadoutFade / 2), 6);
        Assert.Equal(0, PointerTools.ReadoutAlpha(PointerTools.ReadoutLife));
        Assert.Equal(0, PointerTools.ReadoutAlpha(TimeSpan.FromDays(-1)));
    }

    [Fact]
    public void TheLoupesPicture_IsKeptToWholePixels_AndLandsWhereItsPixelsBelong()
    {
        // At 2× zoom on a Retina display, a pointer between pixels reads from the pixel before it.
        var source = PointerTools.LoupeSource(new DrawPoint(500.3, 300.3), 110, 2, 2);
        Assert.Equal((445.0, 245.0, 110.5, 110.5), source);
        var frame = PointerTools.LoupeImage(source, new DrawPoint(500.3, 300.3), new DrawPoint(200, 100), 2);
        Assert.Equal(200 - 110.6, frame.X, 6);
        Assert.Equal(100 - 110.6, frame.Y, 6);
        Assert.Equal(221, frame.Width, 6);
        // Already on whole pixels, it's the square around the pointer filling the loupe.
        Assert.Equal((90.0, -10.0, 220.0, 220.0), PointerTools.LoupeImage(PointerTools.LoupeSource(new DrawPoint(500, 300), 110, 2), new DrawPoint(500, 300), new DrawPoint(200, 100), 2));
    }

    [Fact]
    public void OnlyTheMagnifier_Pins()
    {
        Assert.True(DrawTool.Magnifier.Pins());
        Assert.All([DrawTool.Spotlight, DrawTool.Laser, DrawTool.Pen, DrawTool.Arrow], t => Assert.False(t.Pins()));
    }

    [Fact]
    public async Task TheMagnifiersKey_TappedPinsIt_EscPutsItAway()
    {
        var clock = new Clock();
        var (service, drawing, keys, _) = await Make(time: clock);
        var magnifier = service.Add(DrawTool.Magnifier);
        var owner = DrawService.KeyOwner(magnifier.Id);
        service.SetKey(owner, "F13");

        keys.Raise(owner, GlobalKeyEvent.Down);
        clock.Now += TimeSpan.FromMilliseconds(120);
        keys.Raise(owner, GlobalKeyEvent.Up);
        Assert.Equal(magnifier.Id, service.Active);
        Assert.True(service.IsPinned);
        Assert.True(drawing.Pinned);

        clock.Now += TimeSpan.FromSeconds(3);
        keys.Escape();
        Assert.Null(service.Active);
        Assert.False(service.IsPinned);
        Assert.False(drawing.Drawing);
    }

    [Fact]
    public async Task AToggledPointerTool_StaysAfterItsKeyIsLetGo_UntilPressedAgain()
    {
        var clock = new Clock();
        var (service, drawing, keys, _) = await Make(time: clock);
        var spotlight = service.Add(DrawTool.Spotlight);
        var owner = DrawService.KeyOwner(spotlight.Id);
        service.SetKey(owner, "F14");
        service.Update(spotlight.Id, t => t with { Toggles = true });

        keys.Raise(owner, GlobalKeyEvent.Down);
        clock.Now += TimeSpan.FromSeconds(1);
        keys.Raise(owner, GlobalKeyEvent.Up);
        Assert.Equal(spotlight.Id, service.Active);
        Assert.False(service.IsHeld);

        clock.Now += TimeSpan.FromSeconds(4);
        keys.Raise(owner, GlobalKeyEvent.Down);
        clock.Now += TimeSpan.FromSeconds(1);
        keys.Raise(owner, GlobalKeyEvent.Up);
        // A long press of a spotlight still hides it: only the magnifier pins.
        Assert.Null(service.Active);
        Assert.False(drawing.Drawing);
        Assert.False(service.IsPinned);
    }

    [Fact]
    public async Task TheZoomAndLensScrolledTo_AreKeptOnTheTool_OnceItStops_AndStartTheNextTime()
    {
        var (service, drawing, _, settings) = await Make();
        var magnifier = service.Add(DrawTool.Magnifier);

        service.Start(magnifier.Id);
        drawing.Scroll(3.5, 160);
        // Not written at every notch of the wheel: only once it stops.
        Assert.Equal(magnifier.Width, service.Find(magnifier.Id)!.Width);

        service.Stop();
        var kept = service.Find(magnifier.Id)!;
        Assert.Equal(3.5, kept.Width);
        Assert.Equal(160, kept.Lens);
        Assert.Contains(settings.DrawTools, t => t.StartsWith(magnifier.Id + "|", StringComparison.Ordinal) && t.EndsWith("|0|160", StringComparison.Ordinal));

        service.Start(magnifier.Id);
        Assert.Equal(3.5, drawing.Style!.Width);
        Assert.Equal(160, drawing.Style.Lens);
    }

    [Fact]
    public async Task AChangeInSettings_WhileTheMagnifierShows_KeepsTheZoomScrolledTo()
    {
        var (service, drawing, _, _) = await Make();
        var magnifier = service.Add(DrawTool.Magnifier);
        service.Start(magnifier.Id);
        drawing.Scroll(4, 200);

        service.SetKey(DrawService.KeyOwner(magnifier.Id), "F15");

        Assert.Equal(4, drawing.Style!.Width);
        Assert.Equal(200, drawing.Style.Lens);
    }

    [Fact]
    public async Task Locate_IsAdded_NumberedFromOne_AndPlaysAtEachPress_NeverTheToolDrawing()
    {
        var (service, drawing, keys, _) = await Make();
        Assert.Contains(DrawTool.Locate, DrawService.Kinds);
        var locate = service.Add(DrawTool.Locate);
        Assert.Equal("locate-1", locate.Id);
        Assert.Equal(PointerTools.Size(DrawTool.Locate).Default, locate.Width);
        Assert.True(locate.LeavesNothing);
        Assert.False(locate.FollowsPointer);
        Assert.Equal(locate, DrawToolEntry.Parse(locate.Format()));

        var owner = DrawService.KeyOwner(locate.Id);
        service.SetKey(owner, "F13");
        keys.Raise(owner, GlobalKeyEvent.Down);
        Assert.Empty(drawing.Located);
        keys.Raise(owner, GlobalKeyEvent.Up);
        Assert.Single(drawing.Located);
        Assert.Equal(locate.Width, drawing.Located[0].Width);
        Assert.Null(service.Active);
        Assert.False(drawing.Drawing);

        // A tap plays it again; its key used in a shortcut doesn't.
        keys.Raise(owner, GlobalKeyEvent.Down);
        keys.Raise(owner, GlobalKeyEvent.OtherKey);
        keys.Raise(owner, GlobalKeyEvent.Up);
        Assert.Single(drawing.Located);
        keys.Raise(owner, GlobalKeyEvent.Down);
        keys.Raise(owner, GlobalKeyEvent.Up);
        Assert.Equal(2, drawing.Located.Count);

        // From the notch too, as a toggle never lights it.
        service.Toggle(locate.Id);
        Assert.Equal(3, drawing.Located.Count);
        Assert.Null(service.Active);
    }

    [Fact]
    public async Task Celebrations_AreToolsPlayedByThePlayer_OnATap_WhateverIsDrawing()
    {
        var player = new FakePlayer();
        var (service, drawing, keys, _) = await Make(player: player);
        Assert.Contains(DrawTool.Fireworks, service.KindsHere);
        var fireworks = service.Add(DrawTool.Fireworks);
        Assert.Equal("fireworks-1", fireworks.Id);
        Assert.True(fireworks.LeavesNothing);
        Assert.False(DrawTool.Fireworks.HasColour());
        Assert.False(DrawTool.Fireworks.HasSize());

        service.Start("pen");
        var owner = DrawService.KeyOwner(fireworks.Id);
        service.SetKey(owner, "F15");
        keys.Raise(owner, GlobalKeyEvent.Down);
        keys.Raise(owner, GlobalKeyEvent.Up);
        Assert.Equal([DecorCelebrationKind.Fireworks], player.Played);
        Assert.Equal("pen", service.Active);
        Assert.True(drawing.Drawing);

        service.Toggle(fireworks.Id);
        Assert.Equal(2, player.Played.Count);
        Assert.Contains(service.ToolsOn, t => t.Id == fireworks.Id);
    }

    [Fact]
    public async Task Celebrations_WithNothingToPlayThem_AreNeitherOfferedNorShown()
    {
        var (service, _, _, settings) = await Make(player: new FakePlayer(canPlay: false));
        Assert.DoesNotContain(DrawTool.Confetti, service.KindsHere);
        Assert.Contains(DrawTool.Locate, service.KindsHere);
        // One synced from a computer that can play them stays in the list, but isn't on this one's tab.
        settings.Tools = [.. settings.Tools, new DrawToolEntry("confetti-1", DrawTool.Confetti, DrawStyle.Default.Colour, 5, "", DrawKeep.UntilReleased, true)];
        Assert.Contains(service.Tools, t => t.Id == "confetti-1");
        Assert.DoesNotContain(service.ToolsOn, t => t.Id == "confetti-1");
    }

    [Fact]
    public async Task TheDecorationsCelebrationKeys_BecomeTools_Once()
    {
        var stored = new MemorySettings();
        var player = new FakePlayer(true, (DecorCelebrationKind.Confetti, "F13"), (DecorCelebrationKind.Nachos, "F14"));
        var (service, _, _, settings) = await Make(stored: stored, player: player);
        var confetti = Assert.Single(service.Tools, t => t.Type == DrawTool.Confetti);
        Assert.Equal("F13", service.KeyFor(DrawService.KeyOwner(confetti.Id)));
        Assert.True(confetti.On);
        Assert.Equal("F14", service.KeyFor(DrawService.KeyOwner(Assert.Single(service.Tools, t => t.Type == DrawTool.Nachos).Id)));
        Assert.DoesNotContain(service.Tools, t => t.Type == DrawTool.Fireworks);
        Assert.True(settings.DrawCelebrationsMoved);

        // Removed, it isn't brought back at the next start.
        service.Remove(confetti.Id);
        var (again, _, _, _) = await Make(stored: stored, allOn: false, player: new FakePlayer(true, (DecorCelebrationKind.Confetti, "F13")));
        Assert.DoesNotContain(again.Tools, t => t.Type == DrawTool.Confetti);
    }

    [Fact]
    public async Task Esc_TakesAwayACelebrationPlaying()
    {
        var player = new FakePlayer();
        var (service, _, keys, _) = await Make(player: player);
        service.SetKey("Draw.pen", "F13");
        keys.Escape();
        Assert.Equal(1, player.Stops);
    }

    [Fact]
    public void Steps_AreNumberedInTheOrderDrawn_CountingOnlyBadges()
    {
        var style = DrawStyle.Default;
        DrawShape Shape(DrawTool tool) => new(tool, style, [new DrawPoint(10, 10), new DrawPoint(20, 20)]);
        IReadOnlyList<DrawShape> shapes = [Shape(DrawTool.Steps), Shape(DrawTool.Arrow), Shape(DrawTool.Steps), Shape(DrawTool.Blur), Shape(DrawTool.Steps)];
        Assert.Equal([1, 0, 2, 0, 3], Enumerable.Range(0, shapes.Count).Select(i => DrawMarks.Number(shapes, i)));
        Assert.Equal(0, DrawMarks.Number(shapes, 9));

        // A click is a badge, as it's a dot for the pen and the highlighter; anything else needs a drag.
        var here = new DrawPoint(5, 5);
        Assert.True(DrawGeometry.IsShape(DrawTool.Steps, here, here));
        Assert.True(DrawGeometry.IsShape(DrawTool.Highlighter, here, here));
        Assert.False(DrawGeometry.IsShape(DrawTool.Blur, here, here));
        Assert.True(DrawTool.Highlighter.IsFreehand());
        Assert.False(DrawTool.Steps.IsFreehand());

        Assert.True(DrawMarks.DarkInk(Color.FromArgb("#FFD60A")));
        Assert.False(DrawMarks.DarkInk(Color.FromArgb("#0A84FF")));
    }

    [Fact]
    public void ABlur_IsDrawnInBlocks_AtLeastOneEachWay()
    {
        Assert.Equal((10, 5), DrawMarks.Blocks(140, 70, 14));
        Assert.Equal((11, 5), DrawMarks.Blocks(141, 70, 14));
        Assert.Equal((1, 1), DrawMarks.Blocks(4, 2, 14));
        Assert.Equal((3, 2), DrawMarks.Blocks(-30, -20, 14));
        Assert.True(DrawTool.Blur.SeesScreen());
        Assert.True(DrawTool.Magnifier.SeesScreen());
        Assert.False(DrawTool.Steps.SeesScreen());
    }

    [Fact]
    public async Task TheNewDrawingTools_AreAdded_StepsAndBlurKeptUntilCleared()
    {
        var (service, drawing, _, _) = await Make();
        Assert.All([DrawTool.Highlighter, DrawTool.Steps, DrawTool.Blur], k => Assert.Contains(k, service.KindsHere));
        var highlighter = service.Add(DrawTool.Highlighter);
        var steps = service.Add(DrawTool.Steps);
        var blur = service.Add(DrawTool.Blur);
        Assert.Equal(("highlighter-1", "steps-1", "blur-1"), (highlighter.Id, steps.Id, blur.Id));
        Assert.Equal(DrawKeep.UntilReleased, highlighter.Keep);
        Assert.Equal(DrawKeep.UntilCleared, steps.Keep);
        Assert.Equal(DrawKeep.UntilCleared, blur.Keep);
        Assert.Equal(PointerTools.Size(DrawTool.Highlighter).Default, highlighter.Width);
        Assert.False(blur.LeavesNothing);

        service.Start(steps.Id);
        Assert.Equal(DrawTool.Steps, drawing.Tool);
        Assert.Equal(steps.Id, service.Active);
    }

    [Fact]
    public async Task ABlur_ThatCantSeeTheScreen_DoesntStart()
    {
        var (service, drawing, _, _) = await Make(capture: new FakeCapture(CapturePermission.Denied));
        var blur = service.Add(DrawTool.Blur);
        service.Start(blur.Id);
        Assert.Null(service.Active);
        Assert.False(drawing.Drawing);
        Assert.True(service.MagnifierNeedsAccess);
        Assert.True(service.OnlyBlurNeedsAccess);
        service.Add(DrawTool.Magnifier);
        Assert.False(service.OnlyBlurNeedsAccess);
    }

    [Fact]
    public async Task AnAudiencesReaction_FloatsOnTheDisplayItsAskedFor()
    {
        var (service, drawing, _, _) = await Make();
        var player = new DrawReactions(service);
        Assert.True(player.CanPlay);
        player.Play(AudienceReaction.Clap, "display-2");
        Assert.Equal([(AudienceReaction.Clap.Glyph(), (string?)"display-2")], drawing.Reacted);
        // Nothing starts drawing, and nothing's left to clear.
        Assert.Null(service.Active);
        Assert.False(drawing.Drawing);
    }

    [Fact]
    public void AReaction_RisesFromNearTheBottomRight_SwayingAndFading_ThenIsGone()
    {
        const double width = 1920, height = 1080;
        Assert.Null(ReactionFloat.At(TimeSpan.FromMilliseconds(-1), 0, width, height));
        Assert.Null(ReactionFloat.At(ReactionFloat.Life, 0, width, height));
        var start = ReactionFloat.At(TimeSpan.Zero, 0, width, height)!.Value;
        var middle = ReactionFloat.At(ReactionFloat.Life / 2, 0, width, height)!.Value;
        var late = ReactionFloat.At(ReactionFloat.Life * 0.95, 0, width, height)!.Value;
        Assert.True(start.At.X > width * 0.8 && start.At.Y > height * 0.8);
        Assert.True(middle.At.Y < start.At.Y && late.At.Y < middle.At.Y);
        Assert.True(late.At.Y > 0);
        Assert.Equal(1, middle.Alpha);
        Assert.True(late.Alpha < 0.3);
        Assert.True(start.Size < middle.Size);
        // Others sent at the same moment take other lanes.
        Assert.NotEqual(start.At.X, ReactionFloat.At(TimeSpan.Zero, 1, width, height)!.Value.At.X);
    }

    [Fact]
    public void AReaction_GoesByItsNameOnTheWire_AndNothingElseIsOne()
    {
        foreach (var reaction in AudienceReactions.All)
            Assert.Equal(reaction, AudienceReactions.FromWire(reaction.Wire()));
        Assert.Equal("thumbsup", AudienceReaction.ThumbsUp.Wire());
        Assert.Null(AudienceReactions.FromWire("Heart"));
        Assert.Null(AudienceReactions.FromWire("<b>hi</b>"));
        Assert.Null(AudienceReactions.FromWire(null));
    }

    [Fact]
    public void TheTextToolsWords_AreLines_TrimmedAtTheEnds()
    {
        Assert.Empty(DrawMarks.Lines(null));
        Assert.Empty(DrawMarks.Lines(" \n  \n"));
        Assert.Equal(["Step one"], DrawMarks.Lines("Step one  "));
        Assert.Equal(["Live", "", "now"], DrawMarks.Lines("\nLive\r\n\nnow\n\n"));
    }

    [Fact]
    public async Task TheTextTool_AsksWhatToWrite_ThenStartsWithIt_AndAsksAgainWithTheLastWords()
    {
        var ask = new FakeAsk();
        var (service, drawing, keys, _) = await Make(ask: ask);
        var text = service.Add(DrawTool.Text);
        Assert.Equal(DrawKeep.UntilCleared, text.Keep);
        var owner = DrawService.KeyOwner(text.Id);
        service.SetKey(owner, "F13");

        keys.Raise(owner, GlobalKeyEvent.Down);
        keys.Raise(owner, GlobalKeyEvent.Up);
        var (start, done) = Assert.Single(ask.Asked);
        Assert.Null(start);
        Assert.Null(service.Active);

        done("Hello\nworld");
        Assert.Equal(text.Id, service.Active);
        Assert.Equal(DrawTool.Text, drawing.Tool);
        Assert.Equal("Hello\nworld", drawing.Style!.Text);
        Assert.Equal("Hello\nworld", service.WrittenBy(text.Id));

        // Asked again, with the last words, from the notch's button too.
        service.Stop();
        service.Toggle(text.Id);
        Assert.Equal("Hello\nworld", ask.Asked[^1].Start);
        ask.Asked[^1].Done("Bye");
        Assert.Equal("Bye", drawing.Style!.Text);
    }

    [Fact]
    public async Task TheTextTool_WithNothingToAsk_DoesntStart()
    {
        var (service, drawing, _, _) = await Make();
        var text = service.Add(DrawTool.Text);
        service.Start(text.Id);
        Assert.Null(service.Active);
        Assert.False(drawing.Drawing);
    }

    [Fact]
    public async Task Locate_WhileTheLaserShows_LeavesTheLaserShowing()
    {
        var (service, drawing, _, _) = await Make();
        var laser = service.Add(DrawTool.Laser);
        var locate = service.Add(DrawTool.Locate);
        service.Start(laser.Id);

        service.Start(locate.Id);
        Assert.Single(drawing.Located);
        Assert.Equal(laser.Id, service.Active);
        Assert.True(drawing.Drawing);
        Assert.Equal(DrawTool.Laser, drawing.Tool);
    }

    [Fact]
    public async Task Locate_TurnedOff_DoesNothing()
    {
        var (service, drawing, _, _) = await Make();
        var locate = service.Add(DrawTool.Locate);
        service.Update(locate.Id, t => t with { On = false });
        service.Start(locate.Id);
        Assert.Empty(drawing.Located);
    }

    [Fact]
    public void LocatesRings_CloseInFromItsSize_ThenPop_AndAreGoneOnceItsPlayed()
    {
        const double radius = 160;
        Assert.Empty(PointerLocate.At(TimeSpan.FromMilliseconds(-1), radius));
        Assert.Empty(PointerLocate.At(PointerLocate.Life, radius));

        // At the press the first ring is out at the tool's size, unseen yet; a moment on it shows.
        var start = PointerLocate.At(TimeSpan.Zero, radius);
        Assert.Single(start);
        Assert.Equal(radius, start[0].Radius, 3);
        Assert.Equal(0, start[0].Alpha, 3);
        Assert.Equal(1, PointerLocate.At(TimeSpan.FromMilliseconds(100), radius)[0].Alpha, 3);

        // What's widest only ever closes in, and the first ring lands just round the pointer.
        var first = Enumerable.Range(0, 54).Select(ms => PointerLocate.At(TimeSpan.FromMilliseconds(ms * 10), radius)[0].Radius).ToList();
        Assert.True(first.Zip(first.Skip(1)).All(p => p.Second <= p.First));
        Assert.InRange(PointerLocate.At(PointerLocate.Closing - TimeSpan.FromMilliseconds(1), radius)[^1].Radius, PointerLocate.Landing, PointerLocate.Landing + 2);

        // All three close in at once for a while, the widest first.
        var together = PointerLocate.At(PointerLocate.Stagger * 2 + TimeSpan.FromMilliseconds(20), radius);
        Assert.Equal(PointerLocate.Rings, together.Count);
        Assert.True(together.Zip(together.Skip(1)).All(p => p.First.Radius >= p.Second.Radius));

        // Then one ring pops out from the pointer and fades.
        var pop = PointerLocate.At(PointerLocate.Life - PointerLocate.Pop / 2, radius);
        Assert.Single(pop);
        Assert.InRange(pop[0].Radius, PointerLocate.Landing, 50);
        Assert.InRange(pop[0].Alpha, 0.3, 0.7);

        // Nothing drawn is ever further out than it says to redraw.
        var reach = PointerLocate.Reach(radius);
        var all = Enumerable.Range(0, (int)PointerLocate.Life.TotalMilliseconds).SelectMany(ms => PointerLocate.At(TimeSpan.FromMilliseconds(ms), radius));
        Assert.All(all, r => Assert.True(r.Radius + PointerLocate.Line <= reach));
        Assert.True(DrawTool.Locate.PlaysOnce());
        Assert.True(DrawTool.Locate.HasColour());
    }

    [Fact]
    public async Task Clear_PutsAwayAPointerToolShowing_ButADrawingToolGoesOnDrawing()
    {
        var (service, drawing, keys, _) = await Make();
        var spotlight = service.Add(DrawTool.Spotlight);
        service.Start(spotlight.Id);
        service.Clear();
        Assert.Null(service.Active);
        Assert.False(drawing.Drawing);

        // From the clear key too, with a magnifier held on its own.
        service.SetClearOn(true);
        service.SetKey(DrawService.ClearOwner, "F14");
        var magnifier = service.Add(DrawTool.Magnifier);
        service.Start(magnifier.Id);
        keys.Raise(DrawService.ClearOwner, GlobalKeyEvent.Down);
        Assert.Null(service.Active);
        Assert.False(drawing.Drawing);

        service.Start("pen");
        service.Clear();
        Assert.Equal("pen", service.Active);
        Assert.True(drawing.Drawing);
    }

    [Fact]
    public async Task ARightClick_PutsAwayAPointerToolShowing()
    {
        var (service, drawing, _, _) = await Make();
        var laser = service.Add(DrawTool.Laser);
        service.Start(laser.Id);
        drawing.RightClick();
        Assert.Null(service.Active);
        Assert.False(drawing.Drawing);
    }

    [Fact]
    public async Task OnlyAMagnifierShowing_Pins()
    {
        var (service, drawing, _, _) = await Make();
        var laser = service.Add(DrawTool.Laser);

        service.Pin(true);
        Assert.False(service.IsPinned);
        service.Start(laser.Id);
        service.Pin(true);
        Assert.False(service.IsPinned);
        Assert.False(drawing.Pinned);
    }

    [Fact]
    public async Task ShowingKeys_ShowsShortcutsInThePill_NeverTyping_AndStopsWhenTurnedOff()
    {
        var (service, drawing, keys, _) = await Make(allOn: false);
        var mac = OperatingSystem.IsMacOS();
        keys.Type(KeyStrokeModifiers.Command, "c");
        Assert.Empty(drawing.Pills);

        service.SetShowInput(true);
        Assert.True(drawing.ShowingInput);
        Assert.True(service.IsShowingKeys);
        Assert.Contains(DrawService.InputOwner, keys.All);

        keys.Type(KeyStrokeModifiers.Shift | KeyStrokeModifiers.Command, "4");
        keys.Type(KeyStrokeModifiers.None, "p");
        keys.Type(KeyStrokeModifiers.Shift, "W");
        keys.Type(KeyStrokeModifiers.Shift | KeyStrokeModifiers.Command, "4");
        var label = KeyStrokes.Label(new KeyStroke(KeyStrokeModifiers.Shift | KeyStrokeModifiers.Command, "4"), mac);
        Assert.Equal([label, $"{label} ×2"], drawing.Pills);

        service.SetShowInput(false);
        Assert.False(drawing.ShowingInput);
        Assert.False(service.IsShowingKeys);
        Assert.Empty(keys.All);
    }

    [Fact]
    public async Task ShowingKeys_WithoutAccessibility_StillShowsClicks_AndKeysOnceAllowed()
    {
        var (service, drawing, keys, _) = await Make(allOn: false);
        keys.CanWatchAll = false;

        service.SetShowInput(true);
        Assert.True(drawing.ShowingInput);
        Assert.False(service.IsShowingKeys);

        keys.CanWatchAll = true;
        service.FollowKeys();
        Assert.True(service.IsShowingKeys);
    }

    [Fact]
    public async Task ShowingKeys_StaysOnAcrossARestart_AndStoppingLetsItGo()
    {
        var stored = new MemorySettings();
        var (first, _, _, _) = await Make(allOn: false, stored: stored);
        first.SetShowInput(true);

        var (again, drawing, keys, _) = await Make(allOn: false, stored: stored);
        Assert.True(again.ShowInputOn);
        Assert.True(drawing.ShowingInput);

        await again.StopAsync(CancellationToken.None);
        Assert.False(drawing.ShowingInput);
        Assert.Empty(keys.All);
    }

    // ---------------------------------------------------------------------------------------------
    // draw.tool and draw.clear
    // ---------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(DrawTool.Pen, DeckPressStyle.Held)]
    [InlineData(DrawTool.Blur, DeckPressStyle.Held)]
    [InlineData(DrawTool.Spotlight, DeckPressStyle.HoldOrToggle)]
    [InlineData(DrawTool.Ruler, DeckPressStyle.HoldOrToggle)]
    [InlineData(DrawTool.Magnifier, DeckPressStyle.HoldTapPins)]
    [InlineData(DrawTool.Locate, DeckPressStyle.TapOnUp)]
    [InlineData(DrawTool.Confetti, DeckPressStyle.TapOnUp)]
    [InlineData(DrawTool.Text, DeckPressStyle.TapOnUp)]
    public void EachKind_IsPressedItsOwnWay(DrawTool kind, DeckPressStyle style)
        => Assert.Equal(style, DrawService.PressStyleOf(kind));

    [Fact]
    public async Task TheToolAction_HeldFromAnyTrigger_DrawsWhileHeld_AndATapStartsOrStopsIt()
    {
        var (service, drawing, _, _) = await Make();
        var action = DrawActions.Tool(service, DrawActionWords.None);
        var key = DrawActions.KeyFor("arrow");
        var press = new DeckPress(action, key);

        Assert.True(action.IsHeld);
        Assert.Equal(DeckPressStyle.Held, action.PressStyle(key));
        await press.DownAsync();
        Assert.Equal("arrow", service.Active);
        Assert.True(service.IsHeld);
        Assert.True(action.State(key).IsActive);
        await press.UpAsync();
        Assert.Null(service.Active);

        // A Deck key, which can't be held: on until a right click, Esc or the next press.
        await action.Run(key, CancellationToken.None);
        Assert.Equal("arrow", service.Active);
        Assert.False(service.IsHeld);
        await action.Run(key, CancellationToken.None);
        Assert.Null(service.Active);
        Assert.False(drawing.Drawing);
    }

    [Fact]
    public async Task TheToolAction_OffersTheToolsThatAreOn_ByName()
    {
        var (service, _, _, _) = await Make();
        service.Update("circle", t => t with { On = false });
        var action = DrawActions.Tool(service, DrawActionWords.None with { ToolName = t => t.Type.ToString() });

        var choices = action.Parameters.Single().Choices();
        Assert.Equal(["pen", "arrow", "rectangle"], choices.Select(c => c.Value));
        Assert.Contains(choices, c => c.Value == "arrow" && c.Title == "Arrow");
        Assert.False(action.NeedsPicking);
    }

    [Fact]
    public async Task TheTextTool_Tapped_AsksForItsWordsAgain_EvenWhileItsWriting()
    {
        var ask = new FakeAsk();
        var (service, _, _, _) = await Make(ask: ask);
        var text = service.Add(DrawTool.Text);
        var action = DrawActions.Tool(service, DrawActionWords.None);
        var key = DrawActions.KeyFor(text.Id);

        await action.Run(key, CancellationToken.None);
        ask.Asked[0].Done("Hello");
        Assert.Equal(text.Id, service.Active);

        await action.Run(key, CancellationToken.None);
        Assert.Equal(2, ask.Asked.Count);
        Assert.Equal("Hello", ask.Asked[1].Start);
        Assert.Equal(text.Id, service.Active);
    }

    [Fact]
    public async Task TheClearAction_Clears_AndEscapeStopsFirst()
    {
        var (service, drawing, _, _) = await Make();
        service.Update("circle", t => t with { Keep = DrawKeep.UntilCleared });
        var clear = DrawActions.Clear(service, DrawActionWords.None);
        var tool = DrawActions.Tool(service, DrawActionWords.None);

        service.Start("circle");
        drawing.FinishShape();
        await tool.Escape!(DrawActions.KeyFor("circle"));
        Assert.Null(service.Active);
        Assert.True(service.HasDrawing);

        await clear.Run(DrawActions.ClearKey, CancellationToken.None);
        Assert.False(service.HasDrawing);
    }

    static async Task<(DrawService Service, FakeDrawing Drawing, FakeKeys Keys, DrawSettings Settings)> Make(TimeProvider? time = null, bool allOn = true, MemorySettings? stored = null, FakeCapture? capture = null, FakePlayer? player = null, FakeAsk? ask = null)
    {
        var settings = new DrawSettings();
        settings.Bind(stored ?? new MemorySettings());
        if (allOn)
        {
            settings.Tools = settings.Tools.Select(t => t with { On = true }).ToList();
            settings.DrawClearOn = true;
        }
        var drawing = new FakeDrawing();
        var keys = new FakeKeys();
        IScreenCapture[] captures = capture == null ? [] : [capture];
        ICelebrationPlayer[] players = player == null ? [] : [player];
        // Draw's keys are bindings, watched by Notcho's presses: a real one, over the same store.
        var rig = await PressRig.Make([], stored, [], keys, start: false, time: time ?? TimeProvider.System);
        var service = new DrawService([drawing], [keys], captures, settings, new Inline(), NullLogger<DrawService>.Instance, time, celebrations: players, texts: ask == null ? [] : [ask], presses: rig.Presses);
        rig.Source.More.Add(() => DrawActions.Tool(service, DrawActionWords.None));
        rig.Source.More.Add(() => DrawActions.Clear(service, DrawActionWords.None));
        service.Changed += (_, _) => rig.Source.Raise();
        keys.Alias = owner => AliasOf(rig.Presses, owner);
        await service.StartAsync(CancellationToken.None);
        await rig.Presses.StartAsync(CancellationToken.None);
        return (service, drawing, keys, settings);
    }

    /// <summary>A Draw owner's binding's owner with the head: a tool's of <c>draw.tool</c> with it, Clear's of <c>draw.clear</c>.</summary>
    static string AliasOf(IPressBindings presses, string owner)
    {
        var binding = owner == DrawService.ClearOwner
            ? presses.KeysFor(DrawActions.ClearId).FirstOrDefault()
            : owner.StartsWith("Draw.", StringComparison.Ordinal) ? presses.KeysFor(DrawActions.ToolId, DrawActions.ToolParameter, owner["Draw.".Length..]).FirstOrDefault() : null;
        return binding == null ? owner : Presses.OwnerOf(binding.Id);
    }

    /// <summary>Plays celebrations as the decorations would, keeping what it played and the keys it had before.</summary>
    internal sealed class FakePlayer(bool canPlay = true, params (DecorCelebrationKind Kind, string Key)[] keys) : ICelebrationPlayer
    {
        List<(DecorCelebrationKind Kind, string Key)> old = [.. keys];
        public List<DecorCelebrationKind> Played { get; } = [];
        public int Stops { get; private set; }
        public bool CanPlay => canPlay;
        public void Play(DecorCelebrationKind kind) => this.Played.Add(kind);
        public void Stop() => this.Stops++;

        public IReadOnlyList<(DecorCelebrationKind Kind, string Key)> GiveUpKeys()
        {
            var given = this.old;
            this.old = [];
            return given;
        }
    }

    /// <summary>Asks for the text tool's words as the popup would: each ask kept, answered when the test says.</summary>
    internal sealed class FakeAsk : IDrawTextAsk
    {
        public List<(string? Start, Action<string> Done)> Asked { get; } = [];
        public void Ask(string? start, Action<string> done) => this.Asked.Add((start, done));
    }

    sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 11, 9, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => this.Now;
    }

    internal sealed class FakeDrawing : IScreenDrawing
    {
        public DrawTool? Tool { get; private set; }
        public DrawStyle? Style { get; private set; }
        public bool Drawing { get; private set; }
        public int Clears { get; private set; }
        /// <summary>The last stop took away what was drawn since its start.</summary>
        public bool Discarded { get; private set; }

        public event EventHandler? Drawn;
        public event EventHandler? StopRequested;

        public void Start(DrawTool tool, DrawStyle style)
        {
            this.Tool = tool;
            this.Style = style;
            this.Drawing = true;
        }

        public void Stop(bool discard)
        {
            this.Drawing = false;
            this.Pinned = false;
            this.Discarded = discard;
        }

        public void Clear() => this.Clears++;

        /// <summary>Keys and clicks are shown.</summary>
        public bool ShowingInput { get; private set; }

        /// <summary>Every pill shown, in order.</summary>
        public List<string> Pills { get; } = [];

        public void ShowInput(bool on) => this.ShowingInput = on;

        public void ShowKeys(string text) => this.Pills.Add(text);

        /// <summary>Every shape a phone sketched (null when it was put away), the ends of its sketches, and where it pointed.</summary>
        public List<DrawShape?> Sketches { get; } = [];
        public List<bool> Ends { get; } = [];
        public List<(DrawTool? Tool, DrawStyle Style, DrawPoint At)> Pointed { get; } = [];

        public void Sketch(DrawShape? shape) => this.Sketches.Add(shape);

        public void EndSketch(bool untilCleared) => this.Ends.Add(untilCleared);

        public int LetGos { get; private set; }

        public void LetGoSketches() => this.LetGos++;

        public void PointAt(DrawTool? tool, DrawStyle style, DrawPoint at) => this.Pointed.Add((tool, style, at));

        public void FinishShape() => this.Drawn?.Invoke(this, EventArgs.Empty);

        /// <summary>The magnifier is pinned where it is.</summary>
        public bool Pinned { get; private set; }

        public event EventHandler<DrawStyle>? Restyled;

        public void Pin(bool pinned) => this.Pinned = pinned;

        /// <summary>Every time finding the pointer was played, with its style.</summary>
        public List<DrawStyle> Located { get; } = [];

        public void Locate(DrawStyle style) => this.Located.Add(style);

        public List<(string Glyph, string? Display)> Reacted { get; } = [];

        public void React(string glyph, string? displayId) => this.Reacted.Add((glyph, displayId));

        /// <summary>The person scrolled over the magnifier, as the overlay hears it: its zoom and lens now.</summary>
        public void Scroll(double zoom, double lens)
        {
            this.Style = this.Style! with { Width = zoom, Lens = lens };
            this.Restyled?.Invoke(this, this.Style);
        }

        public void RightClick() => this.StopRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Only whether the screen may be seen, as the magnifier asks.</summary>
    internal sealed class FakeCapture(CapturePermission permission) : IScreenCapture
    {
        public CapturePermission Permission { get; set; } = permission;
        public int Requests { get; private set; }
        public bool Supports(CaptureMode mode, CaptureScope scope) => true;
        public CaptureExtras Extras(CaptureMode mode) => CaptureExtras.None;
        public string? Note => null;
        public bool ChoosesWindowsOnScreen => false;
        public Task<bool> RequestPermissionAsync()
        {
            this.Requests++;
            return Task.FromResult(false);
        }
        public string? PermissionSettingsName => "Screen Recording";
        public bool OpenPermissionSettings() => true;
        public IReadOnlyList<CaptureDisplay> Displays => [];
        public string? SystemFolder => null;
        public string MovieExtension => ".mov";
        public Task<CaptureTarget?> ChooseAsync(CaptureScope scope, string? displayId, CancellationToken cancellationToken) => Task.FromResult<CaptureTarget?>(null);
        public Task ScreenshotAsync(CaptureTarget target, CaptureSettings settings, string path, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<ICaptureRecording> RecordAsync(CaptureTarget target, CaptureSettings settings, string path, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    internal sealed class FakeKeys : IGlobalKey
    {
        readonly Dictionary<string, string> watched = [];

        /// <summary>
        /// The owner the head is told for a feature's own name of a key (a Draw tool's <c>Draw.arrow</c> is its binding's
        /// <c>Press.b-1</c>), so a test presses and asks by the names it always had.
        /// </summary>
        public Func<string, string>? Alias { get; set; }

        /// <summary>A key is watched, by the feature's own name of it.</summary>
        public bool Watches(string owner) => this.watched.ContainsKey(this.Alias?.Invoke(owner) ?? owner);

        /// <summary>The key watched, by the feature's own name of it.</summary>
        public string WatchedAs(string owner) => this.watched[this.Alias?.Invoke(owner) ?? owner];

        /// <summary>Whether every key can be handed on (on a Mac, Accessibility allowed).</summary>
        public bool CanWatchAll { get; set; } = true;

        /// <summary>The owners every key is handed on to.</summary>
        public HashSet<string> All { get; } = [];

        public bool WatchAll(string owner)
        {
            if (!this.CanWatchAll)
                return false;
            this.All.Add(owner);
            return true;
        }

        public void StopAll(string owner) => this.All.Remove(owner);

        public event EventHandler<KeyStroke>? Typed;

        /// <summary>A key pressed anywhere, handed on only while some owner watches them all, as the heads do.</summary>
        public void Type(KeyStrokeModifiers modifiers, string key)
        {
            if (this.All.Count > 0)
                this.Typed?.Invoke(this, new KeyStroke(modifiers, key));
        }

        public IReadOnlyList<string> Bindings { get; } = ["RightOption", "RightCommand", "F13", "F14", "F15"];

        public bool CanWatchShortcuts { get; set; } = true;

        public bool IsTrusted => true;

        public void RequestTrust() { }

        public bool Watch(string owner, string binding)
        {
            this.watched[owner] = binding;
            return true;
        }

        public void Stop(string owner) => this.watched.Remove(owner);

        public IReadOnlyDictionary<string, string> Watched => this.watched;

        public event EventHandler<GlobalKeyEventArgs>? Changed;

        public void Raise(string owner, GlobalKeyEvent e) => this.Changed?.Invoke(this, new GlobalKeyEventArgs(this.Alias?.Invoke(owner) ?? owner, e));

        /// <summary>Esc, as the heads send it: to every owner watching.</summary>
        public void Escape()
        {
            foreach (var owner in this.watched.Keys.ToList())
                this.Raise(owner, GlobalKeyEvent.Escape);
        }
    }

    internal sealed class MemorySettings : IChipSettingsBackend
    {
        readonly Dictionary<string, JsonNode?> values = [];

        public JsonNode? Get(string key) => this.values.TryGetValue(key, out var value) ? value?.DeepClone() : null;

        public void Set(string key, JsonNode? value) => this.values[key] = value;

        public void Note(string key, SettingKind kind) { }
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

using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;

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
    [InlineData("arrow|Laser|#FF0000|5|F13|UntilReleased|1")]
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
        Assert.Equal("F14", keys.Watched[DrawService.KeyOwner(blue.Id)]);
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
        service.Update("circle", t => t with { Keep = DrawKeep.UntilCleared, Key = "F14" });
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
        service.Update("arrow", t => t with { Keep = DrawKeep.UntilCleared, Key = "F13" });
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
        service.Update("arrow", t => t with { Keep = DrawKeep.UntilCleared, Key = "F13" });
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
        service.Update("arrow", t => t with { Keep = DrawKeep.UntilCleared, Key = "F13" });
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
        Assert.False(keys.Watched.ContainsKey("Draw.circle"));
        Assert.Equal("F14", service.KeyFor("Draw.circle"));
        service.Update("circle", t => t with { On = true });
        Assert.Equal("F14", keys.Watched["Draw.circle"]);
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
        Assert.False(keys.Watched.ContainsKey(DrawService.KeyOwner(second.Id)));
    }

    [Fact]
    public async Task TheClearKey_DoesNothingWhileClearIsOff()
    {
        var (service, drawing, keys, _) = await Make();
        service.SetKey(DrawService.ClearOwner, "F15");
        service.SetClearOn(false);

        keys.Raise(DrawService.ClearOwner, GlobalKeyEvent.Down);

        Assert.False(keys.Watched.ContainsKey(DrawService.ClearOwner));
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
    public async Task Stopping_LetsGoTheKeysAndWhatsDrawn()
    {
        var (service, drawing, keys, _) = await Make();
        service.SetKey("Draw.arrow", "F13");
        service.Start("arrow");

        await service.StopAsync(CancellationToken.None);

        Assert.Empty(keys.Watched);
        Assert.False(drawing.Drawing);
        Assert.Equal(1, drawing.Clears);
    }

    [Fact]
    public void WithoutAnOverlay_ThereIsNothingToDraw()
    {
        var settings = new DrawSettings();
        settings.Bind(new MemorySettings());
        var service = new DrawService([], [], settings, new Inline(), NullLogger<DrawService>.Instance);

        service.Start("arrow");

        Assert.False(service.IsSupported);
        Assert.Null(service.Active);
    }

    static async Task<(DrawService Service, FakeDrawing Drawing, FakeKeys Keys, DrawSettings Settings)> Make(TimeProvider? time = null, bool allOn = true, MemorySettings? stored = null)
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
        var service = new DrawService([drawing], [keys], settings, new Inline(), NullLogger<DrawService>.Instance, time);
        await service.StartAsync(CancellationToken.None);
        return (service, drawing, keys, settings);
    }

    sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 11, 9, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => this.Now;
    }

    sealed class FakeDrawing : IScreenDrawing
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
            this.Discarded = discard;
        }

        public void Clear() => this.Clears++;

        public void FinishShape() => this.Drawn?.Invoke(this, EventArgs.Empty);

        public void RightClick() => this.StopRequested?.Invoke(this, EventArgs.Empty);
    }

    sealed class FakeKeys : IGlobalKey
    {
        readonly Dictionary<string, string> watched = [];

        public IReadOnlyList<string> Bindings { get; } = ["RightOption", "RightCommand", "F13", "F14", "F15"];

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

        public void Raise(string owner, GlobalKeyEvent e) => this.Changed?.Invoke(this, new GlobalKeyEventArgs(owner, e));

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

using Microsoft.Extensions.Logging.Abstractions;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>
/// Snapping windows: the layouts' arithmetic (gaps, drag zones, displays, AppKit's flipped frames, Windows' invisible
/// borders), shortcuts as bindings and who may have which, the settings as stored, and the service between the keys, the
/// drags and the head's snapper (driven through fakes of both, as other apps' windows can't be moved in a test).
/// </summary>
public sealed class SnapTests
{
    /// <summary>A MacBook's display under the menu bar and above the Dock, in points.</summary>
    static readonly Rect Usable = new(0, 25, 1440, 875);
    static readonly Rect Display = new(0, 0, 1440, 900);

    // ---------------------------------------------------------------------------------------------
    // Layouts
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void Halves_WithoutAGap_SplitTheUsableArea()
    {
        Assert.Equal(new Rect(0, 25, 720, 875), SnapGeometry.Frame(SnapLayout.LeftHalf, Usable, 0, Size.Zero));
        Assert.Equal(new Rect(720, 25, 720, 875), SnapGeometry.Frame(SnapLayout.RightHalf, Usable, 0, Size.Zero));
        Assert.Equal(new Rect(0, 25, 1440, 437), SnapGeometry.Frame(SnapLayout.TopHalf, Usable, 0, Size.Zero));
        Assert.Equal(new Rect(0, 462, 1440, 438), SnapGeometry.Frame(SnapLayout.BottomHalf, Usable, 0, Size.Zero));
    }

    [Fact]
    public void Halves_WithAGap_AreAWholeGapApart_AndAWholeGapFromTheEdges()
    {
        var left = SnapGeometry.Frame(SnapLayout.LeftHalf, Usable, 6, Size.Zero)!.Value;
        var right = SnapGeometry.Frame(SnapLayout.RightHalf, Usable, 6, Size.Zero)!.Value;

        Assert.Equal(new Rect(6, 31, 711, 863), left);
        Assert.Equal(6, right.Left - left.Right);
        Assert.Equal(6, Usable.Right - right.Right);
        Assert.Equal(left.Width, right.Width);
    }

    [Theory]
    [InlineData(SnapLayout.TopLeft, 6, 31, 711, 429)]
    [InlineData(SnapLayout.TopRight, 723, 31, 711, 429)]
    [InlineData(SnapLayout.BottomLeft, 6, 466, 711, 428)]
    [InlineData(SnapLayout.BottomRight, 723, 466, 711, 428)]
    public void Quarters_AreTheCorners(SnapLayout layout, double x, double y, double width, double height)
        => Assert.Equal(new Rect(x, y, width, height), SnapGeometry.Frame(layout, Usable, 6, Size.Zero));

    [Fact]
    public void Thirds_TileTheWidth_AndTwoThirdsMeetTheThirdBesideThem()
    {
        var usable = new Rect(0, 0, 1800, 1000);
        var left = SnapGeometry.Frame(SnapLayout.LeftThird, usable, 6, Size.Zero)!.Value;
        var centre = SnapGeometry.Frame(SnapLayout.CentreThird, usable, 6, Size.Zero)!.Value;
        var right = SnapGeometry.Frame(SnapLayout.RightThird, usable, 6, Size.Zero)!.Value;
        var leftTwo = SnapGeometry.Frame(SnapLayout.LeftTwoThirds, usable, 6, Size.Zero)!.Value;
        var rightTwo = SnapGeometry.Frame(SnapLayout.RightTwoThirds, usable, 6, Size.Zero)!.Value;

        Assert.Equal(new Rect(6, 6, 591, 988), left);
        Assert.Equal(6, centre.Left - left.Right);
        Assert.Equal(6, right.Left - centre.Right);
        Assert.Equal(1794, right.Right);
        Assert.Equal(6, right.Left - leftTwo.Right);
        Assert.Equal(6, rightTwo.Left - left.Right);
        Assert.Equal(centre.Right, leftTwo.Right);
    }

    [Fact]
    public void Maximise_IsTheUsableArea_LessTheGap()
    {
        Assert.Equal(Usable, SnapGeometry.Frame(SnapLayout.Maximise, Usable, 0, Size.Zero));
        Assert.Equal(new Rect(8, 33, 1424, 859), SnapGeometry.Frame(SnapLayout.Maximise, Usable, 8, Size.Zero));
    }

    [Fact]
    public void AlmostMaximise_IsCentred_WithTheDesktopShowingRoundIt()
    {
        var frame = SnapGeometry.Frame(SnapLayout.AlmostMaximise, Usable, 0, Size.Zero)!.Value;
        Assert.Equal(new Rect(72, 69, 1296, 787), frame);
        Assert.Equal(Usable.Center.X, frame.Center.X, 0);
    }

    [Fact]
    public void Centre_KeepsTheWindowsSize_AndShrinksOnlyToFit()
    {
        Assert.Equal(new Rect(320, 212, 800, 500), SnapGeometry.Frame(SnapLayout.Centre, Usable, 6, new Size(800, 500)));
        Assert.Equal(new Rect(6, 31, 1428, 863), SnapGeometry.Frame(SnapLayout.Centre, Usable, 6, new Size(3000, 2000)));
    }

    [Theory]
    [InlineData(SnapLayout.Restore)]
    [InlineData(SnapLayout.NextDisplay)]
    [InlineData(SnapLayout.PreviousDisplay)]
    public void LayoutsThatArentAPlace_HaveNoFrame(SnapLayout layout)
    {
        Assert.Null(SnapGeometry.Frame(layout, Usable, 6, new Size(800, 500)));
        Assert.False(SnapGeometry.IsPlace(layout));
    }

    [Fact]
    public void AHugeGap_IsKeptToAQuarterOfTheDisplay()
        => Assert.True(SnapGeometry.Frame(SnapLayout.LeftHalf, new Rect(0, 0, 40, 40), 100, Size.Zero)!.Value.Width >= 1);

    [Fact]
    public void Matching_FindsTheLayoutAWindowIsIn_GiveOrTakeAPoint()
    {
        var left = SnapGeometry.Frame(SnapLayout.LeftHalf, Usable, 6, Size.Zero)!.Value;
        Assert.Equal(SnapLayout.LeftHalf, SnapGeometry.Matching(left.Offset(1, 0), Usable, 6));
        Assert.Equal(SnapLayout.Maximise, SnapGeometry.Matching(Usable, Usable, 0));
        Assert.Null(SnapGeometry.Matching(new Rect(100, 100, 640, 480), Usable, 6));
    }

    // ---------------------------------------------------------------------------------------------
    // Displays
    // ---------------------------------------------------------------------------------------------

    /// <summary>A 4K display at 1.5x to the right of the MacBook's, its top a little lower.</summary>
    static readonly Rect Wide = new(1440, 0, 2560, 1440);

    [Fact]
    public void ToDisplay_KeepsALayout_InTheOtherDisplaysOwnGap()
    {
        var left = SnapGeometry.Frame(SnapLayout.LeftHalf, Usable, 6, Size.Zero)!.Value;
        Assert.Equal(SnapGeometry.Frame(SnapLayout.LeftHalf, Wide, 9, Size.Zero), SnapGeometry.ToDisplay(left, Usable, 6, Wide, 9));
    }

    [Fact]
    public void ToDisplay_ScalesAWindowInNoLayout_IntoTheSamePlace()
    {
        var window = new Rect(144, 112.5, 720, 437.5);
        Assert.Equal(new Rect(1696, 140, 1280, 700), SnapGeometry.ToDisplay(window, new Rect(0, 25, 1440, 875), 6, new Rect(1440, 0, 2560, 1400), 6));
    }

    [Fact]
    public void Fit_KeepsAFrameInsideAnArea()
    {
        Assert.Equal(new Rect(1340, 25, 100, 100), SnapGeometry.Fit(new Rect(1400, -50, 100, 100), Usable));
        Assert.Equal(Usable, SnapGeometry.Fit(new Rect(-10, -10, 5000, 5000), Usable));
    }

    [Theory]
    [InlineData(2, 450, SnapLayout.LeftHalf)]
    [InlineData(1438, 450, SnapLayout.RightHalf)]
    [InlineData(700, 1, SnapLayout.Maximise)]
    [InlineData(700, 898, SnapLayout.BottomHalf)]
    [InlineData(1, 40, SnapLayout.TopLeft)]
    [InlineData(40, 1, SnapLayout.TopLeft)]
    [InlineData(1439, 30, SnapLayout.TopRight)]
    [InlineData(3, 880, SnapLayout.BottomLeft)]
    [InlineData(1420, 899, SnapLayout.BottomRight)]
    public void DropZone_IsTheEdgeOrCornerThePointerIsAt(double x, double y, SnapLayout expected)
        => Assert.Equal(expected, SnapGeometry.DropZone(new Point(x, y), Display));

    [Theory]
    [InlineData(700, 450)]
    [InlineData(20, 450)]
    [InlineData(700, 20)]
    public void DropZone_AwayFromTheEdges_IsNowhere(double x, double y)
        => Assert.Null(SnapGeometry.DropZone(new Point(x, y), Display));

    [Fact]
    public void DropZone_OnASecondDisplay_IsItsOwnEdge()
    {
        Assert.Equal(SnapLayout.LeftHalf, SnapGeometry.DropZone(new Point(1442, 700), Wide));
        Assert.Equal(SnapLayout.RightHalf, SnapGeometry.DropZone(new Point(1438, 450), Display));
    }

    [Fact]
    public void DisplayAt_IsTheOneUnderThePoint_OrTheNearest()
    {
        IReadOnlyList<Rect> displays = [Display, Wide];
        Assert.Equal(0, SnapGeometry.DisplayAt(new Point(10, 10), displays));
        Assert.Equal(1, SnapGeometry.DisplayAt(new Point(2000, 1200), displays));
        Assert.Equal(0, SnapGeometry.DisplayAt(new Point(100, 1000), displays));
        Assert.Equal(-1, SnapGeometry.DisplayAt(new Point(100, 1000), []));
    }

    [Fact]
    public void DisplayOf_IsTheOneMostOfTheWindowIsOn()
    {
        IReadOnlyList<Rect> displays = [Display, Wide];
        Assert.Equal(1, SnapGeometry.DisplayOf(new Rect(1300, 100, 800, 600), displays));
        Assert.Equal(0, SnapGeometry.DisplayOf(new Rect(1000, 100, 800, 600), displays));
        Assert.Equal(0, SnapGeometry.DisplayOf(new Rect(-900, -900, 100, 100), displays));
    }

    [Theory]
    [InlineData(0, 3, 1, 1)]
    [InlineData(2, 3, 1, 0)]
    [InlineData(0, 3, -1, 2)]
    [InlineData(0, 1, 1, 0)]
    public void Step_GoesRoundTheDisplays(int index, int count, int by, int expected)
        => Assert.Equal(expected, SnapGeometry.Step(index, count, by));

    [Fact]
    public void Flip_TurnsAppKitsFramesTopLeft_AndBack()
    {
        // The menu bar's 25 points at the top, the Dock's 70 at the bottom, on a 900 point high primary display.
        var visible = new Rect(0, 70, 1440, 805);
        Assert.Equal(new Rect(0, 25, 1440, 805), SnapGeometry.Flip(visible, 900));
        Assert.Equal(visible, SnapGeometry.Flip(SnapGeometry.Flip(visible, 900), 900));
        // A display above the primary one is at negative y from its top.
        Assert.Equal(new Rect(0, -1080, 1920, 1080), SnapGeometry.Flip(new Rect(0, 900, 1920, 1080), 900));
    }

    [Fact]
    public void Outer_GrowsTheFrameByWindowsInvisibleBorders()
    {
        var window = new Rect(100, 100, 816, 639);
        var visible = new Rect(107, 100, 802, 632);
        var borders = SnapGeometry.Borders(window, visible);

        Assert.Equal(new Thickness(7, 0, 7, 7), borders);
        Assert.Equal(window, SnapGeometry.Outer(visible, borders));
        Assert.Equal(new Thickness(0), SnapGeometry.Borders(visible, window));
    }

    // ---------------------------------------------------------------------------------------------
    // Shortcuts
    // ---------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("Control+Option+Left", KeyStrokeModifiers.Control | KeyStrokeModifiers.Option, "Left")]
    [InlineData("control+option+=", KeyStrokeModifiers.Control | KeyStrokeModifiers.Option, "=")]
    [InlineData("Option+Control+u", KeyStrokeModifiers.Control | KeyStrokeModifiers.Option, "U")]
    [InlineData("Command+Shift+F5", KeyStrokeModifiers.Command | KeyStrokeModifiers.Shift, "F5")]
    [InlineData("Control+Option+-", KeyStrokeModifiers.Control | KeyStrokeModifiers.Option, "-")]
    public void AShortcut_IsReadWhicheverWayItsWritten(string binding, KeyStrokeModifiers modifiers, string key)
        => Assert.Equal(new KeyStroke(modifiers, key), KeyShortcuts.Parse(binding));

    [Theory]
    [InlineData("")]
    [InlineData("RightOption")]
    [InlineData("F13")]
    [InlineData("Shift+A")]
    [InlineData("Control+Control+A")]
    [InlineData("Control+Option+Tab")]
    [InlineData("Hyper+A")]
    [InlineData("Control+")]
    public void AnythingElse_IsntAShortcut(string binding) => Assert.Null(KeyShortcuts.Parse(binding));

    [Fact]
    public void AShortcut_IsWrittenOneWay()
    {
        Assert.Equal("Control+Option+Shift+Command+Left", KeyShortcuts.Format(new KeyStroke(KeyStrokeModifiers.Command | KeyStrokeModifiers.Shift | KeyStrokeModifiers.Option | KeyStrokeModifiers.Control, "Left")));
        Assert.Equal("Control+Option+U", KeyShortcuts.Normalise("option+control+u"));
        Assert.Null(KeyShortcuts.Normalise("RightOption"));
    }

    [Fact]
    public void AShortcut_IsShownAsEachSystemShowsIt()
    {
        var shortcut = new KeyStroke(KeyStrokeModifiers.Control | KeyStrokeModifiers.Option, "Left");
        Assert.Equal("⌃ ⌥ ←", KeyShortcuts.Label(shortcut, mac: true));
        Assert.Equal("Ctrl + Alt + ←", KeyShortcuts.Label(shortcut, mac: false));
        Assert.Equal("⌃ ⌥", KeyShortcuts.Label(shortcut.Modifiers, mac: true));
        Assert.Equal("Ctrl + Alt", KeyShortcuts.Label(shortcut.Modifiers, mac: false));
    }

    [Fact]
    public void EveryLayout_HasItsOwnDefaultShortcut_ThatCanBeWatched()
    {
        var defaults = SnapGeometry.All.Select(SnapSettings.DefaultShortcut).ToList();
        Assert.Equal(SnapGeometry.All.Count, defaults.Select(KeyShortcuts.Format).Distinct().Count());
        Assert.All(defaults, d => Assert.NotNull(KeyShortcuts.Parse(KeyShortcuts.Format(d))));
        // Ctrl+Alt+Delete is Windows' own: restoring is the delete key that types backwards, never the forward one.
        Assert.DoesNotContain(defaults, d => d.Key == "ForwardDelete");
    }

    [Fact]
    public void Taken_IsEveryOtherLayoutsShortcut_AndAnyAnotherFeatureWatches()
    {
        var shortcuts = SnapGeometry.All.ToDictionary(l => l, l => (KeyStroke?)SnapSettings.DefaultShortcut(l));
        var watched = new Dictionary<string, string>
        {
            ["Dictation"] = "RightOption",
            ["Other"] = "option+control+x",
            [SnapService.KeyOwner(SnapLayout.LeftHalf)] = "Control+Option+Left"
        };

        var taken = SnapService.Taken(SnapLayout.LeftHalf, shortcuts, watched);

        Assert.Contains("Control+Option+Right", taken);
        Assert.Contains("Control+Option+X", taken);
        Assert.DoesNotContain("Control+Option+Left", taken);
        Assert.DoesNotContain("RightOption", taken);
    }

    // ---------------------------------------------------------------------------------------------
    // Settings
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void TheSettings_StartWithNothingTakenUnasked()
    {
        var settings = Settings();
        Assert.False(settings.SnapKeysOn);
        Assert.Equal(SnapDragKey.Off, settings.DragKey);
        Assert.False(settings.SnapTitleBars);
        Assert.Equal(SnapGeometry.DefaultGap, settings.SnapGap);
        Assert.All(SnapGeometry.All, l => Assert.Equal(SnapSettings.DefaultShortcut(l), settings.Shortcuts[l]));
    }

    [Fact]
    public void AShortcutTakenAway_StaysAway_AndALayoutNeverStoredKeepsItsDefault()
    {
        var settings = Settings();
        settings.SnapKeys = ["Maximise=", "LeftHalf=Command+Option+H", "Nonsense=Control+A", "garbage"];

        Assert.Null(settings.Shortcuts[SnapLayout.Maximise]);
        Assert.Equal(new KeyStroke(KeyStrokeModifiers.Option | KeyStrokeModifiers.Command, "H"), settings.Shortcuts[SnapLayout.LeftHalf]);
        Assert.Equal(SnapSettings.DefaultShortcut(SnapLayout.RightHalf), settings.Shortcuts[SnapLayout.RightHalf]);
    }

    [Fact]
    public void TheShortcuts_AreReadBackAsTheyWereWritten()
    {
        var settings = Settings();
        var all = settings.Shortcuts.ToDictionary(p => p.Key, p => p.Value);
        all[SnapLayout.Centre] = null;
        all[SnapLayout.AlmostMaximise] = new KeyStroke(KeyStrokeModifiers.Control | KeyStrokeModifiers.Option, "=");
        settings.Shortcuts = all;

        Assert.Equal(all, settings.Shortcuts);
    }

    [Fact]
    public void TheGap_IsKeptToWhatSettingsOffers()
    {
        var settings = Settings();
        settings.SnapGap = 100;
        Assert.Equal(SnapGeometry.MaxGap, settings.SnapGap);
        settings.SnapGap = -3;
        Assert.Equal(0, settings.SnapGap);
    }

    // ---------------------------------------------------------------------------------------------
    // The service
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task Snapping_MovesTheFrontWindowToTheLayout_OnItsDisplay()
    {
        var (service, snapper, _, _) = await Make();
        snapper.Front = new SnapWindow("1", "Safari", new Rect(1500, 100, 800, 600));

        Assert.True(service.Snap(SnapLayout.RightHalf));

        // The wide display, at its own scale: a 6 point gap is 9 of its units.
        Assert.Equal(SnapGeometry.Frame(SnapLayout.RightHalf, Wide, 9, Size.Zero), snapper.Moves.Single().Frame);
    }

    [Fact]
    public async Task Restore_PutsAWindowBackWhereItWasBeforeItsFirstSnap()
    {
        var (service, snapper, _, _) = await Make();
        var before = new Rect(100, 100, 800, 600);
        snapper.Front = new SnapWindow("1", "Notes", before);
        service.Snap(SnapLayout.LeftHalf);
        service.Snap(SnapLayout.TopLeft);

        Assert.True(service.Snap(SnapLayout.Restore));
        Assert.Equal(before, snapper.Moves.Last().Frame);
        // Restored, it has nowhere to go back to until it's snapped again.
        Assert.False(service.Snap(SnapLayout.Restore));
    }

    [Fact]
    public async Task AWindowMovedByHandSinceItsSnap_IsRestoredToWhereItWasMoved()
    {
        var (service, snapper, _, _) = await Make();
        snapper.Front = new SnapWindow("1", "Notes", new Rect(100, 100, 800, 600));
        service.Snap(SnapLayout.LeftHalf);
        var moved = new Rect(300, 200, 500, 400);
        snapper.Front = new SnapWindow("1", "Notes", moved);
        service.Snap(SnapLayout.RightHalf);

        service.Snap(SnapLayout.Restore);
        Assert.Equal(moved, snapper.Moves.Last().Frame);
    }

    [Fact]
    public async Task NextDisplay_KeepsTheLayout_AndGoesRoundToTheFirst()
    {
        var (service, snapper, _, _) = await Make();
        var left = SnapGeometry.Frame(SnapLayout.LeftHalf, Usable, 6, Size.Zero)!.Value;
        snapper.Front = new SnapWindow("1", "Mail", left);

        service.Snap(SnapLayout.NextDisplay);
        Assert.Equal(SnapGeometry.Frame(SnapLayout.LeftHalf, Wide, 9, Size.Zero), snapper.Moves.Last().Frame);

        snapper.Front = snapper.Front with { Frame = snapper.Moves.Last().Frame };
        service.Snap(SnapLayout.NextDisplay);
        Assert.Equal(left, snapper.Moves.Last().Frame);
    }

    [Fact]
    public async Task NothingMoves_WithoutAWindow_OrWhileItsNotAllowed()
    {
        var (service, snapper, _, _) = await Make();
        Assert.False(service.Snap(SnapLayout.Maximise));

        snapper.Front = new SnapWindow("1", "Mail", new Rect(100, 100, 800, 600));
        snapper.Trusted = false;
        Assert.False(service.Snap(SnapLayout.Maximise));
        Assert.Empty(snapper.Moves);
    }

    [Fact]
    public async Task TheShortcuts_AreWatchedOnlyOnceTurnedOn_EachLayoutAnOwnerOfItsOwn()
    {
        var (service, _, keys, _) = await Make();
        Assert.Empty(keys.Watched);

        service.SetKeysOn(true);

        Assert.Equal(SnapGeometry.All.Count, keys.Watched.Count);
        Assert.Equal("Control+Option+Left", keys.Watched["Snap.LeftHalf"]);
        Assert.Equal("Control+Option+Delete", keys.Watched["Snap.Restore"]);

        service.SetKeysOn(false);
        Assert.Empty(keys.Watched);
    }

    [Fact]
    public async Task AShortcutAnotherFeatureHas_IsntWatched()
    {
        var (service, _, keys, _) = await Make();
        keys.Watch("Other", "Control+Option+Return");

        service.SetKeysOn(true);

        Assert.False(keys.Watched.ContainsKey(SnapService.KeyOwner(SnapLayout.Maximise)));
        Assert.Contains("Control+Option+Return", service.TakenFrom(SnapLayout.Maximise));
    }

    [Fact]
    public async Task AShortcutPressed_SnapsTheFrontWindow_AndOnlyItsDownCounts()
    {
        var (service, snapper, keys, _) = await Make();
        service.SetKeysOn(true);
        snapper.Front = new SnapWindow("1", "Mail", new Rect(100, 100, 800, 600));

        keys.Raise("Snap.Maximise", GlobalKeyEvent.Down);
        keys.Raise("Snap.Maximise", GlobalKeyEvent.Up);
        keys.Raise("Snap.Maximise", GlobalKeyEvent.Escape);
        keys.Raise("Dictation", GlobalKeyEvent.Down);

        Assert.Equal(SnapGeometry.Frame(SnapLayout.Maximise, Usable, 6, Size.Zero), snapper.Moves.Single().Frame);
    }

    [Fact]
    public async Task ChangingTheModifiers_ChangesEveryShortcut_KeepingItsKey()
    {
        var (service, _, keys, _) = await Make();
        service.SetKeysOn(true);
        service.SetShortcut(SnapLayout.Centre, null);

        service.SetModifiers(KeyStrokeModifiers.Control | KeyStrokeModifiers.Option | KeyStrokeModifiers.Command);

        Assert.Equal("Control+Option+Command+Left", keys.Watched["Snap.LeftHalf"]);
        Assert.Null(service.ShortcutFor(SnapLayout.Centre));
        Assert.False(keys.Watched.ContainsKey("Snap.Centre"));
        Assert.Equal(KeyStrokeModifiers.Control | KeyStrokeModifiers.Option | KeyStrokeModifiers.Command, service.Modifiers);
    }

    [Fact]
    public async Task Drags_AreFollowedOnlyWhileAKeyOrTitleBarsAreOn()
    {
        var (service, snapper, _, _) = await Make();
        Assert.Null(snapper.Following);

        service.SetDragKey(SnapDragKey.ControlOption);
        Assert.Equal((SnapDragKey.ControlOption, false), snapper.Following);
        Assert.True(service.IsFollowingDrags);

        service.SetTitleBars(true);
        Assert.Equal((SnapDragKey.ControlOption, true), snapper.Following);

        service.SetDragKey(SnapDragKey.Off);
        service.SetTitleBars(false);
        Assert.Null(snapper.Following);
        Assert.False(service.IsFollowingDrags);
    }

    [Fact]
    public async Task ADraggedWindow_IsPreviewedAtAnEdge_AndSnappedThereWhenLetGo()
    {
        var (service, snapper, _, _) = await Make();
        service.SetDragKey(SnapDragKey.Option);
        var window = new SnapWindow("7", "Terminal", new Rect(200, 200, 640, 480));
        var expected = SnapGeometry.Frame(SnapLayout.LeftHalf, Wide, 9, Size.Zero);

        snapper.Drag(window, new Point(1700, 600));
        Assert.Null(snapper.Previewing);
        snapper.Drag(window, new Point(1442, 700));
        Assert.Equal(expected, snapper.Previewing);

        snapper.Drop(window, new Point(1442, 700));
        Assert.Null(snapper.Previewing);
        Assert.Equal(expected, snapper.Moves.Single().Frame);
        // Restore goes back to where it was before the drag.
        snapper.Front = window with { Frame = expected!.Value };
        service.Snap(SnapLayout.Restore);
        Assert.Equal(window.Frame, snapper.Moves.Last().Frame);
    }

    [Fact]
    public async Task ADraggedWindowLetGoAwayFromTheEdges_StaysWhereItIs()
    {
        var (service, snapper, _, _) = await Make();
        service.SetDragKey(SnapDragKey.Option);
        var window = new SnapWindow("7", "Terminal", new Rect(200, 200, 640, 480));

        snapper.Drag(window, new Point(2, 450));
        snapper.Drop(window, new Point(700, 450));

        Assert.Null(snapper.Previewing);
        Assert.Empty(snapper.Moves);
    }

    static SnapSettings Settings()
    {
        var settings = new SnapSettings();
        settings.Bind(new DrawTests.MemorySettings());
        return settings;
    }

    static async Task<(SnapService Service, FakeSnapper Snapper, FakeKeys Keys, SnapSettings Settings)> Make()
    {
        var settings = Settings();
        var snapper = new FakeSnapper();
        var keys = new FakeKeys();
        var service = new SnapService([snapper], [keys], settings, NullLogger<SnapService>.Instance);
        await service.StartAsync(CancellationToken.None);
        return (service, snapper, keys, settings);
    }

    /// <summary>Two displays (a laptop's, and a wide one at 1.5x to its right), and windows moved wherever they're asked.</summary>
    sealed class FakeSnapper : IWindowSnapper
    {
        public SnapWindow? Front { get; set; }
        public bool Trusted { get; set; } = true;
        public List<(SnapWindow Window, Rect Frame)> Moves { get; } = [];
        public Rect? Previewing { get; private set; }
        public (SnapDragKey Key, bool TitleBars)? Following { get; private set; }

        public bool IsTrusted => this.Trusted;

        public void RequestTrust() { }

        public IReadOnlyList<SnapDisplay> Displays() =>
        [
            new SnapDisplay("1", "Built-in", Display, Usable),
            new SnapDisplay("2", "Wide", Wide, Wide, 1.5)
        ];

        public SnapWindow? FrontWindow() => this.Front;

        public Rect? Move(SnapWindow window, Rect frame)
        {
            this.Moves.Add((window, frame));
            return frame;
        }

        public bool CanFollowTitleBars => true;

        public bool FollowDrags(SnapDragKey key, bool titleBars)
        {
            this.Following = (key, titleBars);
            return true;
        }

        public void StopDrags() => this.Following = null;

        public event EventHandler<SnapDrag>? Dragging;

        public event EventHandler<SnapDrag>? Dropped;

        public void Preview(Rect? frame) => this.Previewing = frame;

        public void Drag(SnapWindow window, Point at) => this.Dragging?.Invoke(this, new SnapDrag(window, at));

        public void Drop(SnapWindow window, Point at) => this.Dropped?.Invoke(this, new SnapDrag(window, at));
    }

    /// <summary>Keys and shortcuts watched by owner, as the heads keep them, with key events raised by hand.</summary>
    sealed class FakeKeys : IGlobalKey
    {
        readonly Dictionary<string, string> watched = [];

        public IReadOnlyList<string> Bindings { get; } = ["RightOption", "F13"];

        public bool IsTrusted => true;

        public void RequestTrust() { }

        public bool CanWatchShortcuts => true;

        public bool Watch(string owner, string binding)
        {
            this.watched[owner] = binding;
            return true;
        }

        public void Stop(string owner) => this.watched.Remove(owner);

        public IReadOnlyDictionary<string, string> Watched => this.watched;

        public event EventHandler<GlobalKeyEventArgs>? Changed;

        public void Raise(string owner, GlobalKeyEvent e) => this.Changed?.Invoke(this, new GlobalKeyEventArgs(owner, e));
    }
}

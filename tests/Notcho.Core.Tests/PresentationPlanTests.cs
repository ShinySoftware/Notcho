using Notcho.Deck;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Services.Deck;

namespace Notcho.Core.Tests;

/// <summary>
/// Presentation mode's decisions: the desktop's (the Presentation chip's <see cref="PresentationPlan"/>), the monitors'
/// (the Display chip's <see cref="DisplayPlan"/>), the summary line every chip's step adds to, and the slide keys' folder.
/// </summary>
public class PresentationPlanTests
{
    static DisplayMode Mode(int width, int height, double rate = 60, bool current = false, int scale = 2)
        => new(width, height, width * scale, height * scale, rate, current, false, false);

    static ConnectedMonitor Monitor(string id, string name, DisplayMode current, params DisplayMode[] others)
        => new(id, name, [current with { IsCurrent = true }, .. others]);

    // ---------------------------------------------------------------------------------------------
    // The appearance
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void Appearance_SetToTheOneAskedFor_WhenItIsntAlreadySo()
        => Assert.Equal(DesktopAppearance.Dark, PresentationPlan.AppearanceToSet(PresentAppearance.Dark, DesktopAppearance.Light, canSet: true));

    [Fact]
    public void Appearance_LeftAlone_WhenItsAlreadyTheWayAPresentationWantsIt()
        => Assert.Null(PresentationPlan.AppearanceToSet(PresentAppearance.Dark, DesktopAppearance.Dark, canSet: true));

    [Fact]
    public void Appearance_LeftAlone_WhereItCantBeSet()
        => Assert.Null(PresentationPlan.AppearanceToSet(PresentAppearance.Dark, DesktopAppearance.Light, canSet: false));

    [Fact]
    public void Appearance_AutoTurnedIntoTheAskedFor()
        // Auto would change it again mid-talk, whichever it shows now.
        => Assert.Equal(DesktopAppearance.Dark, PresentationPlan.AppearanceToSet(PresentAppearance.Dark, DesktopAppearance.Auto, canSet: true));

    [Fact]
    public void Appearance_LeftAlone_WhenTheProfileSaysLeave()
        => Assert.Null(PresentationPlan.AppearanceToSet(PresentAppearance.Leave, DesktopAppearance.Light, canSet: true));

    [Theory]
    [InlineData(DesktopAppearance.Dark)]
    [InlineData(DesktopAppearance.Light)]
    public void Appearance_PutBackToTheOriginal_EvenWhenChangedDuringTheTalk(DesktopAppearance now)
        => Assert.Equal(DesktopAppearance.Auto, PresentationPlan.AppearanceToRestore(DesktopAppearance.Auto, now));

    [Fact]
    public void Appearance_NothingDone_WhenItsAlreadyBack()
        => Assert.Null(PresentationPlan.AppearanceToRestore(DesktopAppearance.Auto, DesktopAppearance.Auto));

    [Fact]
    public void Appearance_NothingPutBack_ThatWasntChanged()
        => Assert.Null(PresentationPlan.AppearanceToRestore(null, DesktopAppearance.Dark));

    // ---------------------------------------------------------------------------------------------
    // Focus
    // ---------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(null, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void Focus_TurnedOn_UnlessItsKnownToBeOn(bool? focusOn, bool turnOn)
        => Assert.Equal(turnOn, PresentationPlan.TurnOnFocus(focusOn));

    [Theory]
    [InlineData(null, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void Focus_ItTurnedOn_TurnedOff_UnlessItsKnownToBeOff(bool? focusOn, bool turnOff)
        => Assert.Equal(turnOff, PresentationPlan.TurnOffFocus(focusOn));

    // ---------------------------------------------------------------------------------------------
    // Putting the monitors back
    // ---------------------------------------------------------------------------------------------

    static readonly DisplayChange Studio = new("a", "Studio", Mode(1512, 982), Mode(1280, 800));

    [Fact]
    public void Restore_PutsBackAMonitorItChanged()
    {
        var display = Assert.Single(DisplayPlan.Restore([Studio], [Monitor("a", "Studio", Mode(1280, 800), Mode(1512, 982))]));

        Assert.Equal("a", display.MonitorId);
        Assert.True(display.Mode.SameAs(Mode(1512, 982)));
    }

    [Fact]
    public void Restore_PutsBackTheOriginal_EvenWhenChangedDuringTheTalk()
        // Set to another size by hand while presenting: it still goes back to what it was before the mode started.
        => Assert.True(Assert.Single(DisplayPlan.Restore([Studio], [Monitor("a", "Studio", Mode(1024, 640), Mode(1280, 800), Mode(1512, 982))])).Mode.SameAs(Mode(1512, 982)));

    [Fact]
    public void Restore_DoesNothing_ForAMonitorAlreadyBack()
        => Assert.Empty(DisplayPlan.Restore([Studio], [Monitor("a", "Studio", Mode(1512, 982), Mode(1280, 800))]));

    [Fact]
    public void Restore_SkipsAMonitor_ThatsGone()
        => Assert.Empty(DisplayPlan.Restore([Studio], []));

    // ---------------------------------------------------------------------------------------------
    // Monitors
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void Match_ById()
    {
        var saved = new[] { SavedDisplayMode.From("a", "Studio", Mode(1280, 800)) };
        var match = DisplayPlan.MatchDisplays(saved, [Monitor("a", "Studio", Mode(1512, 982), Mode(1280, 800))]);

        var change = Assert.Single(match.Changes);
        Assert.Equal("a", change.MonitorId);
        Assert.True(change.Previous.SameAs(Mode(1512, 982)));
        Assert.True(change.Target.SameAs(Mode(1280, 800)));
        Assert.Empty(match.Problems);
        Assert.Empty(match.Skipped);
    }

    [Fact]
    public void Match_ByName_WhenTheIdMoved()
    {
        // Windows numbers displays: DISPLAY2 one day can be DISPLAY3 the next.
        var saved = new[] { SavedDisplayMode.From(@"\\.\DISPLAY2", "DELL U2720Q", Mode(1920, 1080, scale: 1)) };
        var match = DisplayPlan.MatchDisplays(saved, [Monitor(@"\\.\DISPLAY3", "DELL U2720Q", Mode(3840, 2160, scale: 1), Mode(1920, 1080, scale: 1))]);

        Assert.Equal(@"\\.\DISPLAY3", Assert.Single(match.Changes).MonitorId);
    }

    [Fact]
    public void Match_NotByName_WhenTwoMonitorsShareIt()
    {
        var saved = new[] { SavedDisplayMode.From("gone", "DELL U2720Q", Mode(1920, 1080, scale: 1)) };
        DisplayMode[] modes = [Mode(1920, 1080, scale: 1)];
        var match = DisplayPlan.MatchDisplays(saved, [Monitor("b", "DELL U2720Q", Mode(3840, 2160, scale: 1), modes), Monitor("c", "DELL U2720Q", Mode(3840, 2160, scale: 1), modes)]);

        Assert.Empty(match.Changes);
        Assert.Equal("DELL U2720Q isn't connected", Assert.Single(match.Skipped));
    }

    [Fact]
    public void Match_ById_BeforeAnyName()
    {
        // "b" is saved by id; the other saved mode names the same monitor by name, and mustn't take it.
        var saved = new[] { SavedDisplayMode.From("b", "DELL", Mode(1280, 800)), SavedDisplayMode.From("gone", "DELL", Mode(1024, 640)) };
        var match = DisplayPlan.MatchDisplays(saved, [Monitor("b", "DELL", Mode(1512, 982), Mode(1280, 800), Mode(1024, 640))]);

        Assert.True(Assert.Single(match.Changes).Target.SameAs(Mode(1280, 800)));
        Assert.Single(match.Skipped);
    }

    [Fact]
    public void Match_SkipsAMonitorNotConnected()
    {
        var saved = new[] { SavedDisplayMode.From("x", "Projector", Mode(1280, 800)) };
        var match = DisplayPlan.MatchDisplays(saved, [Monitor("a", "Studio", Mode(1512, 982))]);

        Assert.Empty(match.Changes);
        Assert.Empty(match.Problems);
        Assert.Equal("Projector isn't connected", Assert.Single(match.Skipped));
    }

    [Fact]
    public void Match_SaysWhenAModeIsntAvailableAnyMore()
    {
        var saved = new[] { SavedDisplayMode.From("a", "DELL U2720Q", Mode(1512, 982)) };
        var match = DisplayPlan.MatchDisplays(saved, [Monitor("a", "DELL U2720Q", Mode(1920, 1080), Mode(2560, 1440))]);

        Assert.Empty(match.Changes);
        Assert.Equal("1512 × 982 isn't available on DELL U2720Q", Assert.Single(match.Problems));
    }

    [Fact]
    public void Match_TakesTheNearestRate_WhenTheSavedOneIsGone()
    {
        var saved = new[] { SavedDisplayMode.From("a", "Studio", Mode(1280, 800, rate: 120)) };
        var match = DisplayPlan.MatchDisplays(saved, [Monitor("a", "Studio", Mode(1512, 982), Mode(1280, 800, rate: 50), Mode(1280, 800, rate: 60))]);

        Assert.Equal(60, Assert.Single(match.Changes).Target.RefreshRate);
    }

    [Fact]
    public void Match_ChangesNothing_WhenAlreadyInTheMode()
    {
        var saved = new[] { SavedDisplayMode.From("a", "Studio", Mode(1280, 800)) };
        var match = DisplayPlan.MatchDisplays(saved, [Monitor("a", "Studio", Mode(1280, 800))]);

        Assert.Empty(match.Changes);
        Assert.Empty(match.Problems);
    }

    [Fact]
    public void NextMode_StepsThroughThenBackToLeave()
    {
        DisplayMode[] offered = [Mode(1024, 640), Mode(1280, 800)];

        var first = DisplayPlan.NextMode(offered, null);
        Assert.True(first!.SameAs(offered[0]));
        var second = DisplayPlan.NextMode(offered, SavedDisplayMode.From("a", "A", first));
        Assert.True(second!.SameAs(offered[1]));
        Assert.Null(DisplayPlan.NextMode(offered, SavedDisplayMode.From("a", "A", second)));
    }

    [Fact]
    public void WithMode_ReplacesOrDropsOneMonitor()
    {
        IReadOnlyList<SavedDisplayMode> saved = [SavedDisplayMode.From("a", "A", Mode(1024, 640)), SavedDisplayMode.From("b", "B", Mode(1280, 800))];

        var changed = DisplayPlan.WithMode(saved, "a", "A", Mode(1512, 982));
        Assert.Equal(2, changed.Count);
        Assert.Equal(1512, changed.Single(m => m.MonitorId == "a").Width);

        var dropped = DisplayPlan.WithMode(saved, "a", "A", null);
        Assert.Equal("b", Assert.Single(dropped).MonitorId);
    }

    // ---------------------------------------------------------------------------------------------
    // Records
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void SavedMode_RoundTrips_ANameWithBars()
    {
        var saved = new SavedDisplayMode(@"\\.\DISPLAY1", "Odd | Name", 1920, 1080, 3840, 2160, 59.94);

        Assert.Equal(saved, SavedDisplayMode.Parse(saved.Serialize()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("a|1|2|3")]
    [InlineData("a|x|2|3|4|60|Name")]
    [InlineData("|1|2|3|4|60|Name")]
    [InlineData("a|0|2|3|4|60|Name")]
    public void SavedMode_IgnoresWhatIsntOne(string line) => Assert.Null(SavedDisplayMode.Parse(line));

    [Fact]
    public void DisplayRecords_HoldWhatEachMonitorGoesBackTo()
    {
        var records = DisplayPlan.DisplayRecords([Studio]);

        var record = SavedDisplayMode.Parse(Assert.Single(records))!;
        Assert.Equal("a", record.MonitorId);
        Assert.True(record.Mode.SameAs(Studio.Previous));
    }

    [Fact]
    public void LeftoverDisplays_PutBackOnlyConnectedMonitorsNotAlreadyBack()
    {
        var records = DisplayPlan.DisplayRecords([Studio, new DisplayChange("gone", "Projector", Mode(1920, 1080), Mode(1280, 720)), new DisplayChange("b", "Other", Mode(1024, 640), Mode(800, 600))]);
        var monitors = new[]
        {
            Monitor("a", "Studio", Mode(1280, 800), Mode(1512, 982)),
            // Already back to how it was.
            Monitor("b", "Other", Mode(1024, 640), Mode(800, 600))
        };

        var leftovers = DisplayPlan.LeftoverDisplays(records, monitors);

        var (monitor, mode) = Assert.Single(leftovers);
        Assert.Equal("a", monitor.Id);
        Assert.True(mode.SameAs(Mode(1512, 982)));
    }

    [Theory]
    [InlineData(DesktopAppearance.Light)]
    [InlineData(DesktopAppearance.Dark)]
    [InlineData(DesktopAppearance.Auto)]
    public void AppearanceRecord_RoundTrips(DesktopAppearance appearance)
        => Assert.Equal(appearance, PresentationPlan.ParseAppearance(PresentationPlan.AppearanceRecord(appearance)));

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("Sepia")]
    [InlineData("7")]
    public void AppearanceRecord_NothingToPutBack(string? record) => Assert.Null(PresentationPlan.ParseAppearance(record));

    [Fact]
    public void AppearanceRecord_IsEmpty_WhenNothingChanged() => Assert.Equal("", PresentationPlan.AppearanceRecord(null));

    // ---------------------------------------------------------------------------------------------
    // Describing
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void Summary_SaysEveryPiece()
    {
        string[] phrases =
        [
            "turns on Remote", "sets a monitor's resolution", PresentationPlan.Appearance(PresentAppearance.Dark)!, PresentationPlan.Hides(true, true, "Dock")!,
            "keeps the screen on", "opens the slide keys", "lets phones use the mouse and keyboard"
        ];

        Assert.Equal("Turns on Remote, sets a monitor's resolution, turns on dark mode, hides the desktop icons and the Dock, keeps the screen on, opens the slide keys and lets phones use the mouse and keyboard, and puts it all back afterwards.", PresentationPlan.Summary(phrases));
    }

    [Fact]
    public void Summary_OnePiece()
        => Assert.Equal("Keeps the screen on, and puts it all back afterwards.", PresentationPlan.Summary(["keeps the screen on"]));

    [Fact]
    public void Summary_NothingOn()
        => Assert.StartsWith("Presentation mode: nothing", PresentationPlan.Summary([]));

    [Theory]
    [InlineData(true, false, "hides the desktop icons")]
    [InlineData(false, true, "hides the Dock")]
    [InlineData(true, true, "hides the desktop icons and the Dock")]
    public void Hides_SaysWhatsHidden(bool icons, bool dock, string text)
        => Assert.Equal(text, PresentationPlan.Hides(icons, dock, "Dock"));

    [Fact]
    public void Hides_NothingForNeither() => Assert.Null(PresentationPlan.Hides(false, false, "Dock"));

    // ---------------------------------------------------------------------------------------------
    // Slide keys
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void PresentationFolder_FoundOnTheFirstPage_OrNone()
    {
        var empty = DeckLayoutEditor.Empty(DeckGridSize.Standard, 0);
        Assert.Null(DeckDefaults.PresentationFolderId(empty));

        var other = DeckLayoutEditor.AddFolder(empty, new DeckSlot(DeckLayoutEditor.RootId, 0), "More", out _);
        Assert.Null(DeckDefaults.PresentationFolderId(other));

        var layout = DeckLayoutEditor.AddFolder(other, new DeckSlot(DeckLayoutEditor.RootId, 3), DeckDefaults.PresentationFolderName, out var id);
        Assert.Equal(id, DeckDefaults.PresentationFolderId(layout));
    }
}

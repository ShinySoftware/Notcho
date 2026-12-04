using Notcho.Deck;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Services.Deck;

namespace Notcho.Core.Tests;

public class PresentationPlanTests
{
    static DisplayMode Mode(int width, int height, double rate = 60, bool current = false, int scale = 2)
        => new(width, height, width * scale, height * scale, rate, current, false, false);

    static readonly PresentationProfile Everything = new(
        Remote: true, Displays: true, Modes: [SavedDisplayMode.From("a", "Studio", Mode(1280, 800))], Appearance: PresentAppearance.Dark,
        HideIcons: true, HideDock: true, KeepAwake: true, SlideKeys: true, PhoneInput: true);

    // ---------------------------------------------------------------------------------------------
    // Starting
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void Steps_ChangeEverything_ThatIsntAlreadySo()
    {
        var steps = PresentationPlan.Steps(Everything, new PresentationBefore(Appearance: DesktopAppearance.Light), new PresentationAbilities());

        Assert.True(steps.TurnOnRemote);
        Assert.True(steps.EnableInput);
        Assert.Equal(DesktopAppearance.Dark, steps.SetAppearance);
        Assert.True(steps.HideIcons);
        Assert.True(steps.HideDock);
        Assert.True(steps.StartAwake);
        Assert.True(steps.SlideKeys);
        Assert.True(steps.ChangeDisplays);
    }

    [Fact]
    public void Steps_LeaveAlone_WhatIsAlreadyTheWayAPresentationWantsIt()
    {
        var before = new PresentationBefore(RemoteOn: true, InputEnabled: true, Appearance: DesktopAppearance.Dark, IconsHidden: true, DockHidden: true, AwakeActive: true);
        var steps = PresentationPlan.Steps(Everything, before, new PresentationAbilities());

        Assert.False(steps.TurnOnRemote);
        Assert.False(steps.EnableInput);
        Assert.Null(steps.SetAppearance);
        Assert.False(steps.HideIcons);
        Assert.False(steps.HideDock);
        Assert.False(steps.StartAwake);
    }

    [Fact]
    public void Steps_DoNothing_ForAnEmptyProfile()
    {
        var steps = PresentationPlan.Steps(new PresentationProfile(), new PresentationBefore(Appearance: DesktopAppearance.Light), new PresentationAbilities());

        Assert.Equal(new PresentationSteps(false, false, null, false, false, false, false, false), steps);
    }

    [Fact]
    public void Steps_SkipWhatTheComputerCantDo()
    {
        var abilities = new PresentationAbilities(CanHideIcons: false, CanHideDock: false, CanSetAppearance: false, CanUseInput: false, CanChangeDisplays: false);
        var steps = PresentationPlan.Steps(Everything, new PresentationBefore(Appearance: DesktopAppearance.Light), abilities);

        Assert.False(steps.HideIcons);
        Assert.False(steps.HideDock);
        Assert.Null(steps.SetAppearance);
        Assert.False(steps.EnableInput);
        Assert.False(steps.ChangeDisplays);
        Assert.True(steps.TurnOnRemote);
    }

    [Fact]
    public void Steps_TurnAutoIntoTheAskedForAppearance()
    {
        // Auto would change it again mid-talk, whichever it shows now.
        var steps = PresentationPlan.Steps(Everything, new PresentationBefore(Appearance: DesktopAppearance.Auto), new PresentationAbilities());

        Assert.Equal(DesktopAppearance.Dark, steps.SetAppearance);
    }

    [Fact]
    public void Steps_LeaveTheAppearance_WhenTheProfileSaysLeave()
    {
        var steps = PresentationPlan.Steps(Everything with { Appearance = PresentAppearance.Leave }, new PresentationBefore(Appearance: DesktopAppearance.Light), new PresentationAbilities());

        Assert.Null(steps.SetAppearance);
    }

    [Fact]
    public void Steps_DontChangeDisplays_WithNoSavedResolution()
    {
        var steps = PresentationPlan.Steps(Everything with { Modes = [] }, new PresentationBefore(), new PresentationAbilities());

        Assert.False(steps.ChangeDisplays);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void Steps_TurnOnFocus_UnlessItsKnownToBeOn(bool? focusOn, bool turnOn)
    {
        var steps = PresentationPlan.Steps(new PresentationProfile(Focus: true), new PresentationBefore(FocusOn: focusOn), new PresentationAbilities());

        Assert.Equal(turnOn, steps.TurnOnFocus);
    }

    [Fact]
    public void Steps_LeaveFocus_WhereItCantBeSet()
    {
        var steps = PresentationPlan.Steps(new PresentationProfile(Focus: true), new PresentationBefore(), new PresentationAbilities(CanSetFocus: false));

        Assert.False(steps.TurnOnFocus);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void Restore_TurnsOffFocus_ItTurnedOn_UnlessItsKnownToBeOff(bool? focusOn, bool turnOff)
    {
        var restore = PresentationPlan.Restore(new PresentationChanges { FocusTurnedOn = true }, new PresentationNow(FocusOn: focusOn));

        Assert.Equal(turnOff, restore.TurnOffFocus);
    }

    [Fact]
    public void Restore_LeavesFocus_ItDidntTurnOn()
        => Assert.False(PresentationPlan.Restore(new PresentationChanges(), new PresentationNow(FocusOn: true)).TurnOffFocus);

    // ---------------------------------------------------------------------------------------------
    // Stopping
    // ---------------------------------------------------------------------------------------------

    static readonly DisplayChange Studio = new("a", "Studio", Mode(1512, 982), Mode(1280, 800));

    static readonly PresentationChanges AllChanged = new()
    {
        RemoteTurnedOn = true,
        InputTurnedOn = true,
        AppearanceWas = DesktopAppearance.Auto,
        AppearanceSet = DesktopAppearance.Dark,
        IconsHidden = true,
        DockHidden = true,
        AwakeStarted = true,
        Displays = [Studio]
    };

    static ConnectedMonitor Monitor(string id, string name, DisplayMode current, params DisplayMode[] others)
        => new(id, name, [current with { IsCurrent = true }, .. others]);

    [Fact]
    public void Restore_PutsBackEverythingItChanged()
    {
        var now = new PresentationNow(RemoteOn: true, InputEnabled: true, Appearance: DesktopAppearance.Dark, AwakeActive: true, AwakeIndefinite: true,
            Monitors: [Monitor("a", "Studio", Mode(1280, 800), Mode(1512, 982))]);
        var restore = PresentationPlan.Restore(AllChanged, now);

        Assert.True(restore.TurnOffRemote);
        Assert.True(restore.DisableInput);
        Assert.Equal(DesktopAppearance.Auto, restore.SetAppearance);
        Assert.True(restore.ShowIcons);
        Assert.True(restore.ShowDock);
        Assert.True(restore.StopAwake);
        var display = Assert.Single(restore.Displays);
        Assert.Equal("a", display.MonitorId);
        Assert.True(display.Mode.SameAs(Mode(1512, 982)));
    }

    [Fact]
    public void Restore_PutsBackNothing_ItDidntChange()
    {
        var now = new PresentationNow(RemoteOn: true, InputEnabled: true, Appearance: DesktopAppearance.Dark, AwakeActive: true, AwakeIndefinite: true);
        var restore = PresentationPlan.Restore(new PresentationChanges(), now);

        Assert.False(restore.TurnOffRemote);
        Assert.False(restore.DisableInput);
        Assert.Null(restore.SetAppearance);
        Assert.False(restore.ShowIcons);
        Assert.False(restore.ShowDock);
        Assert.False(restore.StopAwake);
        Assert.Empty(restore.Displays);
    }

    [Fact]
    public void Restore_PutsBackTheOriginal_EvenWhenChangedDuringTheTalk()
    {
        // Light mode picked, Keep Awake given an hour, and the monitor set to another size, all by hand while
        // presenting: each still goes back to what it was before the mode started.
        var now = new PresentationNow(RemoteOn: true, InputEnabled: true, Appearance: DesktopAppearance.Light, AwakeActive: true, AwakeIndefinite: false,
            Monitors: [Monitor("a", "Studio", Mode(1024, 640), Mode(1280, 800), Mode(1512, 982))]);
        var restore = PresentationPlan.Restore(AllChanged, now);

        Assert.Equal(DesktopAppearance.Auto, restore.SetAppearance);
        Assert.True(restore.StopAwake);
        Assert.True(Assert.Single(restore.Displays).Mode.SameAs(Mode(1512, 982)));
    }

    [Fact]
    public void Restore_DoesNothing_ForWhatsAlreadyBack()
    {
        // Remote and the switch already off, the appearance and the monitor already back to the original.
        var now = new PresentationNow(RemoteOn: false, InputEnabled: false, Appearance: DesktopAppearance.Auto, AwakeActive: false,
            Monitors: [Monitor("a", "Studio", Mode(1512, 982), Mode(1280, 800))]);
        var restore = PresentationPlan.Restore(AllChanged, now);

        Assert.False(restore.TurnOffRemote);
        Assert.False(restore.DisableInput);
        Assert.Null(restore.SetAppearance);
        Assert.False(restore.StopAwake);
        Assert.Empty(restore.Displays);
    }

    [Fact]
    public void Restore_SkipsAMonitor_ThatsGone()
    {
        var restore = PresentationPlan.Restore(AllChanged, new PresentationNow(Monitors: []));

        Assert.Empty(restore.Displays);
    }

    // ---------------------------------------------------------------------------------------------
    // Monitors
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void Match_ById()
    {
        var saved = new[] { SavedDisplayMode.From("a", "Studio", Mode(1280, 800)) };
        var match = PresentationPlan.MatchDisplays(saved, [Monitor("a", "Studio", Mode(1512, 982), Mode(1280, 800))]);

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
        var match = PresentationPlan.MatchDisplays(saved, [Monitor(@"\\.\DISPLAY3", "DELL U2720Q", Mode(3840, 2160, scale: 1), Mode(1920, 1080, scale: 1))]);

        Assert.Equal(@"\\.\DISPLAY3", Assert.Single(match.Changes).MonitorId);
    }

    [Fact]
    public void Match_NotByName_WhenTwoMonitorsShareIt()
    {
        var saved = new[] { SavedDisplayMode.From("gone", "DELL U2720Q", Mode(1920, 1080, scale: 1)) };
        DisplayMode[] modes = [Mode(1920, 1080, scale: 1)];
        var match = PresentationPlan.MatchDisplays(saved, [Monitor("b", "DELL U2720Q", Mode(3840, 2160, scale: 1), modes), Monitor("c", "DELL U2720Q", Mode(3840, 2160, scale: 1), modes)]);

        Assert.Empty(match.Changes);
        Assert.Equal("DELL U2720Q isn't connected", Assert.Single(match.Skipped));
    }

    [Fact]
    public void Match_ById_BeforeAnyName()
    {
        // "b" is saved by id; the other saved mode names the same monitor by name, and mustn't take it.
        var saved = new[] { SavedDisplayMode.From("b", "DELL", Mode(1280, 800)), SavedDisplayMode.From("gone", "DELL", Mode(1024, 640)) };
        var match = PresentationPlan.MatchDisplays(saved, [Monitor("b", "DELL", Mode(1512, 982), Mode(1280, 800), Mode(1024, 640))]);

        Assert.True(Assert.Single(match.Changes).Target.SameAs(Mode(1280, 800)));
        Assert.Single(match.Skipped);
    }

    [Fact]
    public void Match_SkipsAMonitorNotConnected()
    {
        var saved = new[] { SavedDisplayMode.From("x", "Projector", Mode(1280, 800)) };
        var match = PresentationPlan.MatchDisplays(saved, [Monitor("a", "Studio", Mode(1512, 982))]);

        Assert.Empty(match.Changes);
        Assert.Empty(match.Problems);
        Assert.Equal("Projector isn't connected", Assert.Single(match.Skipped));
    }

    [Fact]
    public void Match_SaysWhenAModeIsntAvailableAnyMore()
    {
        var saved = new[] { SavedDisplayMode.From("a", "DELL U2720Q", Mode(1512, 982)) };
        var match = PresentationPlan.MatchDisplays(saved, [Monitor("a", "DELL U2720Q", Mode(1920, 1080), Mode(2560, 1440))]);

        Assert.Empty(match.Changes);
        Assert.Equal("1512 × 982 isn't available on DELL U2720Q", Assert.Single(match.Problems));
    }

    [Fact]
    public void Match_TakesTheNearestRate_WhenTheSavedOneIsGone()
    {
        var saved = new[] { SavedDisplayMode.From("a", "Studio", Mode(1280, 800, rate: 120)) };
        var match = PresentationPlan.MatchDisplays(saved, [Monitor("a", "Studio", Mode(1512, 982), Mode(1280, 800, rate: 50), Mode(1280, 800, rate: 60))]);

        Assert.Equal(60, Assert.Single(match.Changes).Target.RefreshRate);
    }

    [Fact]
    public void Match_ChangesNothing_WhenAlreadyInTheMode()
    {
        var saved = new[] { SavedDisplayMode.From("a", "Studio", Mode(1280, 800)) };
        var match = PresentationPlan.MatchDisplays(saved, [Monitor("a", "Studio", Mode(1280, 800))]);

        Assert.Empty(match.Changes);
        Assert.Empty(match.Problems);
    }

    [Fact]
    public void NextMode_StepsThroughThenBackToLeave()
    {
        DisplayMode[] offered = [Mode(1024, 640), Mode(1280, 800)];

        var first = PresentationPlan.NextMode(offered, null);
        Assert.True(first!.SameAs(offered[0]));
        var second = PresentationPlan.NextMode(offered, SavedDisplayMode.From("a", "A", first));
        Assert.True(second!.SameAs(offered[1]));
        Assert.Null(PresentationPlan.NextMode(offered, SavedDisplayMode.From("a", "A", second)));
    }

    [Fact]
    public void WithMode_ReplacesOrDropsOneMonitor()
    {
        IReadOnlyList<SavedDisplayMode> saved = [SavedDisplayMode.From("a", "A", Mode(1024, 640)), SavedDisplayMode.From("b", "B", Mode(1280, 800))];

        var changed = PresentationPlan.WithMode(saved, "a", "A", Mode(1512, 982));
        Assert.Equal(2, changed.Count);
        Assert.Equal(1512, changed.Single(m => m.MonitorId == "a").Width);

        var dropped = PresentationPlan.WithMode(saved, "a", "A", null);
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
        var records = PresentationPlan.DisplayRecords([Studio]);

        var record = SavedDisplayMode.Parse(Assert.Single(records))!;
        Assert.Equal("a", record.MonitorId);
        Assert.True(record.Mode.SameAs(Studio.Previous));
    }

    [Fact]
    public void LeftoverDisplays_PutBackOnlyConnectedMonitorsNotAlreadyBack()
    {
        var records = PresentationPlan.DisplayRecords([Studio, new DisplayChange("gone", "Projector", Mode(1920, 1080), Mode(1280, 720)), new DisplayChange("b", "Other", Mode(1024, 640), Mode(800, 600))]);
        var monitors = new[]
        {
            Monitor("a", "Studio", Mode(1280, 800), Mode(1512, 982)),
            // Already back to how it was.
            Monitor("b", "Other", Mode(1024, 640), Mode(800, 600))
        };

        var leftovers = PresentationPlan.LeftoverDisplays(records, monitors);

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
    public void Describe_SaysEveryPiece()
    {
        var text = PresentationPlan.Describe(Everything, "Dock");

        Assert.Equal("Turns on Remote, sets a monitor's resolution, turns on dark mode, hides the desktop icons and the Dock, keeps the screen on, opens the slide keys and lets phones use the mouse and keyboard, and puts it all back afterwards.", text);
    }

    [Fact]
    public void Describe_OnePiece()
        => Assert.Equal("Keeps the screen on, and puts it all back afterwards.", PresentationPlan.Describe(new PresentationProfile(KeepAwake: true), "Dock"));

    [Fact]
    public void Describe_NothingOn()
        => Assert.StartsWith("Presentation mode: nothing", PresentationPlan.Describe(new PresentationProfile(), "Dock"));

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

using Microsoft.Extensions.AI;
using Notcho.Deck;
using Notcho.Platform;
using Notcho.Screen;
using static Notcho.Core.Tests.AssistantScreenTests;

namespace Notcho.Core.Tests;

/// <summary>
/// The Assistant's Drive, the real mouse and keyboard, against a fake head that writes down what's posted: the steps read
/// only with it on (and refused by name without), cmd as Ctrl off a Mac, what waits for the person at a place and for a
/// key, everything held let go of whatever happens (<see cref="HeldInput"/>, shared with the KVM), the pointer gliding
/// there and back, a password field and Notcho's own windows never used, the person's own hands pausing it, Notcho's own
/// Esc never stopping it while the person's does, and a dry run posting nothing.
/// </summary>
public sealed class AssistantScreenDriveTests
{
    static readonly ScreenElement Send = new("e1", "button", "Send", null, new CaptureRect(200, 100, 80, 24), false, true);
    static readonly ScreenElement Reply = new("e2", "text field", "Message", "", new CaptureRect(200, 140, 400, 80), false, true);
    static readonly ScreenElement Archive = new("e4", "button", "Archive", null, new CaptureRect(300, 100, 80, 24), false, true);
    static readonly ScreenStepRules Mac = new(true, true);
    static readonly ScreenStepRules Pc = new(true, false);

    static IReadOnlyList<ScreenStep> Steps(ScreenStepRules rules, params string[] lines)
    {
        var (steps, problem) = ScreenSteps.Parse(lines, rules);
        Assert.Null(problem);
        return steps;
    }

    static string Written(KeyCombo? combo) => String.Join("+", combo!.Modifiers.Append(combo.Code));

    // ---- Reading a batch ----

    [Fact]
    public void WithDrive_TheMouseAndKeyboardSteps_AreRead()
    {
        var steps = Steps(Mac, "click e12", "click 812, 340 \"Send\"", "double 812,340 “photo.jpg”", "right e4", "middle 400,300 \"tab\"",
            "drag 100,200 to 400,200 \"slider\"", "hover e9", "scroll 600,400 down 3", "key cmd+t", "key tab 3", "write \"Thursday, 3 works\"",
            "hold shift").Append(Steps(Mac, "let go shift")[0]).ToList();
        Assert.Equal(
            [ScreenStepKind.Click, ScreenStepKind.Click, ScreenStepKind.DoubleClick, ScreenStepKind.RightClick, ScreenStepKind.MiddleClick,
             ScreenStepKind.Drag, ScreenStepKind.Hover, ScreenStepKind.ScrollAt, ScreenStepKind.Key, ScreenStepKind.Key, ScreenStepKind.Write,
             ScreenStepKind.Hold, ScreenStepKind.LetGo],
            steps.Select(s => s.Kind));
        Assert.Equal("e12", steps[0].Element);
        Assert.Equal((new DrawPoint(812, 340), "Send"), (steps[1].At!.Value, steps[1].Says));
        Assert.Equal((new DrawPoint(100, 200), new DrawPoint(400, 200), "slider"), (steps[5].At!.Value, steps[5].To!.Value, steps[5].Says));
        Assert.Equal((ScrollDirection.Down, 3), (steps[7].Direction, steps[7].Amount));
        Assert.Equal("meta+KeyT", Written(steps[8].Combo));
        Assert.Equal(3, steps[9].Amount);
        // A comma in typed text is left as written.
        Assert.Equal("Thursday, 3 works", steps[10].Text);
        Assert.Equal("ShiftLeft", steps[11].Combo!.Code);
        Assert.All(steps, s => Assert.True(s.Drives));
        Assert.True(steps[6].OnlyMoves && steps[7].OnlyMoves && steps[11].OnlyMoves);
    }

    [Fact]
    public void CmdIsCtrl_OffAMac()
    {
        Assert.Equal("ctrl+KeyB", Written(Steps(Pc, "key cmd+b")[0].Combo));
        Assert.Equal("meta+KeyB", Written(Steps(Mac, "key cmd+b")[0].Combo));
        Assert.Equal("ControlLeft", Steps(Pc, "hold cmd")[0].Combo!.Code);
        Assert.Equal("Enter", Written(Steps(Pc, "key return")[0].Combo));
    }

    [Theory]
    [InlineData("click 812,340")]
    [InlineData("drag 1,2 to 3,4")]
    [InlineData("key nope")]
    [InlineData("hold t")]
    [InlineData("write \"\"")]
    [InlineData("click e4 Send")]
    public void APlaceSaysWhatsThere_AndKeysAreKeys(string line) => Assert.NotNull(ScreenSteps.Parse([line], Mac).Problem);

    [Theory]
    [InlineData("click 812,340 \"Send\"")]
    [InlineData("key cmd+t")]
    [InlineData("write \"hi\"")]
    [InlineData("hover e9")]
    [InlineData("scroll 600,400 down")]
    public void WithoutDrive_TheyreRefused_SayingWhereToTurnItOn(string line)
    {
        var problem = ScreenSteps.Parse([line]).Problem;
        Assert.NotNull(problem);
        Assert.Contains("Use the mouse and keyboard", problem);
        // Click on a control is still its own press without Drive.
        Assert.Equal(ScreenStepKind.Press, Steps(ScreenStepRules.ControlsOnly, "click e4")[0].Kind);
    }

    // ---- What waits for the person ----

    static ScreenRiskReason? Risk(string line, ScreenElement? element, string app = "Mail", IReadOnlyList<ScreenElement>? look = null)
        => ScreenRisk.Of(Steps(Mac, line)[0], element, app, look);

    [Fact]
    public void AClickAtAPlace_IsJudgedByItsWords_AndTheControlThere_WhicheverIsRiskier()
    {
        Assert.Equal(ScreenRiskReason.Consequential, Risk("click 812,340 \"Send\"", null));
        Assert.Equal(ScreenRiskReason.Consequential, Risk("click 812,340 \"the blue button\"", Send));
        Assert.Equal(ScreenRiskReason.Consequential, Risk("drag 1,2 to 3,4 \"file to Trash\"", null));
        Assert.Null(Risk("click 812,340 \"Archive\"", Archive));
        Assert.Null(Risk("hover 812,340", Send));
        Assert.Equal(ScreenRiskReason.Terminal, Risk("right 10,10 \"window\"", null, "Terminal"));
    }

    [Fact]
    public void ShortcutsThatSendDeleteOrQuit_Wait_AndReturnWaitsWhereItWouldSend()
    {
        foreach (var key in new[] { "cmd+return", "cmd+backspace", "cmd+q", "cmd+w", "ctrl+alt+delete", "alt+f4", "shift+delete" })
            Assert.Equal(ScreenRiskReason.Consequential, Risk($"key {key}", null));
        Assert.Null(Risk("key cmd+b", null));
        Assert.Null(Risk("key return", null, look: [Archive]));
        Assert.Equal(ScreenRiskReason.Consequential, Risk("key return", null, look: [Archive, Send]));
        Assert.Equal(ScreenRiskReason.Consequential, Risk("key return", null, look: [Reply with { Label = "To" }]));
        Assert.Equal(ScreenRiskReason.Consequential, Risk("key backspace", null, "Finder"));
        Assert.Equal(ScreenRiskReason.Terminal, Risk("key b", null, "iTerm2"));
        Assert.Equal(ScreenRiskReason.Destination, Risk("write \"sam@example.com\"", Reply));
        Assert.Equal(ScreenRiskReason.Destination, Risk("write \"Sam\"", Reply with { Label = "To" }));
        Assert.Equal(ScreenRiskReason.Consequential, Risk("write \"ok\\n\"", Reply, look: [Send]));
        Assert.Null(Risk("write \"Thursday works\"", Reply, look: [Send]));
    }

    // ---- Held keys and buttons ----

    [Fact]
    public void HeldInput_LetsGoOfEverything_AndCountsDoubleClicks()
    {
        var input = new FakeInput();
        var now = 0L;
        var held = new HeldInput(input, () => now);
        held.Press(InputKeys.Find("ShiftLeft")!, true);
        held.Button(0, true);
        held.Button(0, false);
        now += 100;
        held.Button(0, true);
        Assert.True(held.IsHolding);
        held.LetGo();
        Assert.False(held.IsHolding);
        Assert.Equal(["key ShiftLeft down", "button 0 down 1", "button 0 up 1", "button 0 down 2", "key ShiftLeft up", "button 0 up 2"], input.Posted);
        held.LetGo();
        Assert.Equal(6, input.Posted.Count);
    }

    // ---- Running a batch ----

    static async Task<Rig> Driving(bool drive = true)
    {
        var rig = new Rig();
        rig.Elements.CanTellFocus = true;
        rig.Elements.Focus = new ScreenFocus("Pages", 4242, "text field", "Body", false);
        rig.Settings.AssistantToolsWrite = [ScreenTools.SourceId];
        rig.Settings.AssistantScreenDrive = drive;
        rig.Feed.Next = Frame(Laptop, AssistantScreenTests.Pages);
        rig.Elements.Found = [Send, Reply, Archive];
        await rig.Call(ScreenTools.LookTool);
        return rig;
    }

    static Task<object?> Act(Rig rig, string steps) => rig.Call(ScreenTools.ActTool, new() { ["steps"] = steps });

    static string Said(object? result) => result switch
    {
        string text => text,
        IEnumerable<AIContent> parts => String.Join("\n", parts.OfType<TextContent>().Select(t => t.Text)),
        _ => ""
    };

    [Fact]
    public async Task DriveIsOffered_OnlyWithEverythingItNeeds()
    {
        var rig = await Driving();
        Assert.True(rig.Tools.CanDrive);
        Assert.True(rig.Tools.Driving);
        Assert.Contains("real mouse", rig.Tools.Instructions);
        rig.Settings.AssistantScreenDrive = false;
        Assert.Contains("Settings ▸ Assistant ▸ Screen", rig.Tools.Instructions);
        rig.Elements.CanTellFocus = false;
        Assert.False(rig.Tools.CanDrive);
        // Nobody should see their pointer move without the border and the pill.
        Assert.False(new Rig(highlight: false).Tools.CanDrive);
    }

    [Fact]
    public async Task AClick_GlidesThere_Clicks_AndGoesBackWhereThePersonLeftIt()
    {
        var rig = await Driving();
        var said = Said(await Act(rig, "click e4\nkey cmd+b"));

        Assert.Contains("Done", said);
        var moves = rig.Input.Posted.Where(p => p.StartsWith("move", StringComparison.Ordinal)).ToList();
        Assert.Equal(ScreenDrive.GlideMoves + 1, moves.Count);
        Assert.Equal("move 340,112", moves[ScreenDrive.GlideMoves - 1]);
        Assert.Equal("move 50,60", moves[^1]);
        Assert.Contains("button 0 down 1", rig.Input.Posted);
        // cmd is ⌘ on a Mac and Ctrl elsewhere, as the system running the test has it.
        Assert.Contains(OperatingSystem.IsMacOS() ? "key MetaLeft down" : "key ControlLeft down", rig.Input.Posted);
        Assert.Contains("key KeyB down", rig.Input.Posted);
        Assert.Contains("went back", said);
        // The person's hands are watched only while it drives.
        Assert.Empty(rig.Capture.Watching);
        Assert.Contains(rig.Highlight.All, a => a.Caption.Contains("Archive"));
    }

    [Fact]
    public async Task AHover_LeavesThePointerThere_AndSaysWhere()
    {
        var rig = await Driving();
        var said = Said(await Act(rig, "hover e4"));
        Assert.Contains("left at", said);
        Assert.Equal("move 340,112", rig.Input.Posted[^1]);
    }

    [Fact]
    public async Task APasswordField_NotchosOwnWindows_AndHiddenApps_AreNeverUsed()
    {
        var rig = await Driving();
        rig.Elements.Focus = new ScreenFocus("Safari", 9, "secure text field", null, true);
        Assert.Contains("password", Said(await Act(rig, "write \"hunter2\"")));
        rig.Elements.Focus = new ScreenFocus("Pages", 4242, "text field", "Body", false);
        rig.Capture.SecureInput = true;
        Assert.Contains("password", Said(await Act(rig, "key a")));
        rig.Capture.SecureInput = false;
        rig.Elements.Focus = new ScreenFocus("Notcho", Environment.ProcessId, "text field", null, false);
        Assert.Contains("Notcho's own", Said(await Act(rig, "write \"hi\"")));
        rig.Elements.Under = _ => ("Notcho", Environment.ProcessId);
        Assert.Contains("Notcho's own", Said(await Act(rig, "click 400,300 \"notch\"")));
        rig.Settings.AssistantScreenHiddenApps = ["Bank"];
        rig.Elements.Under = _ => ("Bank", 77);
        Assert.Contains("keeps from", Said(await Act(rig, "click 400,300 \"balance\"")));
        rig.Elements.Focus = null;
        Assert.Contains("can't say which control", Said(await Act(rig, "key a")));
        Assert.Empty(rig.Input.Posted);
    }

    [Fact]
    public async Task ARiskyClick_WaitsOnThePill()
    {
        var rig = await Driving();
        rig.Highlight.OnAsk = h => h.Stop();
        var said = Said(await Act(rig, "click 400,300 \"Send now\""));
        Assert.Contains("didn't let", said);
        Assert.DoesNotContain(rig.Input.Posted, p => p.StartsWith("button", StringComparison.Ordinal));
        Assert.Contains(rig.Highlight.All, a => a.Go != null && a.Caption.Contains("Send now"));
    }

    [Fact]
    public async Task ThePersonsOwnHands_PauseIt_AndWhatsHeldIsLetGo()
    {
        var rig = await Driving();
        rig.Input.OnPost = p =>
        {
            if (p == "key ShiftLeft down")
                rig.Capture.Touch();
        };
        var said = Said(await Act(rig, "hold shift\nclick e4"));
        Assert.Contains("started using the keyboard or mouse", said);
        Assert.DoesNotContain(rig.Input.Posted, p => p.StartsWith("button", StringComparison.Ordinal));
        Assert.Equal("key ShiftLeft up", rig.Input.Posted[^1]);
    }

    [Fact]
    public async Task NotchosOwnEsc_NeverStopsIt_ButThePersonsTwiceDoes()
    {
        var rig = await Driving();
        var stopped = 0;
        rig.Task.Stopped += (_, _) => stopped++;
        // Posted keys come back through the key watch marked, or where the head can't mark them, as said beforehand.
        rig.Input.OnPost = p =>
        {
            if (p == "key Escape down")
            {
                rig.Keys.Type("Escape", posted: true);
                rig.Keys.Type("Escape");
            }
        };
        var said = Said(await Act(rig, "key esc 2\nclick e4"));
        Assert.Equal(0, stopped);
        Assert.Contains("Done", said);

        rig = await Driving();
        rig.Task.Stopped += (_, _) => stopped++;
        rig.Input.OnPost = p =>
        {
            if (p == "key ShiftLeft down")
            {
                rig.Keys.Type("Escape");
                rig.Keys.Type("Escape");
            }
        };
        Said(await Act(rig, "hold shift\nclick e4\nclick e4"));
        Assert.Equal(1, stopped);
        Assert.DoesNotContain(rig.Input.Posted, p => p.StartsWith("button", StringComparison.Ordinal));
        Assert.Equal("key ShiftLeft up", rig.Input.Posted[^1]);
    }

    [Fact]
    public async Task ADryRun_PostsNothing_AndShowsTheKeysAndTheDrag()
    {
        var rig = await Driving();
        rig.Settings.AssistantScreenDryRun = true;
        var said = Said(await Act(rig, "click e4\ndrag 100,200 to 400,200 \"slider\"\nkey cmd+b"));
        Assert.Contains("Dry run", said);
        Assert.Empty(rig.Input.Posted);
        Assert.Single(rig.Drawing.Keys);
        Assert.Contains(rig.Drawing.Sketched, s => s.Tool == DrawTool.Arrow);
    }

    [Fact]
    public void TheGlide_EasesIn_AndKeysAreNamedAsTheWatchNamesThem()
    {
        Assert.Equal(0, ScreenDrive.Ease(0));
        Assert.Equal(1, ScreenDrive.Ease(1));
        Assert.True(ScreenDrive.Ease(0.5) > 0.5);
        Assert.Equal("Return", ScreenDrive.StrokeName("Enter"));
        Assert.Equal("T", ScreenDrive.StrokeName("KeyT"));
        Assert.Equal("Escape", ScreenDrive.StrokeName("Escape"));
    }
}

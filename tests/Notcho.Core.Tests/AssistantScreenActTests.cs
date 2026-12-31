using Microsoft.Extensions.AI;
using Notcho.Platform;
using Notcho.Screen;
using static Notcho.Core.Tests.AssistantScreenTests;

namespace Notcho.Core.Tests;

/// <summary>
/// The Assistant acting on the screen through apps' own controls, never the mouse or the keyboard: the steps read from a
/// batch (and anything mouse- or key-shaped refused), which steps wait for the person and why, the batch run through the
/// controls in order, the pill's countdown with Cancel and Now, the person's own hands and Esc pressed twice stopping it, a
/// password field never typed into, a dry run doing nothing, apps kept from it, and opening apps.
/// </summary>
public sealed class AssistantScreenActTests
{
    static readonly ScreenElement Send = new("e1", "button", "Send", null, new CaptureRect(200, 100, 80, 24), false, true);
    static readonly ScreenElement Reply = new("e2", "text field", "Message", "", new CaptureRect(200, 140, 400, 80), false, true);
    static readonly ScreenElement Password = new("e3", "secure text field", null, null, new CaptureRect(200, 240, 200, 24), true, true);
    static readonly ScreenElement Archive = new("e4", "button", "Archive", null, new CaptureRect(300, 100, 80, 24), false, true);

    static IReadOnlyList<ScreenStep> Steps(params string[] lines)
    {
        var (steps, problem) = ScreenSteps.Parse(lines);
        Assert.Null(problem);
        return steps;
    }

    static string? Problem(params string[] lines) => ScreenSteps.Parse(lines).Problem;

    // ---- Reading a batch ----

    [Fact]
    public void ABatchIsLinesOfSteps_OnControlsByTheirIds()
    {
        var steps = Steps("1. type e7 \"Thursday works\"\n- press E12", "pick e5 “Large”", "scroll down 3", "scroll e3 up", "show e30", "increase e9 2", "decrease e9", "menu e4", "focus e7", "wait 500ms");
        Assert.Equal(
            [ScreenStepKind.Type, ScreenStepKind.Press, ScreenStepKind.Pick, ScreenStepKind.Scroll, ScreenStepKind.Scroll, ScreenStepKind.Show,
             ScreenStepKind.Increase, ScreenStepKind.Decrease, ScreenStepKind.Menu, ScreenStepKind.Focus, ScreenStepKind.Wait],
            steps.Select(s => s.Kind));
        Assert.Equal("Thursday works", steps[0].Text);
        Assert.Equal("e12", steps[1].Element);
        Assert.Equal("Large", steps[2].Text);
        Assert.Equal((null, ScrollDirection.Down, 3), (steps[3].Element, steps[3].Direction, steps[3].Amount));
        Assert.Equal(("e3", ScrollDirection.Up, 1), (steps[4].Element, steps[4].Direction, steps[4].Amount));
        Assert.Equal(2, steps[6].Amount);
        Assert.Equal(TimeSpan.FromMilliseconds(500), steps[10].Wait);
        Assert.Equal(new ScreenAction(ScreenActionKind.SetText, "Thursday works"), steps[0].Action);
        Assert.Null(steps[10].Action);
    }

    [Fact]
    public void TypingEmptiesAField_AndUnquotedTextIsTheRestOfTheLine()
    {
        Assert.Equal("", Steps("type e2 \"\"")[0].Text);
        Assert.Equal("see you then", Steps("type e2 see you then")[0].Text);
    }

    [Fact]
    public void WaitsAreCut_AndScrollsAndSteppersKeptWithinReason()
    {
        Assert.Equal(ScreenSteps.LongestWait, Steps("wait 30s")[0].Wait);
        Assert.Equal(10, Steps("scroll down 99")[0].Amount);
        Assert.Equal(20, Steps("increase e1 500")[0].Amount);
    }

    [Theory]
    [InlineData("click 812,340")]
    [InlineData("key cmd+t")]
    [InlineData("double e4")]
    [InlineData("drag 100,200 to 400,200")]
    [InlineData("right e4")]
    public void TheMouseAndTheKeyboard_AreNeverUsed(string line)
    {
        var problem = Problem(line);
        Assert.NotNull(problem);
        Assert.Contains("Step 1", problem);
    }

    [Fact]
    public void ALineThatCantBeRead_StopsTheBatchBeforeAnythingRuns()
    {
        var (steps, problem) = ScreenSteps.Parse(["press e1", "fly e2"]);
        Assert.Empty(steps);
        Assert.Contains("Step 2", problem);
        Assert.NotNull(Problem("press"));
        Assert.NotNull(Problem("pick e5"));
        Assert.NotNull(Problem("scroll sideways"));
        Assert.NotNull(Problem(""));
        Assert.NotNull(Problem(Enumerable.Repeat("press e1", ScreenSteps.MostSteps + 1).ToArray()));
    }

    // ---- What waits for the person ----

    static ScreenRiskReason? Risk(string line, ScreenElement? element, string app = "Mail") => ScreenRisk.Of(Steps(line)[0], element, app);

    [Fact]
    public void PressingWhatSendsDeletesOrPays_WaitsForThePerson_InEveryLanguage()
    {
        Assert.Equal(ScreenRiskReason.Consequential, Risk("press e1", Send));
        Assert.Null(Risk("press e4", Archive));
        foreach (var label in new[] { "Envoyer", "Supprimer", "Répondre à tous", "Enviar", "Eliminar", "Pagar ahora", "Buy now", "Move to Trash", "Install" })
            Assert.Equal(ScreenRiskReason.Consequential, Risk("press e1", Send with { Label = label }));
        // Whole words only: "Sent" and "Resend" aren't "send"; "Ordering" isn't "order".
        Assert.Null(Risk("press e1", Send with { Label = "Sent" }));
        Assert.Null(Risk("press e1", Send with { Label = "Resend code" }));
        Assert.Equal(ScreenRiskReason.Consequential, Risk("pick e5 \"Delete\"", Archive));
    }

    [Fact]
    public void ATerminalOrTheSystemsSettings_WaitForThePerson_ButOnlyForChanges()
    {
        Assert.Equal(ScreenRiskReason.Terminal, Risk("press e4", Archive, "Terminal"));
        Assert.Equal(ScreenRiskReason.Terminal, Risk("type e2 \"ls\"", Reply, "Windows PowerShell"));
        Assert.Equal(ScreenRiskReason.SystemSettings, Risk("press e4", Archive, "System Settings"));
        Assert.Equal(ScreenRiskReason.SystemSettings, Risk("increase e4", Archive, "Réglages Système"));
        Assert.Null(Risk("scroll down", null, "System Settings"));
        Assert.Null(Risk("focus e2", Reply, "Terminal"));
    }

    [Fact]
    public void TypingWhereSomethingGoes_WaitsForThePerson()
    {
        Assert.Equal(ScreenRiskReason.Destination, Risk("type e2 \"sam@example.com\"", Reply with { Label = "To" }));
        Assert.Equal(ScreenRiskReason.Destination, Risk("type e2 \"Sam\"", Reply with { Label = "Destinataire" }));
        Assert.Equal(ScreenRiskReason.Destination, Risk("type e2 \"see https://example.com/x\"", Reply));
        Assert.Equal(ScreenRiskReason.Destination, Risk("type e2 \"write to sam@example.com\"", Reply));
        Assert.Null(Risk("type e2 \"Thursday works\"", Reply));
    }

    // ---- Running a batch ----

    static async Task<Rig> Looked(bool write = true, bool highlight = true)
    {
        var rig = new Rig(highlight: highlight);
        rig.Feed.Next = Frame(Laptop, AssistantScreenTests.Pages);
        rig.Elements.Found = [Send, Reply, Password, Archive];
        if (write)
            rig.Settings.AssistantToolsWrite = [ScreenTools.SourceId];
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
    public void ActingIsGiven_OnlyWithChangesAllowed_AndWhereTheHeadCanAct()
    {
        var rig = new Rig();
        Assert.True(rig.Tools.HasWriteTools);
        Assert.DoesNotContain(rig.Tools.GetTools(write: false), t => t.Name == ScreenTools.ActTool);
        Assert.Equal([ScreenTools.ActTool, ScreenTools.OpenTool], rig.Tools.GetTools(write: true).Select(t => t.Name).Where(n => n is ScreenTools.ActTool or ScreenTools.OpenTool));
        Assert.Contains(rig.Tools.Describe(), i => i.Name == ScreenTools.ActTool && i.Writes);

        rig.Elements.CanAct = false;
        Assert.DoesNotContain(rig.Tools.GetTools(write: true), t => t.Name == ScreenTools.ActTool);
    }

    [Fact]
    public async Task ABatch_NeedsALookFirst()
    {
        var rig = new Rig();
        Assert.Contains("screen_look", Said(await Act(rig, "press e4")));
        Assert.Empty(rig.Elements.Acted);
    }

    [Fact]
    public async Task ABatch_RunsItsStepsThroughTheControls_InOrder_ThenLooksAgain()
    {
        var rig = await Looked();
        var looks = rig.Feed.Looks;

        var said = Said(await Act(rig, "type e2 \"Thursday works\"\npress e4\nscroll down 2"));

        Assert.Equal(
            [("e2", new ScreenAction(ScreenActionKind.SetText, "Thursday works")), ("e4", new ScreenAction(ScreenActionKind.Press)), (null, new ScreenAction(ScreenActionKind.Scroll, null, ScrollDirection.Down, 2))],
            rig.Elements.Acted);
        Assert.Contains("Done", said);
        Assert.Equal(looks + 1, rig.Feed.Looks);
        Assert.Contains(rig.Highlight.All, a => a.State == HighlightState.Acting && a.Caption.Contains("Archive"));
        // Each control acted on is shown where it is.
        Assert.Equal(2, rig.Drawing.Pointed.Count);
        // Esc is watched only while it acts.
        Assert.Empty(rig.Keys.WatchingAll);
    }

    [Fact]
    public async Task AStepThatFails_StopsTheBatch_SayingWhatWasDone()
    {
        var rig = await Looked();
        rig.Elements.Fails["e4"] = "e4 can't be pressed.";
        var said = Said(await Act(rig, "type e2 \"hi\"\npress e4\nscroll down"));
        Assert.Equal(2, rig.Elements.Acted.Count);
        Assert.Contains("type e2", said);
        Assert.Contains("can't be pressed", said);
        Assert.Contains("e99", Said(await Act(rig, "press e99")));
    }

    [Fact]
    public async Task APasswordField_IsNeverTypedInto()
    {
        var rig = await Looked();
        Assert.Contains("password", Said(await Act(rig, "type e3 \"hunter2\"")));
        Assert.Empty(rig.Elements.Acted);
    }

    [Fact]
    public async Task ARiskyStep_WaitsOnThePill_AndNowLetsItGo()
    {
        var rig = await Looked();
        rig.Highlight.OnAsk = h => h.Go();

        await Act(rig, "type e2 \"Thursday works\"\npress e1");

        Assert.Equal(["e2", "e1"], rig.Elements.Acted.Select(a => a.Id));
        var asked = rig.Highlight.All.First(a => a.Go != null);
        Assert.Equal(HighlightState.Waiting, asked.State);
        Assert.Contains("Send", asked.Caption);
        Assert.Equal(("Cancel", "Now"), (asked.Stop, asked.Go));
    }

    [Fact]
    public async Task CancelOnThePill_StopsThatStepAndTheRest_WithoutStoppingTheTurn()
    {
        var rig = await Looked();
        rig.Highlight.OnAsk = h => h.Stop();

        var said = Said(await Act(rig, "type e2 \"hi\"\npress e1\npress e4"));

        Assert.Equal(["e2"], rig.Elements.Acted.Select(a => a.Id));
        Assert.Contains("didn't let step 2", said);
        // The look is still there: Cancel isn't Stop.
        Assert.NotNull(rig.Task.Frame);
    }

    [Fact]
    public async Task TheCountdownRunningOut_LetsTheStepGo()
    {
        var rig = await Looked();
        rig.Settings.AssistantScreenConfirmSeconds = 1;
        await Act(rig, "press e1");
        Assert.Equal(["e1"], rig.Elements.Acted.Select(a => a.Id));
        Assert.Contains(rig.Highlight.All, a => a.State == HighlightState.Waiting && a.Caption.EndsWith("1"));
    }

    [Fact]
    public async Task WithoutAHighlight_ARiskyStepIsntTaken_WhenThereIsNobodyToAsk()
    {
        var rig = await Looked(highlight: false);
        var said = Said(await Act(rig, "press e1"));
        Assert.Empty(rig.Elements.Acted);
        Assert.Contains("didn't let", said);
    }

    [Fact]
    public async Task ThePersonUsingTheComputer_StopsItBeforeTheNextStep()
    {
        var rig = await Looked();
        rig.Elements.OnAct = _ => rig.Idle.Quiet = TimeSpan.Zero;

        var said = Said(await Act(rig, "press e4\nscroll down\nscroll down"));

        Assert.Single(rig.Elements.Acted);
        Assert.Contains("started using the keyboard or mouse", said);
        Assert.Equal(HighlightState.Paused, rig.Highlight.All[^1].State);
    }

    [Fact]
    public async Task AKeyTypedWhileItActs_IsThePerson_AndEscTwiceStopsEverything()
    {
        var rig = await Looked();
        rig.Elements.OnAct = _ => rig.Keys.Type("A");
        Assert.Contains("keyboard or mouse", Said(await Act(rig, "press e4\npress e4")));

        rig = await Looked();
        var stopped = 0;
        rig.Task.Stopped += (_, _) => stopped++;
        rig.Elements.OnAct = _ =>
        {
            rig.Keys.Type("Escape");
            rig.Keys.Type("Escape");
        };
        Said(await Act(rig, "press e4\npress e4"));
        Assert.Equal(1, stopped);
        Assert.Single(rig.Elements.Acted);

        // Esc once, or Esc while it isn't acting, stops nothing.
        rig = await Looked();
        rig.Task.Stopped += (_, _) => stopped++;
        rig.Keys.Type("Escape");
        rig.Keys.Type("Escape");
        Assert.Equal(1, stopped);
    }

    [Fact]
    public async Task ADryRun_ShowsWhereItWouldAct_AndDoesNothing()
    {
        var rig = await Looked();
        rig.Settings.AssistantScreenDryRun = true;
        var said = Said(await Act(rig, "type e2 \"hi\"\npress e1"));
        Assert.Empty(rig.Elements.Acted);
        Assert.Contains("Dry run", said);
        // Nothing waits for the person, as nothing's done.
        Assert.DoesNotContain(rig.Highlight.All, a => a.Go != null);
        Assert.Equal(2, rig.Drawing.Pointed.Count);
    }

    // ---- Apps kept from it, opening ----

    [Fact]
    public async Task AnAppKeptFromIt_IsLeftOutOfThePicture_AndItsControlsNeverRead()
    {
        var rig = new Rig();
        rig.Settings.AssistantScreenHiddenApps = ["pages"];
        rig.Feed.Next = Frame(Laptop, AssistantScreenTests.Pages);
        await rig.Call(ScreenTools.LookTool);
        Assert.Equal(["pages"], rig.Feed.Hidden);
        Assert.Null(rig.Elements.AskedFor);
        Assert.Contains("keeps", Said(await rig.Call(ScreenTools.OpenTool, new() { ["target"] = "Pages" })));
        Assert.Empty(rig.Launcher.Opened);
    }

    [Fact]
    public async Task WithoutAWindowInThePicture_TheControlsAreTheActiveWindows()
    {
        var rig = new Rig();
        rig.Feed.Next = Frame(Laptop);
        rig.Elements.Front = ("Text Editor", 77);
        rig.Elements.Found = [Send with { Frame = default }];
        var said = Said(await rig.Call(ScreenTools.LookTool));
        Assert.Equal(77, rig.Elements.AskedFor);
        // Listed without a place, to be used by its id.
        Assert.Contains("\"Send\"", said);
        Assert.DoesNotContain("\"x\"", said);
        Assert.Contains("can't be pointed at", Said(await rig.Call(ScreenTools.PointTool, new() { ["element"] = "e1" })));
    }

    [Fact]
    public async Task OpeningAnApp_GoesThroughTheLauncher()
    {
        var rig = new Rig();
        Assert.Contains("Opened", Said(await rig.Call(ScreenTools.OpenTool, new() { ["target"] = "Safari" })));
        Assert.Equal(["Safari"], rig.Launcher.Opened);
    }

    // ---- The checker, the colour, the countdown's bounds ----

    [Theory]
    [InlineData("Yes.", true)]
    [InlineData("yes, the reply was typed", true)]
    [InlineData("No", false)]
    [InlineData("Oui", true)]
    [InlineData("I can't tell", null)]
    [InlineData("", null)]
    public void TheCheckersAnswer_IsReadAsAYesOrANo(string answer, bool? expected) => Assert.Equal(expected, ScreenChecker.Read(answer));

    [Fact]
    public void TheColour_IsTheOnePicked_ThePurpleOtherwise_AndTheCountdownStaysInBounds()
    {
        var settings = AssistantScreenTests.Settings();
        Assert.Equal(ScreenColours.All[0].Colour, ScreenColours.Of(settings.AssistantScreenColour));
        settings.AssistantScreenColour = "green";
        Assert.Equal(ScreenColours.All.Single(c => c.Name == "green").Colour, ScreenColours.Of(settings.AssistantScreenColour));
        Assert.Equal(ScreenColours.All[0].Colour, ScreenColours.Of("mauve"));

        Assert.Equal(ScreenGate.DefaultCountdown, settings.AssistantScreenConfirmSeconds);
        settings.AssistantScreenConfirmSeconds = 99;
        Assert.Equal(ScreenGate.LongestCountdown, settings.AssistantScreenConfirmSeconds);
        Assert.Equal("Send?  3", ScreenGate.Caption("Send?", 3));
        Assert.Equal("Send?", ScreenGate.Caption("Send?", 0));
    }
}

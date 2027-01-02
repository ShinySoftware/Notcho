using System.Text.Json;
using Microsoft.Extensions.AI;
using Notcho.Platform;
using Notcho.Screen;
using static Notcho.Core.Tests.AssistantScreenTests;

namespace Notcho.Core.Tests;

/// <summary>
/// Claude's computer use actions as the Screen's own steps: each member read into the steps <c>screen_act</c> would run
/// (modifiers held round a click, a held key let go, a triple-click, waits kept short), the tool offered only with
/// Drive on and a service that takes it, a screenshot a look, the pointer staying where the model put it, what waits for
/// the person waiting the same, and a failed action stopping the rest of its batch with the toolset's own words.
/// </summary>
public sealed class ComputerUseTests
{
    static Dictionary<string, object?> Input(string json) => JsonDocument.Parse(json).RootElement.EnumerateObject()
        .ToDictionary(p => p.Name, p => (object?)p.Value.Clone());

    static IReadOnlyList<ScreenStep> Steps(string action, string json, DrawPoint? pointer = null, bool mac = true)
    {
        var call = ComputerUseSteps.From(action, Input(json), pointer, mac);
        Assert.Null(call.Problem);
        Assert.Equal(ComputerCallKind.Steps, call.Kind);
        return call.Steps;
    }

    [Fact]
    public void EachAction_IsTheStepsScreenActWouldRun()
    {
        var click = Assert.Single(Steps("left_click", """{"coordinate":[500,400]}"""));
        Assert.Equal((ScreenStepKind.Click, new DrawPoint(500, 400)), (click.Kind, click.At!.Value));
        Assert.Equal(new DrawPoint(7, 8), Steps("right_click", "{}", new DrawPoint(7, 8))[0].At);
        Assert.Equal((ScreenStepKind.DoubleClick, 3), (Steps("triple_click", """{"coordinate":[1,2]}""")[0].Kind, Steps("triple_click", """{"coordinate":[1,2]}""")[0].Amount));
        Assert.Equal(ScreenStepKind.Hover, Steps("mouse_move", """{"coordinate":[1,2]}""")[0].Kind);
        var drag = Steps("left_click_drag", """{"start_coordinate":[1,2],"coordinate":[30,40]}""")[0];
        Assert.Equal((new DrawPoint(1, 2), new DrawPoint(30, 40)), (drag.At!.Value, drag.To!.Value));
        var scroll = Steps("scroll", """{"coordinate":[5,6],"scroll_direction":"up","scroll_amount":4}""")[0];
        Assert.Equal((ScreenStepKind.ScrollAt, ScrollDirection.Up, 4), (scroll.Kind, scroll.Direction, scroll.Amount));
        Assert.Equal("Thursday", Steps("type", """{"text":"Thursday"}""")[0].Text);
        var key = Steps("key", """{"text":"ctrl+s","repeat":2}""")[0];
        Assert.Equal(("ctrl+KeyS", 2), (String.Join("+", key.Combo!.Modifiers.Append(key.Combo.Code)), key.Amount));
        Assert.Equal("Enter", Steps("key", """{"text":"Return"}""")[0].Combo!.Code);
        Assert.Equal("meta+Tab", Written(Steps("key", """{"text":"super+Tab"}""")[0]));
        Assert.Equal("meta+KeyT", Written(Steps("key", """{"text":"cmd+t"}""", mac: true)[0]));
        Assert.Equal("ctrl+KeyT", Written(Steps("key", """{"text":"cmd+t"}""", mac: false)[0]));
        Assert.Equal(TimeSpan.FromSeconds(2), Steps("wait", """{"duration":2}""")[0].Wait);
        Assert.Equal(ComputerUseSteps.LongestWait, Steps("wait", """{"duration":300}""")[0].Wait);
        Assert.Equal(ComputerCallKind.Look, ComputerUseSteps.From("screenshot", Input("{}"), null, true).Kind);
        Assert.Equal(ComputerCallKind.Pointer, ComputerUseSteps.From("cursor_position", Input("{}"), null, true).Kind);
    }

    static string Written(ScreenStep step) => String.Join("+", step.Combo!.Modifiers.Append(step.Combo.Code));

    [Fact]
    public void Modifiers_AreHeldRoundTheClick_AndAHeldKeyIsLetGo()
    {
        var steps = Steps("left_click", """{"coordinate":[5,5],"text":"shift+ctrl"}""");
        Assert.Equal([ScreenStepKind.Hold, ScreenStepKind.Hold, ScreenStepKind.Click, ScreenStepKind.LetGo, ScreenStepKind.LetGo], steps.Select(s => s.Kind));
        Assert.Equal(["ShiftLeft", "ControlLeft", "ControlLeft", "ShiftLeft"], steps.Where(s => s.Combo != null).Select(s => s.Combo!.Code));
        var held = Steps("hold_key", """{"text":"shift","duration":1}""");
        Assert.Equal([ScreenStepKind.Hold, ScreenStepKind.Wait, ScreenStepKind.LetGo], held.Select(s => s.Kind));
    }

    [Theory]
    [InlineData("left_click", "{}")]
    [InlineData("left_click", """{"coordinate":[1,2],"text":"q"}""")]
    [InlineData("left_click_drag", """{"coordinate":[1,2]}""")]
    [InlineData("scroll", """{"coordinate":[1,2],"scroll_direction":"sideways"}""")]
    [InlineData("key", """{"text":"nope"}""")]
    [InlineData("type", """{"text":""}""")]
    [InlineData("zoom", """{"region":[0,0,10,10]}""")]
    [InlineData("left_mouse_down", "{}")]
    [InlineData("teleport", "{}")]
    public void WhatCantBeDone_SaysWhy(string action, string json) => Assert.NotNull(ComputerUseSteps.From(action, Input(json), null, true).Problem);

    // ---- The tool ----

    static async Task<Rig> Driving()
    {
        var rig = new Rig();
        rig.Elements.CanTellFocus = true;
        rig.Elements.Focus = new ScreenFocus("Pages", 4242, "text field", "Body", false);
        rig.Settings.AssistantToolsWrite = [ScreenTools.SourceId];
        rig.Settings.AssistantScreenDrive = true;
        rig.Chats.TakesComputerUse = true;
        rig.Feed.Next = Frame(Laptop, AssistantScreenTests.Pages);
        rig.Elements.Found = [new("e1", "button", "Send", null, new CaptureRect(200, 100, 80, 24), false, true)];
        await rig.Call(ScreenTools.LookTool);
        return rig;
    }

    static Task<object?> Act(Rig rig, string action, string input = "{}", string batch = "msg_1")
    {
        var args = Input(input);
        args[ComputerUseSteps.ActionArgument] = action;
        args[ComputerUseSteps.BatchArgument] = batch;
        return rig.Call(ComputerUseSteps.ToolName, args);
    }

    [Fact]
    public async Task TheToolsetIsOffered_OnlyWithDrive_AndAServiceThatTakesIt()
    {
        var rig = await Driving();
        Assert.Contains(rig.Tools.GetTools(write: true), t => t.Name == ComputerUseSteps.ToolName);
        Assert.Contains("computer actions", rig.Tools.Instructions);
        Assert.Contains(rig.Tools.Describe(), i => i.Name == ComputerUseSteps.ToolName && i.Writes);
        rig.Chats.TakesComputerUse = false;
        Assert.DoesNotContain(rig.Tools.GetTools(write: true), t => t.Name == ComputerUseSteps.ToolName);
        rig.Chats.TakesComputerUse = true;
        rig.Settings.AssistantScreenDrive = false;
        Assert.DoesNotContain(rig.Tools.GetTools(write: true), t => t.Name == ComputerUseSteps.ToolName);
        Assert.DoesNotContain(rig.Tools.GetTools(write: false), t => t.Name == ComputerUseSteps.ToolName);
    }

    [Fact]
    public async Task AScreenshot_IsALook_AndAClick_LeavesThePointerThere()
    {
        var rig = await Driving();
        var look = await Act(rig, "screenshot");
        Assert.Contains(Assert.IsAssignableFrom<IEnumerable<AIContent>>(look), c => c is DataContent);

        Assert.Equal("OK", await Act(rig, "left_click", """{"coordinate":[640,240]}"""));
        Assert.Contains("button 0 down 1", rig.Input.Posted);
        // The model keeps track of the pointer: it isn't put back between its actions.
        Assert.StartsWith("button 0 up", rig.Input.Posted[^1], StringComparison.Ordinal);
        var at = Assert.IsType<string>(await Act(rig, "cursor_position"));
        Assert.Matches(@"^\[\d+, \d+\]$", at);
    }

    [Fact]
    public async Task ARiskyClick_WaitsForThePerson_AndAFailureStopsTheRestOfItsBatch()
    {
        var rig = await Driving();
        rig.Highlight.OnAsk = h => h.Stop();
        // The control at the place says what it is: Send waits.
        var (x, y) = ScreenMap.ToPicture(rig.Task.Frame!, new DrawPoint(240, 112));
        var refused = Assert.IsType<string>(await Act(rig, "left_click", $$"""{"coordinate":[{{Math.Round(x)}},{{Math.Round(y)}}]}"""));
        Assert.StartsWith("Error:", refused, StringComparison.Ordinal);
        Assert.DoesNotContain(rig.Input.Posted, p => p.StartsWith("button", StringComparison.Ordinal));
        Assert.Equal(ComputerUseSteps.NotExecuted, await Act(rig, "type", """{"text":"hi"}"""));
        // A new reply starts afresh.
        Assert.Equal("OK", await Act(rig, "type", """{"text":"hi"}""", batch: "msg_2"));
    }

    [Fact]
    public async Task APasswordField_IsNeverTypedInto()
    {
        var rig = await Driving();
        rig.Elements.Focus = new ScreenFocus("Safari", 9, "secure text field", null, true);
        var said = Assert.IsType<string>(await Act(rig, "type", """{"text":"hunter2"}"""));
        Assert.StartsWith("Error:", said, StringComparison.Ordinal);
        Assert.Contains("password", said);
        Assert.Empty(rig.Input.Posted);
    }

    [Fact]
    public async Task ADryRun_PostsNothing()
    {
        var rig = await Driving();
        rig.Settings.AssistantScreenDryRun = true;
        Assert.StartsWith("OK", Assert.IsType<string>(await Act(rig, "key", """{"text":"ctrl+b"}""")), StringComparison.Ordinal);
        Assert.Empty(rig.Input.Posted);
        Assert.Single(rig.Drawing.Keys);
    }
}

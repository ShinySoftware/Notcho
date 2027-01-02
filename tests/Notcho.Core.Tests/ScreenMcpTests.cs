using System.Text.Json;
using ModelContextProtocol.Protocol;
using Notcho.Screen;
using static Notcho.Core.Tests.AssistantScreenTests;

namespace Notcho.Core.Tests;

/// <summary>
/// The Screen's MCP server for coding agents: the Assistant's own tools under its own rules (nothing while Screen is off,
/// the acting ones only with Allow changes, Never left out, Claude's computer actions never), a look's picture as an
/// image, the look ended once the agent goes quiet, and no request in without the token or with a browser's Origin.
/// </summary>
public sealed class ScreenMcpTests
{
    readonly Microsoft.Extensions.Time.Testing.FakeTimeProvider Clock = TestClock.Fixed();

    (Rig Rig, ScreenMcpTools Mcp) Served(bool on = true, bool write = false)
    {
        var rig = new Rig();
        rig.Settings.AssistantToolsOn = on ? [ScreenTools.SourceId] : [];
        rig.Settings.AssistantToolsWrite = write ? [ScreenTools.SourceId] : [];
        rig.Feed.Next = Frame(Laptop, AssistantScreenTests.Pages);
        return (rig, new ScreenMcpTools(rig.Tools, rig.Task, rig.Settings, time: this.Clock));
    }

    [Fact]
    public void WhileScreenIsOff_NothingIsGiven() => Assert.Empty(this.Served(on: false).Mcp.List());

    [Fact]
    public void TheAssistantsTools_UnderItsRules()
    {
        var reading = this.Served().Mcp.List().Select(t => t.Name).ToList();
        Assert.Contains(ScreenTools.LookTool, reading);
        Assert.DoesNotContain(ScreenTools.ActTool, reading);

        var (rig, mcp) = this.Served(write: true);
        var acting = mcp.List().Select(t => t.Name).ToList();
        Assert.Contains(ScreenTools.ActTool, acting);
        Assert.DoesNotContain(ComputerUseSteps.ToolName, acting);

        rig.Settings.AssistantToolChoices = [ScreenTools.ActTool + "|Never"];
        Assert.DoesNotContain(ScreenTools.ActTool, mcp.List().Select(t => t.Name));
    }

    [Fact]
    public async Task ALook_IsTextAndAPicture_AndEndsWhenTheAgentGoesQuiet()
    {
        var (rig, mcp) = this.Served();
        var result = await mcp.CallAsync(ScreenTools.LookTool, null, TestContext.Current.CancellationToken);
        Assert.NotEqual(true, result.IsError);
        Assert.Contains(result.Content, c => c is TextContentBlock);
        Assert.Contains(result.Content, c => c is ImageContentBlock { MimeType: "image/jpeg" });
        Assert.True(rig.Task.IsWorking);

        this.Clock.Advance(ScreenMcpTools.Idle + TimeSpan.FromSeconds(1));
        Assert.False(rig.Task.IsWorking);
    }

    [Fact]
    public async Task AToolNotGiven_IsRefusedByName()
    {
        var (_, mcp) = this.Served();
        var args = new Dictionary<string, JsonElement> { ["steps"] = JsonSerializer.SerializeToElement("press e1") };
        var result = await mcp.CallAsync(ScreenTools.ActTool, args, TestContext.Current.CancellationToken);
        Assert.True(result.IsError);
        Assert.Contains(ScreenTools.ActTool, Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
    }

    [Theory]
    [InlineData("Bearer secret", null, true)]
    [InlineData("bearer secret", null, true)]
    [InlineData("Bearer wrong", null, false)]
    [InlineData(null, null, false)]
    [InlineData("Bearer secret", "https://example.com", false)]
    public void OnlyWithTheToken_AndNeverFromAPage(string? authorization, string? origin, bool allowed)
    {
        string? Header(string name) => name switch { "Authorization" => authorization, "Origin" => origin, _ => null };
        Assert.Equal(allowed, ScreenMcpServer.Allowed(Header, "secret"));
    }
}

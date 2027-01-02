using Microsoft.Extensions.AI;
using Microsoft.Extensions.Time.Testing;
using Notcho.Platform;
using Notcho.Screen;
using static Notcho.Core.Tests.AssistantScreenTests;

namespace Notcho.Core.Tests;

/// <summary>
/// The Screen working live: whether the screen changed (<see cref="FrameDiff"/>), a spoken request started at the first
/// pause with what's said after it kept for the turn (<see cref="EarlyPhrase"/>, <see cref="ScreenTalk"/>), a batch that
/// only moves about while the person talks and stops for a change of course, and Claude's actions given what they did
/// when the screen moved.
/// </summary>
public sealed class AssistantScreenLiveTests
{
    // ---- FrameDiff ----

    static byte[] Picture(int width, int height, Func<int, int, byte> grey)
    {
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var at = (y * width + x) * 4;
                var g = grey(x, y);
                pixels[at] = g;
                pixels[at + 1] = g;
                pixels[at + 2] = g;
                pixels[at + 3] = 255;
            }
        }
        return pixels;
    }

    [Fact]
    public void AThumbnail_IsEachCellsAverageGrey()
    {
        // Left half black, right half white: 16 columns of each.
        var thumb = FrameDiff.Thumbnail(Picture(320, 180, (x, _) => x < 160 ? (byte)0 : (byte)255), 320, 180, 320 * 4);
        Assert.Equal(FrameDiff.Columns * FrameDiff.Rows, thumb.Length);
        Assert.Equal(0, thumb[0]);
        Assert.Equal(255, thumb[FrameDiff.Columns - 1]);
        Assert.Equal(0, thumb[(FrameDiff.Rows - 1) * FrameDiff.Columns + 15]);
        Assert.Equal(255, thumb[(FrameDiff.Rows - 1) * FrameDiff.Columns + 16]);
        // A picture smaller than the thumbnail still gives every cell a grey.
        Assert.All(FrameDiff.Thumbnail(Picture(4, 3, (_, _) => 90), 4, 3, 16), g => Assert.Equal(90, g));
        Assert.Throws<ArgumentException>(() => FrameDiff.Thumbnail(new byte[10], 4, 3, 16));
    }

    [Fact]
    public void ACaretBlinking_IsntAChange_ButAMenuOpening_Is()
    {
        var page = Picture(1440, 810, (_, _) => 240);
        var caret = Picture(1440, 810, (x, y) => x is >= 700 and < 702 && y is >= 400 and < 420 ? (byte)0 : (byte)240);
        var menu = Picture(1440, 810, (x, y) => x is >= 100 and < 400 && y is >= 50 and < 400 ? (byte)60 : (byte)240);
        var before = FrameDiff.Thumbnail(page, 1440, 810, 1440 * 4);
        Assert.False(FrameDiff.Changed(before, FrameDiff.Thumbnail(page, 1440, 810, 1440 * 4)));
        Assert.False(FrameDiff.Changed(before, FrameDiff.Thumbnail(caret, 1440, 810, 1440 * 4)));
        Assert.True(FrameDiff.Changed(before, FrameDiff.Thumbnail(menu, 1440, 810, 1440 * 4)));
        Assert.True(FrameDiff.Changed(null, before));
        Assert.Equal(FrameDiff.Columns * FrameDiff.Rows, FrameDiff.Difference(before, new byte[3]));
    }

    // ---- The first pause ----

    sealed class Said
    {
        public List<(string Text, bool Final)> Forwarded { get; } = [];
        public void Add(string text, bool final) => this.Forwarded.Add((text, final));
    }

    [Fact]
    public void AStillPhrase_IsHandedOnAtThePause_AndWhatsSaidAfterIsTheTurns()
    {
        var clock = TestClock.Fixed();
        var said = new Said();
        var talk = new ScreenTalk(time: clock);
        using var phrase = new EarlyPhrase(said.Add, TimeSpan.FromMilliseconds(600), talk, clock);

        phrase.Heard("make the", false);
        clock.Advance(TimeSpan.FromMilliseconds(300));
        phrase.Heard("make the second column bold", false);
        clock.Advance(TimeSpan.FromMilliseconds(599));
        Assert.DoesNotContain(said.Forwarded, f => f.Final);
        clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal(("make the second column bold", true), said.Forwarded[^1]);
        Assert.True(phrase.EndedEarly);
        Assert.True(talk.IsTalking);

        // What comes after goes to the turn, never to the conversation as a phrase of its own.
        var forwarded = said.Forwarded.Count;
        phrase.Heard("Make the second column bold, no", false);
        phrase.Heard("Make the second column bold, no, the third", true);
        Assert.Equal(forwarded, said.Forwarded.Count);
        Assert.False(talk.IsTalking);
        Assert.Equal("no, the third", talk.TakeMore());
        Assert.Null(talk.TakeMore());
    }

    [Fact]
    public void WithoutAPause_EveryWordGoesOnAsItCame()
    {
        var clock = TestClock.Fixed();
        var said = new Said();
        var talk = new ScreenTalk(time: clock);
        using var phrase = new EarlyPhrase(said.Add, null, talk, clock);
        phrase.Heard("scroll", false);
        clock.Advance(TimeSpan.FromSeconds(5));
        phrase.Heard("scroll down", true);
        Assert.Equal([("scroll", false), ("scroll down", true)], said.Forwarded);
        Assert.False(talk.IsTalking);

        // A phrase the recognizer ends before the pause goes on once, and nothing's waited for.
        using var quick = new EarlyPhrase(said.Add, TimeSpan.FromMilliseconds(600), talk, clock);
        quick.Heard("go back", false);
        quick.Heard("go back", true);
        clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Single(said.Forwarded, f => f == ("go back", true));
        Assert.False(quick.EndedEarly);
        quick.Ended();
        Assert.False(talk.IsTalking);
    }

    [Fact]
    public void TheListeningEnding_EndsTheTalk()
    {
        var clock = TestClock.Fixed();
        var talk = new ScreenTalk(time: clock);
        using var phrase = new EarlyPhrase((_, _) => { }, TimeSpan.FromMilliseconds(600), talk, clock);
        phrase.Heard("open safari", false);
        clock.Advance(TimeSpan.FromMilliseconds(600));
        Assert.True(talk.IsTalking);
        phrase.Ended();
        Assert.False(talk.IsTalking);
        Assert.Null(talk.TakeMore());
    }

    [Theory]
    [InlineData("open safari", "Open Safari and", "and")]
    [InlineData("open safari", "open safari", "")]
    [InlineData("make it bold", "make it bold no italic", "no italic")]
    public void TheWordsAfter_AreCountedByWord(string early, string text, string after)
        => Assert.Equal(after, EarlyPhrase.After(early, text));

    // ---- A batch while they talk ----

    static async Task<Rig> Looked(ScreenTalk? talk = null, bool live = false)
    {
        var rig = new Rig(talk: talk, live: live);
        rig.Settings.AssistantToolsWrite = [ScreenTools.SourceId];
        rig.Feed.Next = Frame(Laptop, AssistantScreenTests.Pages);
        rig.Elements.Found =
        [
            new("e1", "text field", "Name", null, new CaptureRect(200, 100, 200, 24), false, true),
            new("e2", "button", "Bold", null, new CaptureRect(420, 100, 40, 24), false, true),
        ];
        await rig.Call(ScreenTools.LookTool);
        return rig;
    }

    static Dictionary<string, object?> Steps(string steps) => new() { ["steps"] = steps };

    [Fact]
    public async Task WordsSaidAfterTheStart_AreAChangeOfCourse_AndOnlyMovingAboutHappenedBefore()
    {
        var talk = new ScreenTalk();
        var rig = await Looked(talk);
        talk.Began();
        talk.Heard("no, the other one");
        _ = Task.Run(async () =>
        {
            await Task.Delay(200);
            talk.Ended();
        });
        var said = Assert.IsType<string>(await rig.Call(ScreenTools.ActTool, Steps("focus e1\npress e2")));
        Assert.Contains("no, the other one", said);
        Assert.Contains("Plan again", said);
        Assert.Equal([ScreenActionKind.Focus], rig.Elements.Acted.Select(a => a.Action.Kind));
    }

    [Fact]
    public async Task NothingSaidAfter_LetsTheBatchGoOn()
    {
        var talk = new ScreenTalk();
        var rig = await Looked(talk);
        talk.Began();
        talk.Ended();
        await rig.Call(ScreenTools.ActTool, Steps("focus e1\npress e2"));
        Assert.Equal([ScreenActionKind.Focus, ScreenActionKind.Press], rig.Elements.Acted.Select(a => a.Action.Kind));
    }

    [Fact]
    public void TheEarlyPause_IsOnlyWhileScreenIsOn_AndSet()
    {
        var rig = new Rig();
        var talk = new ScreenTalk(rig.Settings);
        Assert.Null(talk.EarlyPause([rig.Tools]));
        rig.Settings.AssistantToolsOn = [ScreenTools.SourceId];
        Assert.Equal(TimeSpan.FromMilliseconds(600), talk.EarlyPause([rig.Tools]));
        rig.Settings.AssistantScreenEarlyPause = 0;
        Assert.Null(talk.EarlyPause([rig.Tools]));
    }

    // ---- The live look ----

    [Fact]
    public async Task TheLiveLook_RunsOnlyWhileTheTurnWorks_AndSaysWhenTheScreenMoved()
    {
        var rig = await Looked(live: true);
        var live = rig.Live!;
        Assert.True(live.IsWatching);
        Assert.False(live.ChangedSinceSeen);
        rig.Thumbnails.Grey = 30;
        await live.SettleAsync(TimeSpan.Zero, TestContext.Current.CancellationToken);
        Assert.True(live.ChangedSinceSeen);
        Assert.True(live.Changes >= 1);
        await rig.Call(ScreenTools.LookTool);
        Assert.False(live.ChangedSinceSeen);

        rig.Task.Stop();
        Assert.False(live.IsWatching);
    }

    [Fact]
    public async Task ClaudesAction_ComesBackWithWhatItDid_WhenTheScreenMoved()
    {
        var rig = await Looked(live: true);
        rig.Elements.CanTellFocus = true;
        rig.Elements.Focus = new ScreenFocus("Pages", 4242, "text field", "Name", false);
        rig.Settings.AssistantScreenDrive = true;
        rig.Chats.TakesComputerUse = true;
        rig.Input.OnPost = what => rig.Thumbnails.Grey = what.StartsWith("key", StringComparison.Ordinal) ? (byte)20 : rig.Thumbnails.Grey;

        var moved = await rig.Call(ComputerUseSteps.ToolName, new() { [ComputerUseSteps.ActionArgument] = "key", ["text"] = "ctrl+b", [ComputerUseSteps.BatchArgument] = "msg_1" });
        var parts = Assert.IsAssignableFrom<IEnumerable<AIContent>>(moved).ToList();
        Assert.Contains(parts, p => p is DataContent);
        Assert.StartsWith("OK", Assert.IsType<TextContent>(parts[0]).Text, StringComparison.Ordinal);

        // Nothing moved: just OK, and no picture to pay for.
        rig.Input.OnPost = null;
        Assert.Equal("OK", await rig.Call(ComputerUseSteps.ToolName, new() { [ComputerUseSteps.ActionArgument] = "mouse_move", ["coordinate"] = System.Text.Json.JsonSerializer.SerializeToElement(new[] { 400, 300 }), [ComputerUseSteps.BatchArgument] = "msg_2" }));
    }
}

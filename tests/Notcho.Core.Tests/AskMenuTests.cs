using Notcho.Deck;
using Notcho.Services;
using Notcho.Services.Deck;

namespace Notcho.Tests;

/// <summary>The menu's search: what's typed, and what Return would do about it.</summary>
public class AskMenuTests
{
    static readonly AskWords Words = new(
        AskWords.Split("a, the, to, my, min, minutes"), AskWords.Split("settings, options"), AskWords.Split("h, hour, hours"),
        "Settings", name => name + " settings");

    static readonly AskTab[] Tabs =
    [
        new("Timer", "Timer", "countdown, focus", "timer"),
        new("Converter", "Converter", "convert, jpg, png", null),
        new("Ports", "Ports", "port, localhost", null),
        new("Awake", "Keep Awake", "sleep, caffeine", "awake")
    ];

    static readonly AskPage[] Pages = [new("timer", "Timer", "focus, breaks"), new("awake", "Keep Awake", ""), new("Speech", "Speech", "whisper, microphone")];

    static DeckAction Action(string id, string name, params DeckParameter[] parameters) => new()
    {
        Id = id, Name = name, Group = "Group", Look = new ActionLook("circle", null, "#FFFFFF", false), Parameters = parameters, Run = (_, _) => Task.CompletedTask
    };

    static readonly DeckAction[] Actions =
    [
        Action("timer.start", "Start a timer", new DeckParameter("minutes", "Minutes", DeckParameterKind.Number, "5", "min", 1, 1440)),
        Action("sound.mute", "Mute"),
        Action("open.url", "Open a website", new DeckParameter("url", "Address", DeckParameterKind.Url)),
        Action("snap.layout", "Snap the window", new DeckParameter("layout", "Layout", DeckParameterKind.Choice) { Choices = () => [new("left", "Left half"), new("right", "Right half")] })
    ];

    static IReadOnlyList<MenuResult> Find(string query) => AskMenu.Find(query, Tabs, Actions, Pages, Words);

    [Fact]
    public void Nothing_typed_finds_nothing() => Assert.Empty(Find("  "));

    [Theory]
    [InlineData("timer 10", "10")]
    [InlineData("10 minutes timer", "10")]
    [InlineData("start a timer 10m", "10")]
    [InlineData("timer 2 hours", "120")]
    [InlineData("timer 1.5h", "90")]
    [InlineData("timer 99999", "1440")]
    public void A_number_does_the_action_that_takes_one(string query, string minutes)
    {
        var first = Find(query)[0];
        Assert.Equal((AskKind.Action, "timer.start"), (first.Kind, first.Id));
        Assert.Equal(minutes, first.Parameters["minutes"]);
    }

    [Fact]
    public void A_tabs_own_name_opens_it_before_doing_anything()
    {
        var found = Find("timer");
        Assert.Equal((AskKind.Tab, "Timer"), (found[0].Kind, found[0].Id));
        Assert.Contains(found, r => r.Id == "timer.start");
    }

    [Theory]
    [InlineData("convert to jpg", AskKind.Tab, "Converter")]
    [InlineData("port 3000", AskKind.Tab, "Ports")]
    [InlineData("mute", AskKind.Action, "sound.mute")]
    [InlineData("whisper", AskKind.Settings, "Speech")]
    [InlineData("timer settings", AskKind.Settings, "timer")]
    [InlineData("settings", AskKind.Settings, "")]
    public void The_first_thing_found_is_what_was_meant(string query, AskKind kind, string id)
        => Assert.Equal((kind, id), (Find(query)[0].Kind, Find(query)[0].Id));

    [Fact]
    public void Only_a_choice_that_was_named_is_offered()
    {
        Assert.Empty(Find("snap"));
        var left = Assert.Single(Find("snap left"));
        Assert.Equal("left", left.Parameters["layout"]);
        Assert.Equal("Snap the window: Left half", left.Title);
    }

    [Fact]
    public void An_action_that_needs_more_than_a_search_can_say_is_left_out() => Assert.Empty(Find("website"));

    [Fact]
    public void Settings_beside_a_tab_found_arent_listed_again() => Assert.DoesNotContain(Find("timer"), r => r.Kind == AskKind.Settings);
}

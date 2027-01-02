using Microsoft.Extensions.DependencyInjection;
using Notcho.Chips;
using Notcho.Deck;
using Notcho.Services.Deck;

namespace Notcho.Tests;

/// <summary>
/// The Assistant's Deck tools: what <c>list_actions</c> shows and finds, what <c>run_action</c> refuses (recording a
/// meeting above all), and how what the model says becomes a key's parameters.
/// </summary>
public class DeckAiToolsTests
{
    static DeckAction Action(string id, string name, string group = "Group", bool stateful = false, bool available = true, bool scripts = false, params DeckParameter[] parameters) => new()
    {
        Id = id, Name = name, Group = group, Look = new ActionLook("circle", null, "#FFFFFF", stateful), Parameters = parameters,
        Available = () => available, NeedsScripts = scripts, Run = (_, _) => Task.CompletedTask
    };

    static readonly DeckParameter Minutes = new("minutes", "Minutes", DeckParameterKind.Number, "5", "min", 1, 1440);

    static readonly DeckParameter Light = new("light", "Light", DeckParameterKind.Choice)
    {
        Choices = () => [new("all", "All lights"), new("desk", "Desk lamp"), new("room", "Living room")]
    };

    static readonly DeckParameter Colour = new("color", "Colour", DeckParameterKind.Colour, "#FF8000")
    {
        Choices = () => [new("#FF0000", "Red"), new("#0000FF", "Blue")]
    };

    static readonly DeckParameter Kelvin = new("kelvin", "White", DeckParameterKind.Number, "4000", "K", 2000, 6500)
    {
        Choices = () => [new("2700", "Warm white"), new("6500", "Daylight")]
    };

    static readonly DeckAction[] Actions =
    [
        Action("sound.up", "Volume up", "Sound", parameters: new DeckParameter("step", "Step", DeckParameterKind.Number, "10", "%", 1, 50)),
        Action("sound.mute", "Mute", "Sound", stateful: true),
        Action("timer.start", "Start a timer", "Timer", parameters: Minutes),
        Action("lights.color", "Lights colour", "Lights", parameters: [Light, Colour]),
        Action("lights.white", "Lights white", "Lights", parameters: [Light, Kelvin]),
        Action("open.url", "Open a website", "Open", parameters: new DeckParameter("url", "Address", DeckParameterKind.Url)),
        Action("run.script", "Run a script", "Run", scripts: true),
        Action("airplay.screenshot", "Screenshot", "AirPlay", available: false),
        Action(DeckActionIds.Multi, "Multi action", "Deck"),
        Action("minutes.record", "Record a meeting", "Minutes", stateful: true),
        Action("mirror.bubble", "Camera bubble", "Mirror", stateful: true),
        Action("système.écran", "Écran verrouillé", "Système")
    ];

    [Fact]
    public void Everything_listed_leaves_out_what_a_key_must_pick_and_what_cant_be_done_here()
    {
        var ids = DeckAiRules.Find(Actions, null).Select(a => a.Id).ToList();

        Assert.Equal(["sound.up", "sound.mute", "timer.start", "lights.color", "lights.white", "minutes.record", "mirror.bubble", "système.écran"], ids);
    }

    [Theory]
    [InlineData("volume", "sound.up")]
    [InlineData("SOUND", "sound.up,sound.mute")]
    [InlineData("timer", "timer.start")]
    [InlineData("living room", "lights.color,lights.white")]
    [InlineData("warm", "lights.white")]
    [InlineData("ecran", "système.écran")]
    [InlineData("lights pink", "lights.color,lights.white")]
    [InlineData("rocket", "")]
    public void A_query_finds_by_id_name_group_and_choices(string query, string expected)
    {
        var ids = String.Join(',', DeckAiRules.Find(Actions, query).Select(a => a.Id));

        Assert.Equal(expected, ids);
    }

    [Fact]
    public void A_query_never_finds_what_isnt_listed()
    {
        Assert.Empty(DeckAiRules.Find(Actions, "website"));
        Assert.Empty(DeckAiRules.Find(Actions, "script"));
        Assert.Empty(DeckAiRules.Find(Actions, "multi"));
    }

    [Fact]
    public void Recording_a_meeting_is_never_the_models_whether_on_or_off()
    {
        var minutes = Actions.Single(a => a.Id == "minutes.record");

        Assert.Equal(DeckAiRefusal.PersonOnly, DeckAiRules.Refusal(minutes, isOn: false));
        Assert.Equal(DeckAiRefusal.PersonOnly, DeckAiRules.Refusal(minutes, isOn: true));
    }

    [Theory]
    [InlineData("mirror.bubble")]
    [InlineData("onair.lowerthird")]
    [InlineData("onair.brb")]
    [InlineData("lights.music")]
    [InlineData("dictation.talk")]
    [InlineData("capture.record")]
    [InlineData("assistant.talk")]
    public void What_only_a_press_starts_can_be_stopped_but_not_started(string id)
    {
        var action = Action(id, id, stateful: true);

        Assert.Equal(DeckAiRefusal.StartsOnlyByPerson, DeckAiRules.Refusal(action, isOn: false));
        Assert.Equal(DeckAiRefusal.None, DeckAiRules.Refusal(action, isOn: true));
    }

    [Fact]
    public void The_person_only_lists_are_what_AGENTS_md_says_only_a_press_may_start()
    {
        Assert.Equal(["minutes.record"], DeckAiRules.PersonOnly.Order());
        Assert.Equal(["assistant.talk", "capture.record", "dictation.talk", "lights.music", "mirror.bubble", "onair.brb", "onair.lowerthird"], DeckAiRules.StartsOnlyByPerson.Order());
    }

    [Fact]
    public void Run_refuses_what_the_search_leaves_out_and_what_isnt_an_action()
    {
        Assert.Equal(DeckAiRefusal.Unknown, DeckAiRules.Refusal(null, false));
        Assert.Equal(DeckAiRefusal.Unknown, DeckAiRules.Refusal(Actions.Single(a => a.Id == DeckActionIds.Multi), false));
        Assert.Equal(DeckAiRefusal.NeedsPicking, DeckAiRules.Refusal(Actions.Single(a => a.Id == "open.url"), false));
        Assert.Equal(DeckAiRefusal.NeedsPicking, DeckAiRules.Refusal(Actions.Single(a => a.Id == "run.script"), false));
        Assert.Equal(DeckAiRefusal.None, DeckAiRules.Refusal(Actions.Single(a => a.Id == "sound.mute"), true));
    }

    [Fact]
    public void An_address_with_a_default_can_be_run_as_the_search_would()
    {
        var home = Action("open.home", "Open home", parameters: new DeckParameter("url", "Address", DeckParameterKind.Url, "https://example.com"));

        Assert.False(home.NeedsPicking);
        Assert.Equal(DeckAiRefusal.None, DeckAiRules.Refusal(home, false));
    }

    [Theory]
    [InlineData("10", "10")]
    [InlineData(" 2.5 ", "2.5")]
    [InlineData("2,5", "2.5")]
    [InlineData("99999", "1440")]
    [InlineData("0", "1")]
    public void A_value_is_the_actions_number_clamped_to_its_range(string value, string expected)
    {
        var reading = DeckAiRules.Read(Actions.Single(a => a.Id == "timer.start"), value, null);

        Assert.True(reading.IsOk);
        Assert.Equal(expected, reading.Parameters["minutes"]);
    }

    [Fact]
    public void No_value_leaves_the_defaults()
    {
        var reading = DeckAiRules.Read(Actions.Single(a => a.Id == "timer.start"), null, null);

        Assert.True(reading.IsOk);
        Assert.Empty(reading.Parameters);
    }

    [Fact]
    public void A_word_for_a_number_is_refused()
    {
        var reading = DeckAiRules.Read(Actions.Single(a => a.Id == "timer.start"), "ten", null);

        Assert.Equal(DeckAiProblem.NotANumber, reading.Problem);
        Assert.Equal("minutes", reading.Parameter?.Name);
    }

    [Fact]
    public void A_value_for_an_action_that_takes_none_is_refused()
        => Assert.Equal(DeckAiProblem.TakesNothing, DeckAiRules.Read(Actions.Single(a => a.Id == "sound.mute"), "5", null).Problem);

    [Theory]
    [InlineData("desk", "desk")]
    [InlineData("Desk lamp", "desk")]
    [InlineData("living", "room")]
    [InlineData("LIVING ROOM", "room")]
    public void A_choice_is_found_by_its_value_or_its_name(string value, string expected)
    {
        var reading = DeckAiRules.Read(Actions.Single(a => a.Id == "lights.color"), value, null);

        Assert.True(reading.IsOk);
        Assert.Equal(expected, reading.Parameters["light"]);
    }

    [Fact]
    public void A_choice_thats_not_offered_is_refused()
    {
        var reading = DeckAiRules.Read(Actions.Single(a => a.Id == "lights.color"), "kitchen", null);

        Assert.Equal(DeckAiProblem.NoSuchChoice, reading.Problem);
        Assert.Equal("kitchen", reading.Given);
    }

    [Fact]
    public void A_choice_without_a_default_has_to_be_given()
    {
        var reading = DeckAiRules.Read(Actions.Single(a => a.Id == "lights.color"), null, new Dictionary<string, string> { ["color"] = "red" });

        Assert.Equal(DeckAiProblem.NeedsValue, reading.Problem);
        Assert.Equal("light", reading.Parameter?.Name);
    }

    [Theory]
    [InlineData("Red", "#FF0000")]
    [InlineData("#00ff00", "#00FF00")]
    [InlineData("00ff00", "#00FF00")]
    public void A_colour_is_a_swatch_or_a_hex_code(string colour, string expected)
    {
        var reading = DeckAiRules.Read(Actions.Single(a => a.Id == "lights.color"), "desk", new Dictionary<string, string> { ["color"] = colour });

        Assert.True(reading.IsOk);
        Assert.Equal(expected, reading.Parameters["color"]);
        Assert.Equal("desk", reading.Parameters["light"]);
    }

    [Fact]
    public void Not_a_colour_is_refused()
        => Assert.Equal(DeckAiProblem.NotAColour, DeckAiRules.Read(Actions.Single(a => a.Id == "lights.color"), "desk", new Dictionary<string, string> { ["color"] = "sunset" }).Problem);

    [Fact]
    public void A_number_with_named_choices_takes_a_name_too()
    {
        var reading = DeckAiRules.Read(Actions.Single(a => a.Id == "lights.white"), null, new Dictionary<string, string> { ["light"] = "all", ["Kelvin"] = "warm white" });

        Assert.True(reading.IsOk);
        Assert.Equal("2700", reading.Parameters["kelvin"]);
    }

    [Fact]
    public void A_number_value_goes_to_the_number_and_a_word_to_the_choice()
    {
        var white = Actions.Single(a => a.Id == "lights.white");

        var numbered = DeckAiRules.Read(white, "3000", new Dictionary<string, string> { ["light"] = "desk" });
        var named = DeckAiRules.Read(white, "desk", null);

        Assert.Equal("3000", numbered.Parameters["kelvin"]);
        Assert.Equal("desk", named.Parameters["light"]);
    }

    [Fact]
    public void A_parameter_that_isnt_there_or_cant_be_said_is_refused()
    {
        var timer = Actions.Single(a => a.Id == "timer.start");
        var home = Action("open.home", "Open home", parameters: new DeckParameter("url", "Address", DeckParameterKind.Url, "https://example.com"));

        Assert.Equal(DeckAiProblem.NoSuchParameter, DeckAiRules.Read(timer, null, new Dictionary<string, string> { ["seconds"] = "3" }).Problem);
        Assert.Equal(DeckAiProblem.CantBeGiven, DeckAiRules.Read(home, null, new Dictionary<string, string> { ["url"] = "https://elsewhere.example" }).Problem);
    }

    /// <summary>The Deck chip offers the tools, as the one source with its id, so Settings ▸ Assistant has their switches.</summary>
    [Fact]
    public void The_deck_chip_registers_the_tools()
    {
        var builder = MauiApp.CreateBuilder(useDefaults: false);
        builder.AddNotchoDefaultChips();

        var sources = builder.Services.Where(d => d.ServiceType == typeof(IAiToolSource)).Select(d => d.ImplementationType).ToList();

        Assert.Single(sources, t => t == typeof(DeckAiTools));
    }
}

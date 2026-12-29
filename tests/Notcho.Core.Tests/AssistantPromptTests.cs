using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using Notcho.Services;
using Shiny.AiConversation;

namespace Notcho.Core.Tests;

/// <summary>
/// The person's own instructions reaching every turn's system prompt, after the Assistant's own; and saved prompts: their
/// names cleaned and kept unique, which are offered for what's typed after a slash, a message that's a name alone, and the
/// placeholders filled in.
/// </summary>
public sealed class AssistantPromptTests
{
    static AssistantSettings Settings()
    {
        var settings = new AssistantSettings();
        settings.Bind(new DrawTests.MemorySettings());
        return settings;
    }

    static async Task<IList<string>> SystemPromptsAsync(AssistantSettings settings)
    {
        var interceptor = new AssistantInterceptor([], settings, TimeProvider.System, NullLogger<AssistantInterceptor>.Instance);
        var context = new TurnContext(null!, "turn", new AiInput([], MessageSource.Typed));
        await interceptor.OnBeforeTurn(context);
        return context.SystemPrompts;
    }

    [Fact]
    public async Task Instructions_GoInTheSystemPrompt_RightAfterThePersona()
    {
        var settings = Settings();
        settings.AssistantInstructions = "Always answer in French.\nSign off with a smile.";

        var prompts = await SystemPromptsAsync(settings);

        Assert.Contains("You are the Assistant in Notcho", prompts[0]);
        Assert.Contains("Always answer in French.\nSign off with a smile.", prompts[1]);
    }

    [Fact]
    public async Task NoInstructions_AddNothing()
    {
        var settings = Settings();
        var without = await SystemPromptsAsync(settings);
        settings.AssistantInstructions = "   \n ";
        var blank = await SystemPromptsAsync(settings);

        Assert.Equal(without.Count, blank.Count);
        Assert.DoesNotContain(blank, p => p.Contains("instructions of their own"));
    }

    [Fact]
    public void Prompts_AreStored_WithTheirTextWhole()
    {
        var settings = Settings();
        settings.AssistantPrompts = [new AssistantPrompt("a1", "summary", "Sum it up | briefly:\n{clipboard}")];

        var read = Assert.Single(settings.AssistantPrompts);
        Assert.Equal("summary", read.Name);
        Assert.Equal("Sum it up | briefly:\n{clipboard}", read.Text);
    }

    [Theory]
    [InlineData("Summary", "summary")]
    [InlineData("/fix  grammar", "fix-grammar")]
    [InlineData("to_do!", "to-do")]
    [InlineData("Résumé", "résumé")]
    [InlineData(" -- ", "")]
    public void CleanName_IsOneLowerCaseWord(string typed, string expected)
        => Assert.Equal(expected, AssistantPromptRules.CleanName(typed));

    [Fact]
    public void UniqueName_NumbersAClash()
    {
        Assert.Equal("summary", AssistantPromptRules.UniqueName("Summary", ["fix"]));
        Assert.Equal("summary-2", AssistantPromptRules.UniqueName("summary", ["summary"]));
        Assert.Equal("summary-3", AssistantPromptRules.UniqueName("summary", ["summary", "summary-2"]));
        Assert.Equal("prompt", AssistantPromptRules.UniqueName("!!", []));
    }

    static readonly AssistantPrompt[] Saved =
    [
        new("1", "summary", "Summarise this"),
        new("2", "sum", "Add these up"),
        new("3", "fix", "Fix the grammar"),
        new("4", "translate", "Translate into French")
    ];

    [Fact]
    public void Matching_OffersNamesStartingWithWhatsTyped_TheExactOneFirst()
    {
        Assert.Equal(["sum", "summary"], AssistantPromptRules.Matching("/sum", Saved).Select(p => p.Name));
        Assert.Equal(["fix"], AssistantPromptRules.Matching("/F", Saved).Select(p => p.Name));
        Assert.Equal(4, AssistantPromptRules.Matching("/", Saved).Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("sum")]
    [InlineData("/sum it up")]
    [InlineData("what about /sum")]
    [InlineData("/zzz")]
    public void Matching_OffersNothing_OnceItsNotANameBeingTyped(string box)
        => Assert.Empty(AssistantPromptRules.Matching(box, Saved));

    [Fact]
    public void Command_IsAMessageThatsANameAlone()
    {
        Assert.Equal("fix", AssistantPromptRules.Command("/fix", Saved)?.Name);
        Assert.Equal("fix", AssistantPromptRules.Command(" /fix \n", Saved)?.Name);
        Assert.Null(AssistantPromptRules.Command("/fi", Saved));
        Assert.Null(AssistantPromptRules.Command("/fix this", Saved));
        Assert.Null(AssistantPromptRules.Command("fix", Saved));
        Assert.Null(AssistantPromptRules.Command("/", Saved));
    }

    [Fact]
    public void Expand_FillsInThePlaceholders()
    {
        var now = new DateTimeOffset(2026, 12, 29, 14, 5, 0, TimeSpan.Zero);
        var culture = CultureInfo.GetCultureInfo("en-US");
        var text = AssistantPromptRules.Expand("On {DATE} at {time}, explain:\n{clipboard}", new AssistantPromptValues(now, "some code"), culture);

        Assert.Equal("On Tuesday, December 29, 2026 at 2:05 PM, explain:\nsome code", text.Replace('\u202F', ' '));
        Assert.Equal("Explain: ", AssistantPromptRules.Expand("Explain: {clipboard}", new AssistantPromptValues(now, null), culture));
        Assert.True(AssistantPromptRules.NeedsClipboard("a {Clipboard}"));
        Assert.False(AssistantPromptRules.NeedsClipboard("a {date}"));
    }
}

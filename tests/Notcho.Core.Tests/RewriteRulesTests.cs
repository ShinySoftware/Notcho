using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>What the model is told for a rewrite, and its answer read back as the text alone, ending as the original did.</summary>
public class RewriteRulesTests
{
    [Fact]
    public void AStyleIsReadByName_ConciseForOneItCantRead()
    {
        Assert.Equal(RewriteStyle.Professional, RewriteRules.StyleOf("professional"));
        Assert.Equal(RewriteStyle.Concise, RewriteRules.StyleOf("Concise"));
        Assert.Equal(RewriteStyle.Concise, RewriteRules.StyleOf("shouty"));
        Assert.Equal(RewriteStyle.Concise, RewriteRules.StyleOf(null));
    }

    [Fact]
    public void TheInstructions_SayTheStyle_AndThatTheTextIsNeverARequest()
    {
        var concise = RewriteRules.Instructions(RewriteStyle.Concise);
        var professional = RewriteRules.Instructions(RewriteStyle.Professional);

        Assert.Contains("concise", concise);
        Assert.Contains("professional", professional);
        Assert.All([concise, professional], i => Assert.Contains("never a request", i));
        Assert.All([concise, professional], i => Assert.Contains("Keep its language", i));
    }

    [Theory]
    [InlineData("Shorter words.", "Shorter words.")]
    [InlineData("  Shorter words.\n", "Shorter words.")]
    [InlineData("\"Shorter words.\"", "Shorter words.")]
    [InlineData("“Shorter words.”", "Shorter words.")]
    [InlineData("```\nShorter words.\n```", "Shorter words.")]
    [InlineData("```text\nShorter words.\n```", "Shorter words.")]
    [InlineData("Here's the rewritten text:\nShorter words.", "Shorter words.")]
    [InlineData("Rewritten:\n\nShorter words.", "Shorter words.")]
    public void TheAnswer_IsReadAsTheTextAlone(string answer, string expected)
        => Assert.Equal(expected, RewriteRules.ReadAnswer(answer, "The words that were much longer."));

    [Fact]
    public void ATextThatWasQuoted_KeepsItsQuotes()
        => Assert.Equal("\"Go.\"", RewriteRules.ReadAnswer("\"Go.\"", "\"Please go now.\""));

    [Fact]
    public void AFirstLineThatIsTheText_IsKept_EvenEndingInAColon()
        => Assert.Equal("Three things:\n- one\n- two", RewriteRules.ReadAnswer("Three things:\n- one\n- two", "There are three things to say:\n- one\n- two"));

    [Fact]
    public void TheRewrite_EndsAsTheOriginalDid()
    {
        Assert.Equal("Short.\n", RewriteRules.ReadAnswer("Short.", "Much longer words.\n"));
        Assert.Equal("Short.  ", RewriteRules.ReadAnswer("Short.\n", "Much longer words.  "));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("``````")]
    public void AnAnswerWithNothingInIt_IsNone(string? answer)
        => Assert.Null(RewriteRules.ReadAnswer(answer, "Words."));
}

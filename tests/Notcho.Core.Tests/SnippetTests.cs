using System.Globalization;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>
/// Clipboard's snippets: how they're stored, their placeholders filled in, and text expansion's reading of what's typed
/// (the short buffer, which abbreviation a key finishes, and in what case), all without a keyboard.
/// </summary>
public sealed class SnippetTests
{
    static readonly DateTimeOffset Now = new(2026, 3, 9, 14, 5, 0, TimeSpan.Zero);
    static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");

    // ---------------------------------------------------------------------------------------------
    // Stored
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void Format_AndParse_KeepAnyText()
    {
        var snippet = new Snippet("abc", "Sig | \"quoted\"", "Line one\nLine two | {cursor}\t\"end\"", ";sig");

        Assert.Equal(snippet, Snippet.Parse(snippet.Format()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{\"name\":\"no id\"}")]
    [InlineData("[1,2]")]
    public void Parse_LeavesOutWhatItCantRead(string stored) => Assert.Null(Snippet.Parse(stored));

    [Fact]
    public void Settings_KeepTheSnippetsInOrder_AndSkipTheUnreadable()
    {
        var settings = new ClipShareSettings();
        settings.Bind(new DrawTests.MemorySettings());
        var first = Snippet.New("First", "one", ";one");
        var second = Snippet.New("Second", "two");
        settings.Snippets = [first, second];
        settings.ClipboardSnippets = [.. settings.ClipboardSnippets, "broken", first.Format()];

        Assert.Equal([first, second], settings.Snippets);
        Assert.False(settings.ClipboardExpansion);
        Assert.Equal(nameof(ExpansionTrigger.Delimiter), settings.ClipboardExpansionTrigger);
    }

    [Fact]
    public void Snippets_AreBackedUp()
    {
        var settings = new ClipShareSettings();

        Assert.DoesNotContain(nameof(ClipShareSettings.ClipboardSnippets), settings.LocalKeys);
    }

    [Theory]
    [InlineData(" ;s ig\n", ";sig")]
    [InlineData("abcdefghijklmnopqrstuvwxyz0123", "abcdefghijklmnopqrstuvwx")]
    public void CleanAbbreviation_HasNoSpacesAndFitsTheBuffer(string typed, string kept) => Assert.Equal(kept, Snippet.CleanAbbreviation(typed));

    [Fact]
    public void Title_IsTheNameOrElseTheStartOfTheText()
    {
        Assert.Equal("Sig", new Snippet("a", " Sig ", "Text", "").Title);
        Assert.Equal("Kind regards, Allan", new Snippet("a", "", "Kind regards,\nAllan", "").Title);
    }

    [Theory]
    [InlineData(0, -1, "a,b,c")]
    [InlineData(0, 1, "b,a,c")]
    [InlineData(2, 1, "a,b,c")]
    [InlineData(2, -2, "c,a,b")]
    public void Moved_StaysWithinTheList(int index, int by, string expected)
    {
        IReadOnlyList<Snippet> all = [new("a", "", "", ""), new("b", "", "", ""), new("c", "", "", "")];

        Assert.Equal(expected, String.Join(",", SnippetService.Moved(all, all[index].Id, by).Select(s => s.Id)));
    }

    // ---------------------------------------------------------------------------------------------
    // Placeholders
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void Expand_FillsInTheDateTimeAndClipboard()
    {
        // The invariant culture: a language's own short forms vary with the system's ICU (a narrow space before PM).
        var expanded = SnippetText.Expand("{date} at {time}: {clipboard}", Now, CultureInfo.InvariantCulture, "copied");

        Assert.Equal("03/09/2026 at 14:05: copied", expanded.Text);
        Assert.Equal(0, expanded.CaretBack);
    }

    [Fact]
    public void Expand_TakesAFormatAfterAColon()
        => Assert.Equal("2026-03-09 14:05", SnippetText.Expand("{date:yyyy-MM-dd} {TIME:HH:mm}", Now, English, null).Text);

    [Fact]
    public void Expand_NoClipboardText_IsEmpty()
        => Assert.Equal("[]", SnippetText.Expand("[{clipboard}]", Now, English, null).Text);

    [Fact]
    public void Expand_Cursor_IsWhereTheCaretGoes_CountedAsTheArrowMoves()
    {
        var expanded = SnippetText.Expand("Hi {cursor},\r\nthanks 👍", Now, English, null);

        Assert.Equal("Hi ,\r\nthanks 👍", expanded.Text);
        // ",", the line break, "thanks ", the emoji: 1 + 1 + 7 + 1.
        Assert.Equal(10, expanded.CaretBack);
    }

    [Fact]
    public void Expand_OnlyTheFirstCursorCounts()
    {
        var expanded = SnippetText.Expand("a{cursor}b{cursor}c", Now, English, null);

        Assert.Equal("abc", expanded.Text);
        Assert.Equal(2, expanded.CaretBack);
    }

    [Theory]
    [InlineData("if (x) { return; }")]
    [InlineData("{name} and {0}")]
    [InlineData("open { never closed")]
    [InlineData("{date:%}")]
    public void Expand_LeavesOtherBracesAsTheyAre(string text) => Assert.Equal(text, SnippetText.Expand(text, Now, English, "clip").Text);

    [Theory]
    [InlineData("kind regards", LetterCase.AsWritten, "kind regards")]
    [InlineData("kind regards", LetterCase.Capitalised, "Kind regards")]
    [InlineData("— kind regards", LetterCase.Capitalised, "— Kind regards")]
    [InlineData("kind regards", LetterCase.Upper, "KIND REGARDS")]
    public void InCase_FollowsHowTheAbbreviationWasTyped(string text, LetterCase letterCase, string expected)
        => Assert.Equal(expected, SnippetText.InCase(text, letterCase));

    // ---------------------------------------------------------------------------------------------
    // The buffer
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void Buffer_KeepsOnlyTheLast32Characters()
    {
        var buffer = new TypingBuffer();
        buffer.Add(new string('a', 40));
        buffer.Add("bc");

        Assert.Equal(TypingBuffer.Capacity, buffer.Text.Length);
        Assert.EndsWith("abc", buffer.Text);
    }

    [Fact]
    public void Buffer_BackspaceTakesASurrogatePairAsOne()
    {
        var buffer = new TypingBuffer();
        buffer.Add("a👍");
        buffer.Backspace();
        Assert.Equal("a", buffer.Text);
        buffer.Backspace();
        buffer.Backspace();
        Assert.Equal("", buffer.Text);
    }

    // ---------------------------------------------------------------------------------------------
    // Matching
    // ---------------------------------------------------------------------------------------------

    static readonly Snippet Sig = new("sig", "Signature", "Kind regards", ";sig");
    static readonly Snippet SigLong = new("sigl", "Long signature", "Kind regards, Allan", ";sigl");
    static readonly Snippet Addr = new("addr", "Address", "1 Main St", "addr");
    static readonly Snippet Eg = new("eg", "For example", "for example", "e.g.");

    static TextExpander Expander(ExpansionTrigger trigger, params Snippet[] snippets)
    {
        var expander = new TextExpander();
        expander.Use(snippets, trigger);
        return expander;
    }

    static ExpansionMatch? Type(TextExpander expander, string text)
    {
        ExpansionMatch? last = null;
        foreach (var c in text)
            last = expander.Feed(new TypedKey(TypedKind.Text, c.ToString()));
        return last;
    }

    [Theory]
    [InlineData(" ", " ")]
    [InlineData(".", ".")]
    [InlineData(",", ",")]
    [InlineData("\n", "")]
    [InlineData("\t", "")]
    public void Delimiter_FinishesTheAbbreviation_AndIsTypedAgainUnlessItLeavesTheLine(string delimiter, string after)
    {
        var expander = Expander(ExpansionTrigger.Delimiter, Sig);

        Assert.Null(Type(expander, "hello ;sig"));
        var match = Type(expander, delimiter);

        Assert.NotNull(match);
        Assert.Same(Sig, match.Snippet);
        Assert.Equal(4, match.Erase);
        Assert.Equal(after, match.After);
        Assert.Equal("", expander.Typed);
    }

    [Fact]
    public void Delimiter_LongestAbbreviationWins()
    {
        var expander = Expander(ExpansionTrigger.Delimiter, Sig, SigLong);

        var match = Type(expander, ";sigl ");

        Assert.Same(SigLong, match!.Snippet);
        Assert.Equal(5, match.Erase);
    }

    [Fact]
    public void Delimiter_AnAbbreviationWithPunctuationInIt_StillMatches()
    {
        var expander = Expander(ExpansionTrigger.Delimiter, Eg);

        var match = Type(expander, "see e.g. ");

        Assert.Same(Eg, match!.Snippet);
        Assert.Equal(4, match.Erase);
    }

    [Theory]
    [InlineData("readdr ")]
    [InlineData("my2addr ")]
    public void AWordAbbreviation_MustStartAWord(string typed) => Assert.Null(Type(Expander(ExpansionTrigger.Delimiter, Addr), typed));

    [Theory]
    [InlineData("addr ")]
    [InlineData("my (addr ")]
    public void AWordAbbreviation_AfterABreak_Matches(string typed) => Assert.Same(Addr, Type(Expander(ExpansionTrigger.Delimiter, Addr), typed)!.Snippet);

    [Fact]
    public void APunctuationAbbreviation_MayFollowAnything() => Assert.Same(Sig, Type(Expander(ExpansionTrigger.Delimiter, Sig), "word;sig ")!.Snippet);

    [Fact]
    public void Immediately_TheLastCharacterFinishesIt_AndNeverReachedTheApp()
    {
        var expander = Expander(ExpansionTrigger.Immediately, Sig);

        Assert.Null(Type(expander, ";si"));
        var match = Type(expander, "g");

        Assert.Same(Sig, match!.Snippet);
        Assert.Equal(3, match.Erase);
        Assert.Equal("", match.After);
    }

    [Fact]
    public void Immediately_NeedsNoDelimiter_AndADelimiterDoesNothing()
    {
        var expander = Expander(ExpansionTrigger.Immediately, Addr);

        Assert.Same(Addr, Type(expander, "addr")!.Snippet);
        Assert.Null(Type(expander, " "));
    }

    [Theory]
    [InlineData(";sig ", LetterCase.AsWritten)]
    [InlineData(";Sig ", LetterCase.Capitalised)]
    [InlineData(";SIG ", LetterCase.Upper)]
    [InlineData(";sIg ", LetterCase.AsWritten)]
    public void Case_FollowsWhatWasTyped(string typed, LetterCase expected)
        => Assert.Equal(expected, Type(Expander(ExpansionTrigger.Delimiter, Sig), typed)!.Case);

    [Fact]
    public void Case_OneTypedExactlyBeatsOneDifferingOnlyInCase()
    {
        var lower = new Snippet("l", "", "lower", "brb");
        var upper = new Snippet("u", "", "UPPER", "BRB");

        Assert.Same(upper, Type(Expander(ExpansionTrigger.Delimiter, lower, upper), "BRB ")!.Snippet);
        Assert.Same(lower, Type(Expander(ExpansionTrigger.Delimiter, lower, upper), "brb ")!.Snippet);
    }

    [Fact]
    public void Backspace_TakesBackWhatWasTyped()
    {
        var expander = Expander(ExpansionTrigger.Delimiter, Sig);

        Type(expander, ";sigx");
        expander.Feed(TypedKey.Backspace);

        Assert.Same(Sig, Type(expander, " ")!.Snippet);
    }

    [Fact]
    public void Reset_ForgetsWhatWasTyped()
    {
        var expander = Expander(ExpansionTrigger.Delimiter, Sig);

        Type(expander, ";si");
        expander.Feed(TypedKey.Reset);

        Assert.Null(Type(expander, "g "));
    }

    [Fact]
    public void SeveralCharactersAtOnce_NeverFinishOne()
    {
        var expander = Expander(ExpansionTrigger.Immediately, Sig);

        Assert.Null(expander.Feed(new TypedKey(TypedKind.Text, ";sig")));
    }

    [Fact]
    public void NoAbbreviations_KeepNothing()
    {
        var expander = Expander(ExpansionTrigger.Delimiter, new Snippet("x", "No abbreviation", "text", ""));

        Assert.Null(Type(expander, "anything "));
        Assert.Equal("", expander.Typed);
    }
}

using Notcho.Chips;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>The teleprompter's arithmetic: pages, sentences, jumps, finding a tapped word, the keys, and voice-activated pacing.</summary>
public class PrompterTests
{
    const string Script = "Hello there. How are you?\nI am fine! Thanks for asking.\n---\nPage two starts here. It ends here.";

    [Fact]
    public void PageBreaksSplitPagesAndAreNeverWords()
    {
        var follower = new ScriptFollower(Script);

        Assert.Equal([0, 3], follower.PageStarts);
        Assert.DoesNotContain(follower.Words, w => w.Paragraph == 2);
        Assert.Equal(0, follower.PageStart(0));
        Assert.Equal("page", follower.Words[follower.PageStart(1)].Key);
        Assert.Equal(1, follower.PageOf(follower.PageStart(1)));
        Assert.Equal(0, follower.PageOf(3));
    }

    [Theory]
    [InlineData("---", true)]
    [InlineData("  -----  ", true)]
    [InlineData("--", false)]
    [InlineData("- - -", false)]
    [InlineData("--- more", false)]
    public void APageBreakIsALineOfDashes(string line, bool isBreak) => Assert.Equal(isBreak, ScriptFollower.IsPageBreak(line));

    [Fact]
    public void ScriptWithoutBreaksIsOnePage()
    {
        var follower = new ScriptFollower("One line.\nAnother.");

        Assert.Equal([0], follower.PageStarts);
        Assert.Equal(0, follower.PageStart(5));
    }

    [Fact]
    public void SentencesStepForwardAndBack()
    {
        var follower = new ScriptFollower(Script);
        // Hello(0) there.(1) How(2) are(3) you?(4) | I(5) am(6) fine!(7) Thanks(8) for(9) asking.(10) | Page(11) ...
        Assert.Equal(2, follower.SentenceFrom(0, forward: true));
        Assert.Equal(5, follower.SentenceFrom(2, forward: true));
        Assert.Equal(8, follower.SentenceFrom(6, forward: true));
        Assert.Equal(11, follower.SentenceFrom(9, forward: true));
        // Back from the middle of a sentence is its start; from its start, the one before.
        Assert.Equal(8, follower.SentenceFrom(9, forward: false));
        Assert.Equal(5, follower.SentenceFrom(8, forward: false));
        Assert.Equal(0, follower.SentenceFrom(0, forward: false));
        // Past the last sentence: the last word.
        Assert.Equal(follower.Words.Count - 1, follower.SentenceFrom(follower.Words.Count - 1, forward: true));
    }

    [Fact]
    public void QuotesAfterAFullStopStillEndASentence()
    {
        var follower = new ScriptFollower("She said \"stop.\" Then we left.");

        Assert.Equal(3, follower.SentenceFrom(0, forward: true));
    }

    [Fact]
    public void AJumpIsMarkedAndExpectedNext()
    {
        var follower = new ScriptFollower(Script);

        Assert.True(follower.JumpTo(5));
        Assert.Equal(5, follower.Current);
        // Nothing matched yet: the mark stays where the jump put it.
        follower.Hear("um", isFinal: false);
        Assert.Equal(5, follower.Current);
        // Reading on from the tapped word follows from there.
        follower.Hear("I am fine", isFinal: true);
        Assert.Equal(7, follower.Current);
        follower.Hear("thanks for", isFinal: false);
        Assert.Equal(9, follower.Current);
    }

    [Fact]
    public void AJumpIsKeptToTheScript()
    {
        var follower = new ScriptFollower(Script);

        follower.JumpTo(1000);

        Assert.Equal(follower.Words.Count - 1, follower.Current);
        Assert.True(follower.IsAtEnd);
        Assert.False(new ScriptFollower("").JumpTo(0));
    }

    [Fact]
    public void HearingTheLastWordIsTheEnd()
    {
        var follower = new ScriptFollower("Short and sweet.");

        follower.Hear("short and", isFinal: false);
        Assert.False(follower.IsAtEnd);
        follower.Hear("short and sweet", isFinal: true);
        Assert.True(follower.IsAtEnd);
    }

    [Fact]
    public void FollowingStillWorksAsBefore()
    {
        var follower = new ScriptFollower("The quick brown fox jumps over the lazy dog");

        follower.Hear("the quick brown", isFinal: true);
        Assert.Equal(2, follower.Current);
        // A new utterance carries on from where the last ended; revisions are aligned again from there.
        follower.Hear("fox jumped", isFinal: false);
        Assert.Equal(3, follower.Current);
        follower.Hear("fox jumps over", isFinal: true);
        Assert.Equal(5, follower.Current);
    }

    [Fact]
    public void ATapFindsTheWordAtItsShareOfTheLine()
    {
        var follower = new ScriptFollower("alpha beta gamma delta");

        Assert.Equal(0, follower.WordAt(0, 0));
        Assert.Equal(1, follower.WordAt(0, 0.3));
        Assert.Equal(2, follower.WordAt(0, 0.55));
        Assert.Equal(3, follower.WordAt(0, 1));
    }

    [Fact]
    public void ATapOnALineWithoutWordsFindsTheNextWord()
    {
        var follower = new ScriptFollower("first\n\n---\nsecond");

        Assert.Equal(1, follower.WordAt(1, 0.5));
        Assert.Equal(1, follower.WordAt(2, 0.5));
        Assert.Equal(-1, follower.WordAt(9, 0.5));
    }

    [Theory]
    [InlineData("Space", PrompterMove.Toggle)]
    [InlineData("Left", PrompterMove.PreviousSentence)]
    [InlineData("Right", PrompterMove.NextSentence)]
    [InlineData("Shift+Left", PrompterMove.PreviousWord)]
    [InlineData("Shift+Right", PrompterMove.NextWord)]
    [InlineData("Up", PrompterMove.ScreenUp)]
    [InlineData("Down", PrompterMove.ScreenDown)]
    [InlineData("Primary+Up", PrompterMove.Start)]
    [InlineData("Primary+Left", PrompterMove.PreviousPage)]
    [InlineData("Primary+Right", PrompterMove.NextPage)]
    [InlineData("Escape", PrompterMove.Stop)]
    [InlineData("Primary+q", PrompterMove.None)]
    [InlineData("a", PrompterMove.None)]
    public void KeysMoveThePlace(string key, PrompterMove move) => Assert.Equal(move, PrompterKeys.Move(key));

    [Fact]
    public void AVoiceIsHeardForAMomentAfterItsLastWords()
    {
        var pacer = new VoicePacer();
        var start = new DateTimeOffset(2026, 12, 17, 9, 0, 0, TimeSpan.Zero);

        Assert.False(pacer.IsSpeaking(start));
        pacer.Heard("hello", start);
        Assert.True(pacer.IsSpeaking(start.AddSeconds(1)));
        Assert.False(pacer.IsSpeaking(start + VoicePacer.Hold + TimeSpan.FromMilliseconds(1)));
    }

    [Fact]
    public void ARepeatedResultIsNotAVoice()
    {
        var pacer = new VoicePacer();
        var start = new DateTimeOffset(2026, 12, 17, 9, 0, 0, TimeSpan.Zero);

        pacer.Heard("hello there", start);
        // The recognizer sends its last result again as it ends: that isn't someone still speaking.
        pacer.Heard("hello there", start.AddSeconds(1));
        Assert.False(pacer.IsSpeaking(start.AddSeconds(2)));
        pacer.Heard("", start.AddSeconds(2));
        Assert.False(pacer.IsSpeaking(start.AddSeconds(2)));
        // A new utterance that starts with the same words is new.
        pacer.Ended();
        pacer.Heard("hello there", start.AddSeconds(3));
        Assert.True(pacer.IsSpeaking(start.AddSeconds(3)));
    }

    [Fact]
    public void NotesBecomeAPageASlide()
    {
        var script = PrompterFiles.FromNotes(
        [
            new SlideNotes("Title", "Welcome.\r\nThis is the first slide."),
            new SlideNotes("No notes", null),
            new SlideNotes(null, "  Second page.  "),
            new SlideNotes(null, "Third\n---\nstill third")
        ]);

        Assert.Equal("Welcome.\nThis is the first slide.\n---\nSecond page.\n---\nThird\nstill third", script);
        Assert.Equal(3, new ScriptFollower(script).PageStarts.Count);
    }

    [Fact]
    public void NoNotesIsNoScript() => Assert.Equal("", PrompterFiles.FromNotes([new SlideNotes("A", null), new SlideNotes("B", "  ")]));

    [Fact]
    public void AFileKeepsItsLinesAsTheTeleprompterDoes() => Assert.Equal("one\ntwo\nthree", PrompterFiles.FromFile("one\r\ntwo\rthree"));
}

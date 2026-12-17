using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>What an episode is turned into as text: subtitles, YouTube's chapters, the AI's answer read back, the links typed, the Markdown.</summary>
public sealed class EpisodeTextTests
{
    [Theory]
    [InlineData(0, false, "00:00")]
    [InlineData(65.9, false, "01:05")]
    [InlineData(3723, false, "1:02:03")]
    [InlineData(65, true, "0:01:05")]
    public void TimeShowsHoursOnlyWhenThereAreAny(double seconds, bool hours, string expected)
        => Assert.Equal(expected, EpisodeText.Time(seconds, hours));

    [Theory]
    [InlineData("02:03", 123.0)]
    [InlineData("1:02:03", 3723.0)]
    [InlineData("45", 45.0)]
    [InlineData("1:2:3:4", null)]
    [InlineData("soon", null)]
    [InlineData("", null)]
    public void ParseTimeReadsWhatTheModelWrites(string text, double? expected)
        => Assert.Equal(expected, EpisodeText.ParseTime(text));

    [Fact]
    public void SrtNumbersCuesAndWrapsLongLines()
    {
        var srt = EpisodeText.Srt(
        [
            new EpisodeLine(0, 2.5, "Hello"),
            new EpisodeLine(2.5, 2.5, " "),
            new EpisodeLine(3723.25, 3725, "This is a rather long line of speech that goes on past forty two characters")
        ]);

        var expected = "1\n00:00:00,000 --> 00:00:02,500\nHello\n\n"
            + "2\n01:02:03,250 --> 01:02:05,000\nThis is a rather long line of speech that\ngoes on past forty two characters\n\n";
        Assert.Equal(expected, srt);
    }

    [Fact]
    public void ChaptersAreMadeToFitYouTube()
    {
        var chapters = EpisodeText.FitChapters(
        [
            new EpisodeChapter(95, "Second"),
            new EpisodeChapter(3, "Welcome"),
            new EpisodeChapter(100, "Too close"),
            new EpisodeChapter(400, "  "),
            new EpisodeChapter(5000, "Past the end"),
            new EpisodeChapter(200.7, "Third")
        ], duration: 600);

        Assert.Equal([new EpisodeChapter(0, "Welcome"), new EpisodeChapter(95, "Second"), new EpisodeChapter(200, "Third")], chapters);
        Assert.Equal("00:00 Welcome\n01:35 Second\n03:20 Third", EpisodeText.ChapterList(chapters));
    }

    [Fact]
    public void ChapterListUsesHoursThroughoutWhenAnyHasThem()
        => Assert.Equal("0:00:00 Start\n1:00:05 Late", EpisodeText.ChapterList([new EpisodeChapter(0, "Start"), new EpisodeChapter(3605, "Late")]));

    [Fact]
    public void ReadsTheAnswerAroundFencesAndWords()
    {
        const string answer = """
            Here you go:
            ```json
            {
              "titles": ["One", " Two ", 3],
              "description": "Long one.",
              "shortDescription": "Short.",
              "chapters": [{"start": "00:00", "title": "Intro"}, {"start": "2:05", "title": "Main"}, {"start": 400, "title": "End"}, {"title": "No start"}],
              "tags": ["a", "b"],
            }
            ```
            """;

        var writing = EpisodeText.ReadAnswer(answer, duration: 600);

        Assert.NotNull(writing);
        Assert.Equal(["One", "Two"], writing.Titles);
        Assert.Equal("Long one.", writing.Description);
        Assert.Equal("Short.", writing.ShortDescription);
        Assert.Equal([new EpisodeChapter(0, "Intro"), new EpisodeChapter(125, "Main"), new EpisodeChapter(400, "End")], writing.Chapters);
        Assert.Equal(["a", "b"], writing.Tags);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("I can't help with that.")]
    [InlineData("{ not json }")]
    [InlineData("[1, 2]")]
    public void AnAnswerWithoutAnObjectIsNotRead(string? answer)
        => Assert.Null(EpisodeText.ReadAnswer(answer, 600));

    [Fact]
    public void LinksAreTheWebLinksTypedOnceEach()
    {
        var links = EpisodeText.Links("""
            https://www.youtube.com/watch?v=abc
            not a link, ftp://example.com/file.mp3
            <https://www.youtube.com/@channel/videos> https://www.youtube.com/watch?v=abc
            http://example.com/show.mp3
            """);

        Assert.Equal(["https://www.youtube.com/watch?v=abc", "https://www.youtube.com/@channel/videos", "http://example.com/show.mp3"], links);
    }

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ", EpisodeLinkKind.Video)]
    [InlineData("https://youtu.be/dQw4w9WgXcQ", EpisodeLinkKind.Video)]
    [InlineData("https://www.youtube.com/shorts/dQw4w9WgXcQ", EpisodeLinkKind.Video)]
    [InlineData("https://m.youtube.com/watch?v=dQw4w9WgXcQ&list=PLOU2XLYxmsIJGErt5rrCqaSGTMyyqNt2H", EpisodeLinkKind.Video)]
    [InlineData("https://www.youtube.com/playlist?list=PLOU2XLYxmsIJGErt5rrCqaSGTMyyqNt2H", EpisodeLinkKind.Playlist)]
    [InlineData("https://www.youtube.com/@SomeChannel", EpisodeLinkKind.Channel)]
    [InlineData("https://www.youtube.com/@SomeChannel/videos", EpisodeLinkKind.Channel)]
    [InlineData("https://www.youtube.com/channel/UCSJ4gkVC6NrvII8umztf0Ow", EpisodeLinkKind.Channel)]
    [InlineData("https://www.youtube.com/c/SomeChannel", EpisodeLinkKind.Channel)]
    [InlineData("https://example.com/show.mp3", EpisodeLinkKind.Other)]
    [InlineData("https://example.com/watch?v=dQw4w9WgXcQ&list=PLOU2XLYxmsIJGErt5rrCqaSGTMyyqNt2H", EpisodeLinkKind.Other)]
    [InlineData("https://vimeo.com/123456", EpisodeLinkKind.Other)]
    public void YouTubeLinksAreToldApart(string url, EpisodeLinkKind kind)
        => Assert.Equal(kind, EpisodeYouTube.Kind(url));

    [Theory]
    [InlineData("https://youtu.be/dQw4w9WgXcQ", "https://www.youtube.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ&list=UU4QobU6STFB0P71PMvOGN5A&index=1", "https://www.youtube.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/shorts/dQw4w9WgXcQ", "https://www.youtube.com/watch?v=dQw4w9WgXcQ")]
    [InlineData("https://www.youtube.com/@SomeChannel", "https://www.youtube.com/@SomeChannel")]
    [InlineData("https://example.com/show.mp3", "https://example.com/show.mp3")]
    public void AVideoIsAlwaysTheSameLink(string url, string canonical)
        => Assert.Equal(canonical, EpisodeYouTube.Canonical(url));

    [Theory]
    [InlineData("audio/mpeg", ".mp3")]
    [InlineData("Audio/X-M4A", ".m4a")]
    [InlineData("video/mp4", ".mp4")]
    [InlineData("video/quicktime", ".mov")]
    [InlineData("text/html", null)]
    [InlineData("application/octet-stream", null)]
    [InlineData(null, null)]
    public void ADownloadsTypeGivesItsExtension(string? type, string? extension)
        => Assert.Equal(extension, EpisodeText.ExtensionOf(type));

    [Fact]
    public void TranscriptIsParagraphsWithTheirTimes()
    {
        var text = EpisodeText.Transcript(
        [
            new EpisodeLine(0, 5, "First."),
            new EpisodeLine(30, 35, "Still first."),
            new EpisodeLine(61, 65, "Second.")
        ]);

        Assert.Equal("[00:00] First. Still first.\n\n[01:01] Second.", text);
    }

    [Fact]
    public void MarkdownHasWhatWasWrittenThenTheTranscript()
    {
        var item = new EpisodeItem
        {
            Name = "Episode 12",
            Source = "https://www.youtube.com/watch?v=abc",
            Duration = 125,
            Titles = ["A", "B"],
            Description = "About it.",
            Chapters = [new EpisodeChapter(0, "Intro"), new EpisodeChapter(60, "Main")],
            Tags = ["x", "y"],
            Lines = [new EpisodeLine(0, 2, "Hi.")]
        };
        var headings = new EpisodeHeadings("Source", "Length", "Titles", "Description", "Short description", "Chapters", "Tags", "Transcript");

        var expected = """
            # Episode 12

            - Source: https://www.youtube.com/watch?v=abc
            - Length: 02:05

            ## Titles

            1. A
            2. B

            ## Description

            About it.

            ## Chapters

            ```
            00:00 Intro
            01:00 Main
            ```

            ## Tags

            x, y

            ## Transcript

            [00:00] Hi.

            """;
        Assert.Equal(expected.ReplaceLineEndings("\n"), EpisodeText.Markdown(item, headings));
    }

    [Theory]
    [InlineData("Show: Part 1/2?", "Show- Part 1-2")]
    [InlineData("...", "Episode")]
    public void FileNamesAreSafeEverywhere(string name, string expected)
        => Assert.Equal(expected, EpisodeText.FileName(name));
}

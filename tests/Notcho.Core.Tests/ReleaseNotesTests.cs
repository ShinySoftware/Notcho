using Notcho.Services;

namespace Notcho.Core.Tests;

public class ReleaseNotesTests
{
    static AppRelease Release(string name, string version = "4.0.0") => new(version, name, "", DateTimeOffset.Now, false, new Uri("https://example.com"), new Uri("https://example.com/a.zip"));

    [Theory]
    [InlineData("Notcho 4.0.0: The works", "The works")]
    [InlineData("Notcho 4.0.0", "")]
    [InlineData("notcho 4.0.0 - The works", "The works")]
    [InlineData("Something else", "Something else")]
    public void HeadlineComesFromTheName(string name, string headline) => Assert.Equal(headline, Release(name).Headline);

    [Fact]
    public void TidyDropsGitHubsChangelogLink()
    {
        var notes = "## New\r\n- A thing\r\n\r\n**Full Changelog**: https://github.com/ShinySoftware/Notcho/compare/v3.0.1...v3.0.2";
        Assert.Equal("## New\n- A thing", UpdateService.Tidy(notes));
        Assert.Equal("", UpdateService.Tidy("**Full Changelog**: https://github.com/ShinySoftware/Notcho/compare/v3.0.1...v3.0.2"));
    }
}

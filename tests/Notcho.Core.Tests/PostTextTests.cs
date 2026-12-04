using Notcho.Services;

namespace Notcho.Core.Tests;

public class PostTextTests
{
    static readonly PostPerson Jon = new("Jon", "Jon", "Smith", "jonsmith", "jon.dev", "Jonathan Smith", "", "123456789012345678");
    static readonly PostPerson Ana = new("ana", "Ana", "García", "", "ana", "", "Ana G", "ana_g");
    static readonly IReadOnlyList<PostPerson> People = [Jon, Ana];

    [Theory]
    [InlineData(PostPlatform.X, "Thanks @jonsmith and Ana García!")]
    [InlineData(PostPlatform.Bluesky, "Thanks @jon.dev and @ana.bsky.social!")]
    [InlineData(PostPlatform.LinkedIn, "Thanks Jonathan Smith and Ana García!")]
    [InlineData(PostPlatform.Facebook, "Thanks Jon Smith and Ana G!")]
    [InlineData(PostPlatform.Discord, "Thanks <@123456789012345678> and @ana_g!")]
    public void EachNetworkGetsItsOwnMention(PostPlatform platform, string expected)
        => Assert.Equal(expected, PostText.Render("Thanks @Jon and @ANA!", People, platform));

    [Fact]
    public void OnlyKnownAliasesChange()
        => Assert.Equal("@nobody, me@jon.com and @jonsmith.", PostText.Render("@nobody, me@jon.com and @Jon.", People, PostPlatform.X));

    [Fact]
    public void NoNameFallsBackToTheAlias()
    {
        var bare = new PostPerson("bob", "", "", "", "", "", "", "");
        Assert.Equal("hi bob", PostText.Render("hi @bob", [bare], PostPlatform.X));
    }

    [Fact]
    public void MentionedListsEachPersonOnce()
        => Assert.Equal([Jon], PostText.Mentioned("@Jon and @jon, not @someone", People));

    [Fact]
    public void XCountsLinksAs23AndWideCharactersAs2()
    {
        Assert.Equal(5, PostText.Count("hello", PostPlatform.X));
        Assert.Equal(4 + 23, PostText.Count("see https://example.com/a/very/long/path/indeed", PostPlatform.X));
        Assert.Equal(4, PostText.Count("日本", PostPlatform.X));
        Assert.Equal(2, PostText.Count("👍", PostPlatform.X));
    }

    [Fact]
    public void BlueskyCountsWhatReadsAsOneCharacter()
        => Assert.Equal(2, PostText.Count("👍🏽!", PostPlatform.Bluesky));

    [Theory]
    [InlineData(PostPlatform.X, 280)]
    [InlineData(PostPlatform.Bluesky, 300)]
    [InlineData(PostPlatform.LinkedIn, 3000)]
    [InlineData(PostPlatform.Facebook, 63206)]
    [InlineData(PostPlatform.Discord, 2000)]
    public void EachNetworkHasItsLimit(PostPlatform platform, int limit) => Assert.Equal(limit, PostText.Limit(platform));

    [Fact]
    public void DiscordCountsCodePoints()
        => Assert.Equal(2, PostText.Count("👍🏽", PostPlatform.Discord));

    [Theory]
    [InlineData("@Jon_Smith", "jon_smith")]
    [InlineData("https://discord.com/users/123456789012345678", "123456789012345678")]
    [InlineData(" 123456789012345678 ", "123456789012345678")]
    public void DiscordUsernamesAndIds(string typed, string kept) => Assert.Equal(kept, PostText.CleanDiscord(typed));

    [Theory]
    [InlineData("Jon", true)]
    [InlineData("jon.smith", true)]
    [InlineData("jon_2", true)]
    [InlineData("jon.", false)]
    [InlineData("jon smith", false)]
    [InlineData("", false)]
    public void Aliases(string alias, bool valid) => Assert.Equal(valid, PostText.AliasPattern().IsMatch(alias));

    [Theory]
    [InlineData("@jonsmith", "jonsmith")]
    [InlineData("https://x.com/jonsmith", "jonsmith")]
    [InlineData("twitter.com/jonsmith?s=20", "jonsmith")]
    [InlineData("https://bsky.app/profile/jon.bsky.social", "jon.bsky.social")]
    [InlineData("  jon.dev ", "jon.dev")]
    public void HandlesComeOutOfProfileLinks(string typed, string handle) => Assert.Equal(handle, PostText.CleanHandle(typed));

    [Fact]
    public void NamesGiveAnAliasAndSplitInTwo()
    {
        Assert.Equal("Jon", PostText.AliasFrom("Jon Smith"));
        Assert.Equal("OBrien", PostText.AliasFrom("O'Brien"));
        Assert.Equal(("Mary", "Ann Lee"), PostText.SplitName("Mary  Ann Lee"));
        Assert.Equal(("Cher", ""), PostText.SplitName("Cher"));
    }
}

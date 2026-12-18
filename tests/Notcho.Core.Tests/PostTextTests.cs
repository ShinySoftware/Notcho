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

    [Theory]
    [InlineData(PostPlatform.X, "@jonsmith", "https://x.com/jonsmith")]
    [InlineData(PostPlatform.X, "https://twitter.com/jonsmith?s=20", "https://x.com/jonsmith")]
    [InlineData(PostPlatform.Bluesky, "jon", "https://bsky.app/profile/jon.bsky.social")]
    [InlineData(PostPlatform.Bluesky, "bsky.app/profile/jon.dev", "https://bsky.app/profile/jon.dev")]
    [InlineData(PostPlatform.Discord, "123456789012345678", "https://discord.com/users/123456789012345678")]
    [InlineData(PostPlatform.LinkedIn, "Jonathan Smith", "https://www.linkedin.com/search/results/people/?keywords=Jonathan%20Smith")]
    [InlineData(PostPlatform.Facebook, "", "https://www.facebook.com/search/people/?q=Jon%20Smith")]
    [InlineData(PostPlatform.LinkedIn, "allan-ritchie-44b58b3", "https://www.linkedin.com/in/allan-ritchie-44b58b3")]
    [InlineData(PostPlatform.Facebook, "allan.ritchie2", "https://www.facebook.com/allan.ritchie2")]
    [InlineData(PostPlatform.Facebook, "Cher", "https://www.facebook.com/search/people/?q=Cher")]
    [InlineData(PostPlatform.LinkedIn, "https://www.linkedin.com/in/jon-smith/", "https://www.linkedin.com/in/jon-smith/")]
    public void ProfileLinksToCheckAHandle(PostPlatform platform, string typed, string url)
        => Assert.Equal(url, PostText.ProfileUrl(platform, typed, "Jon Smith"));

    [Theory]
    [InlineData(PostPlatform.X, " @ ")]
    [InlineData(PostPlatform.Bluesky, "")]
    [InlineData(PostPlatform.Discord, "jon_smith")]
    [InlineData(PostPlatform.LinkedIn, "")]
    public void NothingToCheckHasNoLink(PostPlatform platform, string typed)
        => Assert.Null(PostText.ProfileUrl(platform, typed, ""));
}

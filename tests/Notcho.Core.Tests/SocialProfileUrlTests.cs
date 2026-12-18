using Notcho.Services;

namespace Notcho.Core.Tests;

public class SocialProfileUrlTests
{
    [Theory]
    [InlineData(SocialNetwork.Bluesky, "jon", "https://bsky.app/profile/jon.bsky.social")]
    [InlineData(SocialNetwork.Bluesky, "https://bsky.app/profile/jon.dev/post/123", "https://bsky.app/profile/jon.dev")]
    [InlineData(SocialNetwork.X, "@jonsmith", "https://x.com/jonsmith")]
    [InlineData(SocialNetwork.X, "twitter.com/jonsmith?s=20", "https://x.com/jonsmith")]
    public void TheAccountsPageToCheckIt(SocialNetwork network, string typed, string url)
        => Assert.Equal(url, SocialService.ProfileUrl(network, typed));

    [Fact]
    public void NothingTypedHasNoPage() => Assert.Null(SocialService.ProfileUrl(SocialNetwork.X, " @ "));
}

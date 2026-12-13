using Notcho.Chips;
using Notcho.Services.Deck;

namespace Notcho.Deck.Tests;

/// <summary>What each paired phone is allowed: what was set, else how each grant starts, and what came before grants.</summary>
public sealed class PhoneGrantsTests
{
    [Fact]
    public void AGrantNotSetForAPhoneFollowsHowItStarts()
    {
        var set = PhoneGrants.Read(["d1|input|1", "d2|draw|0", "broken", "|x|1"]);

        Assert.Equal(2, set.Count);
        Assert.True(set[("d1", "input")]);
        Assert.False(set[("d2", "draw")]);
        Assert.Equal("d3|draw|1", PhoneGrants.Format("d3", "draw", true));
    }

    [Fact]
    public void TheLastLineForAPhoneAndGrantWins()
        => Assert.False(PhoneGrants.Read(["d1|input|1", "d1|input|0"])[("d1", "input")]);
}

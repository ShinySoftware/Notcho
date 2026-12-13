using Notcho.Chips;
using Notcho.Services;
using Notcho.Services.Deck;

namespace Notcho.Core.Tests;

/// <summary>Web pairing's grants: phones given mouse and keyboard before grants keep it, and a grant starts as it says.</summary>
public sealed class WebPairingTests
{
    sealed class Grant(string id, bool atFirst) : IWebGrant
    {
        public string Id => id;
        public string Name => id;
        public string Description => "";
        public string Symbol => "star";
        public bool AllowedAtFirst => atFirst;
    }

    [Fact]
    public void PhonesGivenMouseAndKeyboardBeforeGrantsKeepIt()
    {
        var settings = new DeckSettings();
        settings.Bind(new DrawTests.MemorySettings());
        settings.DeckInputDevices = ["d1"];
        var grants = new PhoneGrants(settings, [new Grant("input", false), new Grant("draw", true)]);

        Assert.True(grants.IsAllowed("d1", "input"));
        Assert.False(grants.IsAllowed("d2", "input"));
        // A grant never set for a phone starts as the grant says, for phones paired before it existed too.
        Assert.True(grants.IsAllowed("d1", "draw"));
        Assert.False(grants.IsAllowed("d1", "nobody-registered-this"));
    }

    [Fact]
    public void AllowingRefusingAndForgettingAPhone()
    {
        var settings = new DeckSettings();
        settings.Bind(new DrawTests.MemorySettings());
        var grants = new PhoneGrants(settings, [new Grant("input", false), new Grant("draw", true)]);
        var changes = 0;
        grants.Changed += (_, _) => changes++;

        grants.Allow("d1", "input", true);
        grants.Allow("d1", "draw", false);
        Assert.True(grants.IsAllowed("d1", "input"));
        Assert.False(grants.IsAllowed("d1", "draw"));
        Assert.Equal(2, changes);

        // Removed and paired again, it starts afresh.
        grants.Forget("d1");
        Assert.False(grants.IsAllowed("d1", "input"));
        Assert.True(grants.IsAllowed("d1", "draw"));
    }
}

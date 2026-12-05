using Notcho.Views;

namespace Notcho.Core.Tests;

public class HostTabsTests
{
    /// <summary>Its statics read each other as they're made: one declared after its first use is null, and the notch can't draw.</summary>
    [Fact]
    public void Statics_AllMade()
    {
        Assert.Equal(["Previous", "PlayPause", "Next"], HostTabs.MusicButtons.Select(b => b.Id));
        Assert.All(HostTabs.MusicButtons, b => Assert.False(String.IsNullOrEmpty(b.Name)));
        Assert.False(String.IsNullOrEmpty(HostTabs.AllTabs.Name));
    }
}

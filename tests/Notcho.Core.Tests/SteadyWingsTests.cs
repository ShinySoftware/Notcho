using Notcho.Views;

namespace Notcho.Core.Tests;

/// <summary>The closed notch keeps its width as what it shows comes and goes (see <see cref="SteadyWings"/>).</summary>
public sealed class SteadyWingsTests
{
    static readonly DateTimeOffset Now = new(2026, 12, 21, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void AWingWidensByAWholeStep()
        => Assert.Equal((120, 80), new SteadyWings().Hold(101, 80, Now));

    /// <summary>Something small fits in the room there is, and its going leaves the width as it was.</summary>
    [Fact]
    public void ItStaysAsWideOnceWhatNeededItHasGone()
    {
        var wings = new SteadyWings();
        wings.Hold(90, 90, Now);

        Assert.Equal((120, 120), wings.Hold(115, 90, Now.AddMinutes(1)));
        Assert.Equal((160, 120), wings.Hold(130, 90, Now.AddMinutes(2)));
        Assert.Equal((160, 120), wings.Hold(90, 90, Now.AddMinutes(3)));
    }

    [Fact]
    public void AWidthNotNeededForAWhileIsLetGoOf()
    {
        var wings = new SteadyWings();
        wings.Hold(200, 90, Now);
        wings.Hold(200, 90, Now.AddMinutes(8));

        Assert.Equal((200, 120), wings.Hold(90, 90, Now.AddMinutes(17)));
        Assert.Equal((120, 120), wings.Hold(90, 90, Now.AddMinutes(18)));
    }

    [Fact]
    public void AChangeInSettingsFitsAtOnce()
    {
        var wings = new SteadyWings();
        wings.Hold(200, 200, Now);
        wings.Reset();

        Assert.Equal((40, 0), wings.Hold(30, 0, Now));
    }
}

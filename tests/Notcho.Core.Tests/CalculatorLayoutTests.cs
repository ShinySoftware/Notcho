using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>The calculator filling the panel: its parts add up to the height given, and its text grows with them.</summary>
public class CalculatorLayoutTests
{
    [Theory]
    [InlineData(200)]
    [InlineData(400)]
    [InlineData(700)]
    public void TheDisplayAndTheKeysFillTheHeight(double height)
        => Assert.Equal(height, CalculatorLayout.Display(height) + CalculatorLayout.Spacing + CalculatorLayout.Keypad(height));

    [Fact]
    public void KeysTextGrowsWithThem()
        => Assert.True(CalculatorLayout.KeyText(600, CalculatorLayout.Keypad(600)) > CalculatorLayout.KeyText(600, CalculatorLayout.Keypad(300)));

    [Fact]
    public void NarrowKeysHaveSmallerText()
        => Assert.True(CalculatorLayout.KeyText(180, 400) < CalculatorLayout.KeyText(600, 400));

    [Fact]
    public void ALongAnswerIsSmallerSoItAllShows()
    {
        var shorter = CalculatorLayout.Answer(360, 135, 3);
        var longer = CalculatorLayout.Answer(360, 135, 20);

        Assert.True(longer < shorter);
        Assert.True(longer * 0.6 * 20 <= 360);
    }
}

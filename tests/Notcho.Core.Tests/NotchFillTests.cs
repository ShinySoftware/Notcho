using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>The notch's fills as Settings saves them, Liquid Glass among them.</summary>
public class NotchFillTests
{
    [Fact]
    public void LiquidGlassIsSavedAndReadBack()
    {
        var fill = new NotchFill(NotchFillKind.LiquidGlass, Color.FromArgb("#0A5BC4"), Color.FromArgb("#0A5BC4"));
        var read = NotchFill.Parse(fill.Serialize());
        Assert.Equal(NotchFillKind.LiquidGlass, read.Kind);
        Assert.True(read.IsLiquidGlass);
        Assert.Equal(fill.From.ToArgbHex(), read.From.ToArgbHex());
    }

    [Fact]
    public void LiquidGlassPaintsTheBorderClear()
    {
        // The glass is the head's own view under the Border, so the Border itself has nothing on it.
        var fill = new NotchFill(NotchFillKind.LiquidGlass, Colors.Black, Colors.Black);
        Assert.Equal(0, fill.Top.Alpha);
    }

    [Fact]
    public void AnUnknownKindReadsAsBlack()
        => Assert.Equal(NotchFill.Black, NotchFill.Parse("Plasma|#000000|#000000"));
}

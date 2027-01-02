using Notcho.Services;
using Notcho.Views;

namespace Notcho.Core.Tests;

public sealed class PaperLookTests
{
    [Fact]
    public void PaperIsCreamByDayAndItsWarmDarkAtNight()
    {
        var day = NotchFill.PaperFill.For(canFrost: true, canLiquid: false, light: true);
        Assert.Equal(NotchFillKind.Gradient, day.Kind);
        Assert.Equal(NotchFill.PaperLightTop.ToArgbHex(), day.Top.ToArgbHex());
        Assert.Equal(NotchFill.PaperLightBottom.ToArgbHex(), day.Bottom.ToArgbHex());
        var night = NotchFill.PaperFill.For(canFrost: true, canLiquid: false);
        Assert.Equal(NotchFill.PaperTop.ToArgbHex(), night.Top.ToArgbHex());
        Assert.Equal(NotchFill.PaperBottom.ToArgbHex(), night.Bottom.ToArgbHex());
    }

    [Fact]
    public void ATopBandOfPaperIsCreamByDayToo()
    {
        var band = NotchFill.PaperFill.TopOnly();
        Assert.Equal(NotchFillKind.Paper, band.Kind);
        var day = band.For(false, false, light: true);
        Assert.Equal(NotchFill.PaperLightTop.ToArgbHex(), day.Top.ToArgbHex());
        Assert.Equal(NotchFill.PaperLightTop.ToArgbHex(), day.Bottom.ToArgbHex());
    }

    [Fact]
    public void WordsAreShadowedOverClearAndInkOnlyOnCream()
    {
        Assert.Equal(TextLook.Shadowed, NotchFill.SeeThrough.TextLook(light: false));
        Assert.Equal(TextLook.Shadowed, NotchFill.SeeThrough.TextLook(light: true));
        Assert.Equal(TextLook.Ink, NotchFill.PaperFill.TextLook(light: true));
        Assert.Equal(TextLook.Plain, NotchFill.PaperFill.TextLook(light: false));
        Assert.Equal(TextLook.Plain, NotchFill.Black.TextLook(light: true));
    }

    [Fact]
    public void TheDarkPaletteBecomesInkAndBackAndAccentsStay()
    {
        var ink = SurfaceText.Mapped(Ui.Text, ink: true)!;
        Assert.True(ink.GetLuminosity() < 0.2f);
        Assert.Equal(Ui.Text.ToArgbHex(), SurfaceText.Mapped(ink, ink: false)!.ToArgbHex());
        Assert.True(SurfaceText.Mapped(Ui.Surface, ink: true)!.GetLuminosity() > 0.8f);
        Assert.Null(SurfaceText.Mapped(Ui.Green, ink: true));
        Assert.Null(SurfaceText.Mapped(null, ink: true));
    }
}

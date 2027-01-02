using Notcho.Platform;

namespace Notcho.Core.Tests;

/// <summary>How the Linux head's X11 capture reads raw events: XTest's devices told from the person's own, and the buttons.</summary>
public sealed class X11InputRulesTests
{
    [Theory]
    [InlineData("Virtual core XTEST pointer", true)]
    [InlineData("Virtual core XTEST keyboard", true)]
    [InlineData("Logitech USB Receiver Mouse", false)]
    [InlineData("AT Translated Set 2 keyboard", false)]
    [InlineData("xwayland-pointer:16", false)]
    public void XTestsDevices_AreNotchosOwn(string name, bool xtest) => Assert.Equal(xtest, X11InputRules.IsXTest(name));

    [Theory]
    [InlineData(1, 0)]
    [InlineData(3, 1)]
    [InlineData(2, 2)]
    [InlineData(8, 3)]
    [InlineData(9, 4)]
    public void Buttons_AsNotchosOwn(int x11, int notcho) => Assert.Equal(notcho, X11InputRules.ButtonOf(x11));

    [Fact]
    public void TheWheel_IsNotches_NeverAButton()
    {
        Assert.Null(X11InputRules.ButtonOf(4));
        Assert.Equal((0, 1), X11InputRules.Wheel(5));
        Assert.Equal((0, -1), X11InputRules.Wheel(4));
        Assert.Equal((1, 0), X11InputRules.Wheel(7));
        Assert.Null(X11InputRules.Wheel(1));
    }
}

using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>
/// The Linux head's keys away from X11 and D-Bus: which way a session sees keys, Notcho's key names as the kernel's codes
/// and the portal's triggers, X11's modifier masks, keys as they're shown, and text as the keysyms that type it.
/// </summary>
public sealed class LinuxKeysTests
{
    [Theory]
    [InlineData("wayland", null, ":0", LinuxInputBackend.Portal)]
    [InlineData(null, "wayland-0", ":0", LinuxInputBackend.Portal)]
    [InlineData("x11", "wayland-0", ":0", LinuxInputBackend.Portal)]
    [InlineData("x11", null, ":0", LinuxInputBackend.X11)]
    [InlineData(null, null, ":1", LinuxInputBackend.X11)]
    [InlineData("tty", null, null, LinuxInputBackend.None)]
    [InlineData(null, "", "", LinuxInputBackend.None)]
    public void Backend_WaylandGoesThroughThePortalEvenWithXWayland(string? session, string? wayland, string? display, LinuxInputBackend expected)
        => Assert.Equal(expected, LinuxKeys.Backend(session, wayland, display));

    [Fact]
    public void X11Bindings_AreKeyBindings_RightControlFirst()
    {
        Assert.Equal("RightControl", LinuxKeys.X11Bindings[0]);
        Assert.All(LinuxKeys.X11Bindings, name => Assert.NotNull(KeyBinding.Find(name)));
        Assert.All(LinuxKeys.X11Bindings, name => Assert.NotNull(LinuxKeys.Code(name)));
        Assert.DoesNotContain("Fn", LinuxKeys.X11Bindings);
    }

    [Fact]
    public void PortalBindings_AreOnlyKeysADesktopCanBind()
    {
        Assert.Equal(["F13", "F14", "F15", "F16", "F17", "F18", "F19"], LinuxKeys.PortalBindings);
        Assert.All(LinuxKeys.PortalBindings, name => Assert.NotNull(KeyBinding.Find(name)));
    }

    [Theory]
    [InlineData("RightControl", 97)]
    [InlineData("RightOption", 100)]
    [InlineData("RightShift", 54)]
    [InlineData("RightCommand", 126)]
    [InlineData("F13", 183)]
    [InlineData("F19", 189)]
    [InlineData("Escape", 1)]
    [InlineData("Left", 105)]
    [InlineData("a", 30)]
    [InlineData("Delete", 14)]
    [InlineData("[", 26)]
    public void Code_IsTheKernelsForTheKeysPlace(string name, int code)
    {
        Assert.Equal(code, LinuxKeys.Code(name));
        Assert.Equal(code + 8, LinuxKeys.X11Code(code));
        Assert.Equal(code, LinuxKeys.FromX11Code(LinuxKeys.X11Code(code)));
    }

    [Fact]
    public void Code_KnowsEveryShortcutKey()
        => Assert.All(KeyShortcuts.Keys, key => Assert.NotNull(LinuxKeys.Code(key)));

    [Fact]
    public void Code_IsNullForANameItDoesntKnow()
        => Assert.Null(LinuxKeys.Code("Hyper"));

    [Theory]
    [InlineData("F13", "F13")]
    [InlineData("Control+Option+Left", "CTRL+ALT+Left")]
    [InlineData("Control+Shift+Space", "CTRL+SHIFT+space")]
    [InlineData("Command+D", "LOGO+d")]
    [InlineData("Option+Delete", "ALT+BackSpace")]
    [InlineData("Control+PageUp", "CTRL+Page_Up")]
    [InlineData("Control+[", "CTRL+bracketleft")]
    public void PortalTrigger_IsWrittenAsTheShortcutsSpecSays(string binding, string trigger)
        => Assert.Equal(trigger, LinuxKeys.PortalTrigger(binding));

    [Theory]
    [InlineData("RightOption")]
    [InlineData("RightControl")]
    [InlineData("Fn")]
    [InlineData("Shift+A")]
    public void PortalTrigger_IsNullForWhatNoDesktopBinds(string binding)
        => Assert.Null(LinuxKeys.PortalTrigger(binding));

    [Fact]
    public void PortalTrigger_HasOneForEveryShortcutKey()
        => Assert.All(KeyShortcuts.Keys, key => Assert.NotNull(LinuxKeys.PortalTrigger($"Control+{key}")));

    [Fact]
    public void X11Masks_GoBothWays_LeavingOutTheLocks()
    {
        var all = KeyStrokeModifiers.Control | KeyStrokeModifiers.Option | KeyStrokeModifiers.Shift | KeyStrokeModifiers.Command;
        Assert.Equal(0x4Du, LinuxKeys.X11Mask(all));
        Assert.Equal(LinuxKeys.X11ShortcutMask, LinuxKeys.X11Mask(all));
        Assert.Equal(all, LinuxKeys.FromX11Mask(0x4D));
        // Caps Lock (0x02), Num Lock (Mod2, 0x10) and AltGr (Mod5, 0x80) aren't a shortcut's modifiers.
        Assert.Equal(KeyStrokeModifiers.Control, LinuxKeys.FromX11Mask(0x04 | 0x02 | 0x10 | 0x80));
    }

    [Fact]
    public void Stroke_NamesKeysAsTheOtherHeadsDo()
    {
        Assert.Equal(new KeyStroke(KeyStrokeModifiers.Control, "C"), LinuxKeys.Stroke(46, KeyStrokeModifiers.Control));
        Assert.Equal(new KeyStroke(KeyStrokeModifiers.None, "Return"), LinuxKeys.Stroke(28, KeyStrokeModifiers.None));
        Assert.Equal(new KeyStroke(KeyStrokeModifiers.None, "Return"), LinuxKeys.Stroke(96, KeyStrokeModifiers.None));
        Assert.Equal(new KeyStroke(KeyStrokeModifiers.None, "Delete"), LinuxKeys.Stroke(14, KeyStrokeModifiers.None));
        Assert.Equal(new KeyStroke(KeyStrokeModifiers.None, "ForwardDelete"), LinuxKeys.Stroke(111, KeyStrokeModifiers.None));
        Assert.Equal(new KeyStroke(KeyStrokeModifiers.None, "F5"), LinuxKeys.Stroke(63, KeyStrokeModifiers.None));
    }

    [Fact]
    public void Stroke_IsNullForAModifierOnItsOwn()
    {
        Assert.Null(LinuxKeys.Stroke(97, KeyStrokeModifiers.Control));
        Assert.Null(LinuxKeys.Stroke(42, KeyStrokeModifiers.Shift));
        Assert.True(LinuxKeys.IsModifier(126));
        Assert.False(LinuxKeys.IsModifier(183));
    }

    [Fact]
    public void TextKeysyms_AreLatin1AsThemselves_AndUnicodeAbove()
    {
        Assert.Equal([0x48u, 0x69u, 0x20u, 0xe9u], LinuxKeys.TextKeysyms("Hi é"));
        Assert.Equal([0x010020ACu], LinuxKeys.TextKeysyms("€"));
        Assert.Equal([0x0101F600u], LinuxKeys.TextKeysyms("😀"));
    }

    [Fact]
    public void TextKeysyms_NewLinesAndTabsAreKeys_OtherControlsAreLeftOut()
        => Assert.Equal([0x61u, 0xff0du, 0xff09u, 0x62u], LinuxKeys.TextKeysyms("a\r\n\tb\u0007"));
}

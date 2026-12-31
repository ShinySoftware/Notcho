using Notcho.Platform;

namespace Notcho.Linux;

/// <summary>
/// Keys pressed in the app in front on X11, through XTest, on a display connection opened for the purpose and closed
/// again, so GTK's is never used off its thread. Keys are found by keysym in the layout in use, so Ctrl+V is the key that
/// types V whatever the layout.
/// </summary>
static class X11Typing
{
    /// <summary>Ctrl+V: what was put on the clipboard goes in.</summary>
    public static bool Paste() => With(display =>
    {
        var control = Xlib.XKeysymToKeycode(display, LinuxKeys.ControlKeysym);
        var v = Xlib.XKeysymToKeycode(display, LinuxKeys.PasteKeysym);
        if (control == 0 || v == 0)
            return false;
        Press(display, control, true);
        Press(display, v, true);
        Press(display, v, false);
        Press(display, control, false);
        return true;
    });

    /// <summary>
    /// Types the text key by key, each character on the key that types it in the layout in use, with Shift where it's that
    /// key's second level. False, typing nothing, when a character isn't on any key that way (an é on a US layout): the
    /// caller pastes instead.
    /// </summary>
    public static bool Type(string text) => With(display =>
    {
        var keys = LinuxKeys.TextKeysyms(text).Select(keysym => Find(display, keysym)).ToList();
        if (keys.Any(k => k == null))
            return false;
        var shift = Xlib.XKeysymToKeycode(display, LinuxKeys.ShiftKeysym);
        foreach (var (code, shifted) in keys.Select(k => k!.Value))
        {
            if (shifted)
                Press(display, shift, true);
            Press(display, code, true);
            Press(display, code, false);
            if (shifted)
                Press(display, shift, false);
            // A little room between keys, so an app that reads them slowly gets every one in order.
            Xlib.XFlush(display);
            Thread.Sleep(2);
        }
        return true;
    });

    /// <summary>
    /// Whether every character of the text is on a key of the keyboard's layout, read from the X server (XWayland's keymap
    /// is the desktop's), so the desktop portal, which types only what's on a key, can be asked to; null without a display
    /// to ask.
    /// </summary>
    public static bool? OnLayout(string text)
    {
        var answer = (bool?)null;
        With(display =>
        {
            answer = LinuxKeys.TextKeysyms(text).All(keysym => Find(display, keysym) != null);
            return true;
        });
        return answer;
    }

    /// <summary>
    /// The name of the keysym the layout puts on a key, by the kernel's code for it ("XF86Tools" on the key that was F13,
    /// as today's keymaps have it); null without a display, or with nothing on that key.
    /// </summary>
    public static string? KeysymName(int code)
    {
        var name = (string?)null;
        With(display =>
        {
            var keysym = Xlib.XkbKeycodeToKeysym(display, (byte)LinuxKeys.X11Code(code), 0, 0);
            var text = keysym != 0 ? Xlib.XKeysymToString(keysym) : IntPtr.Zero;
            name = text != IntPtr.Zero ? System.Runtime.InteropServices.Marshal.PtrToStringAnsi(text) : null;
            return true;
        });
        return name;
    }

    /// <summary>The key that types a keysym, and whether Shift is held for it; null when no key does without more.</summary>
    static (byte Code, bool Shifted)? Find(IntPtr display, uint keysym)
    {
        var code = Xlib.XKeysymToKeycode(display, keysym);
        if (code == 0)
            return null;
        if (Xlib.XkbKeycodeToKeysym(display, code, 0, 0) == keysym)
            return (code, false);
        if (Xlib.XkbKeycodeToKeysym(display, code, 0, 1) == keysym)
            return (code, true);
        return null;
    }

    static void Press(IntPtr display, byte code, bool down) => Xlib.XTestFakeKeyEvent(display, code, down ? 1 : 0, 0);

    /// <summary>A connection of its own for one go, flushed and closed after; false with no display or no libXtst.</summary>
    static bool With(Func<IntPtr, bool> act)
    {
        try
        {
            var display = Xlib.XOpenDisplay(null);
            if (display == IntPtr.Zero)
                return false;
            try
            {
                var done = act(display);
                Xlib.XSync(display, 0);
                return done;
            }
            finally
            {
                Xlib.XCloseDisplay(display);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }
}

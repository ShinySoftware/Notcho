using System.Runtime.InteropServices;

namespace Notcho.Linux;

/// <summary>
/// The Xlib, XRecord and XTest calls behind the global keys and typing on X11 (<see cref="X11GlobalKeys"/>,
/// <see cref="X11Typing"/>), on display connections of their own rather than GTK's. Each library is loaded only when
/// one of its calls is first made, so a Wayland session without libXtst never needs it; <see cref="HasRecord"/> and
/// <see cref="HasTest"/> ask first, catching a missing library.
/// </summary>
static class Xlib
{
    const string X11Library = "libX11.so.6";
    const string XtstLibrary = "libXtst.so.6";

    /// <summary>XRecord's client spec for every client there is and will be.</summary>
    public const ulong RecordAllClients = 3;
    /// <summary>XRecord's category for what the server sent (the events), as against what clients asked.</summary>
    public const int RecordFromServer = 0;
    public const int KeyPress = 2;
    public const int KeyRelease = 3;
    public const int GrabModeAsync = 1;
    /// <summary>XGrabKey's modifiers for "whatever's held".</summary>
    public const uint AnyModifier = 1 << 15;
    /// <summary>Caps Lock's and (usually) Num Lock's masks, which a grab has to be made with as well as without.</summary>
    public const uint LockMask = 0x02;
    public const uint Mod2Mask = 0x10;

    [DllImport(X11Library)]
    public static extern IntPtr XOpenDisplay(string? name);

    [DllImport(X11Library)]
    public static extern int XCloseDisplay(IntPtr display);

    [DllImport(X11Library)]
    public static extern int XFlush(IntPtr display);

    [DllImport(X11Library)]
    public static extern int XSync(IntPtr display, int discard);

    [DllImport(X11Library)]
    public static extern int XConnectionNumber(IntPtr display);

    [DllImport(X11Library)]
    public static extern int XPending(IntPtr display);

    [DllImport(X11Library)]
    public static extern int XNextEvent(IntPtr display, IntPtr eventReturn);

    [DllImport(X11Library)]
    public static extern ulong XDefaultRootWindow(IntPtr display);

    [DllImport(X11Library)]
    public static extern int XGrabKey(IntPtr display, int keycode, uint modifiers, ulong window, int ownerEvents, int pointerMode, int keyboardMode);

    [DllImport(X11Library)]
    public static extern int XUngrabKey(IntPtr display, int keycode, uint modifiers, ulong window);

    [DllImport(X11Library)]
    public static extern unsafe IntPtr XSetErrorHandler(delegate* unmanaged<IntPtr, IntPtr, int> handler);

    [DllImport(X11Library)]
    public static extern IntPtr XSetErrorHandler(IntPtr handler);

    [DllImport(X11Library)]
    public static extern int XQueryKeymap(IntPtr display, [Out] byte[] keys);

    [DllImport(X11Library)]
    public static extern byte XKeysymToKeycode(IntPtr display, ulong keysym);

    [DllImport(X11Library)]
    public static extern ulong XkbKeycodeToKeysym(IntPtr display, byte keycode, int group, int level);

    /// <summary>A keysym's name ("XF86Tools"), owned by Xlib: never freed.</summary>
    [DllImport(X11Library)]
    public static extern IntPtr XKeysymToString(ulong keysym);

    [DllImport(X11Library)]
    public static extern int XFree(IntPtr data);

    [DllImport(XtstLibrary)]
    public static extern int XRecordQueryVersion(IntPtr display, out int major, out int minor);

    [DllImport(XtstLibrary)]
    public static extern IntPtr XRecordAllocRange();

    [DllImport(XtstLibrary)]
    public static extern ulong XRecordCreateContext(IntPtr display, int datumFlags, ref ulong clients, int clientCount, ref IntPtr ranges, int rangeCount);

    [DllImport(XtstLibrary)]
    public static extern unsafe int XRecordEnableContextAsync(IntPtr display, ulong context, delegate* unmanaged<IntPtr, IntPtr, void> callback, IntPtr closure);

    [DllImport(XtstLibrary)]
    public static extern void XRecordProcessReplies(IntPtr display);

    [DllImport(XtstLibrary)]
    public static extern int XRecordDisableContext(IntPtr display, ulong context);

    [DllImport(XtstLibrary)]
    public static extern int XRecordFreeContext(IntPtr display, ulong context);

    [DllImport(XtstLibrary)]
    public static extern void XRecordFreeData(IntPtr data);

    [DllImport(XtstLibrary)]
    public static extern int XTestQueryExtension(IntPtr display, out int eventBase, out int errorBase, out int major, out int minor);

    [DllImport(XtstLibrary)]
    public static extern int XTestFakeKeyEvent(IntPtr display, uint keycode, int isPress, ulong delay);

    /// <summary>Puts the pointer at a place on the screen (-1: whichever the pointer is on), in the root window's pixels.</summary>
    [DllImport(XtstLibrary)]
    public static extern int XTestFakeMotionEvent(IntPtr display, int screen, int x, int y, ulong delay);

    [DllImport(XtstLibrary)]
    public static extern int XTestFakeRelativeMotionEvent(IntPtr display, int dx, int dy, ulong delay);

    /// <summary>A button down or up: 1 left, 2 middle, 3 right, 4 to 7 the wheel (up, down, left, right), 8 back, 9 forward.</summary>
    [DllImport(XtstLibrary)]
    public static extern int XTestFakeButtonEvent(IntPtr display, uint button, int isPress, ulong delay);

    [StructLayout(LayoutKind.Sequential)]
    public struct PollFd
    {
        public int Fd;
        public short Events;
        public short Revents;
    }

    /// <summary>There's something to read.</summary>
    public const short PollIn = 0x001;

    [DllImport("libc", SetLastError = true)]
    public static extern unsafe int poll(PollFd* fds, ulong count, int timeout);

    /// <summary>The X server has XRecord, and libXtst is there to talk to it.</summary>
    public static bool HasRecord() => Has(display => XRecordQueryVersion(display, out _, out _) != 0);

    /// <summary>The X server has XTest, and libXtst is there to talk to it.</summary>
    public static bool HasTest() => Has(display => XTestQueryExtension(display, out _, out _, out _, out _) != 0);

    /// <summary>Opens the display just to ask it something, false where there's no display or no library.</summary>
    static bool Has(Func<IntPtr, bool> ask)
    {
        try
        {
            var display = XOpenDisplay(null);
            if (display == IntPtr.Zero)
                return false;
            try
            {
                return ask(display);
            }
            finally
            {
                XCloseDisplay(display);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }
}

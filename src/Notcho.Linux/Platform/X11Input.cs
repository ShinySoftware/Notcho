using Notcho.Deck;

namespace Notcho.Linux;

/// <summary>
/// The pointer and keyboard driven through XTest on X11, for <see cref="LinuxRemoteInput"/>: on one display connection of
/// its own, opened as it's first needed and kept, so GTK's is never used off its thread. Keys go by the kernel's code
/// (X11's is that plus 8), so a key is the same key whatever the layout, as on the other heads; text goes by keysym
/// (<see cref="X11Typing"/>).
/// </summary>
sealed class X11Input : IDisposable
{
    /// <summary>X11's key codes are the kernel's plus this.</summary>
    const int KeycodeOffset = 8;
    /// <summary>A trackpad's pixels to one notch of the wheel, which is all X11 has.</summary>
    const double PixelsPerNotch = 40;

    readonly Lock gate = new();
    IntPtr display;
    double wheelX;
    double wheelY;

    /// <summary>The connection, opened if it isn't; zero when there's no display or no libXtst.</summary>
    IntPtr Display()
    {
        if (this.display != IntPtr.Zero)
            return this.display;
        try
        {
            this.display = Xlib.XOpenDisplay(null);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            this.display = IntPtr.Zero;
        }
        return this.display;
    }

    void Act(Action<IntPtr> act)
    {
        lock (this.gate)
        {
            var display = this.Display();
            if (display == IntPtr.Zero)
                return;
            act(display);
            Xlib.XFlush(display);
        }
    }

    public void Move(double dx, double dy) => this.Act(d => Xlib.XTestFakeRelativeMotionEvent(d, (int)Math.Round(dx), (int)Math.Round(dy), 0));

    public void MoveTo(double x, double y) => this.Act(d => Xlib.XTestFakeMotionEvent(d, -1, (int)Math.Round(x), (int)Math.Round(y), 0));

    /// <summary>Notcho's button (0 left, 1 right, 2 middle, 3 back, 4 forward) as X11's.</summary>
    static uint ButtonOf(int which) => which switch
    {
        1 => 3,
        2 => 2,
        3 => 8,
        4 => 9,
        _ => 1
    };

    public void Button(int which, bool down) => this.Act(d => Xlib.XTestFakeButtonEvent(d, ButtonOf(which), down ? 1 : 0, 0));

    /// <summary>
    /// A scroll as the wheel's buttons, positive down and right: by notches, or by pixels gathered up until they make one.
    /// </summary>
    public void Scroll(double dx, double dy, bool lines) => this.Act(d =>
    {
        if (lines)
        {
            Notches(d, (int)Math.Round(dx), (int)Math.Round(dy));
            return;
        }
        this.wheelX += dx / PixelsPerNotch;
        this.wheelY += dy / PixelsPerNotch;
        var x = (int)Math.Truncate(this.wheelX);
        var y = (int)Math.Truncate(this.wheelY);
        this.wheelX -= x;
        this.wheelY -= y;
        Notches(d, x, y);
    });

    static void Notches(IntPtr display, int x, int y)
    {
        Click(display, y > 0 ? 5u : 4u, Math.Abs(y));
        Click(display, x > 0 ? 7u : 6u, Math.Abs(x));
    }

    static void Click(IntPtr display, uint button, int times)
    {
        foreach (var _ in Enumerable.Range(0, times))
        {
            Xlib.XTestFakeButtonEvent(display, button, 1, 0);
            Xlib.XTestFakeButtonEvent(display, button, 0, 0);
        }
    }

    /// <summary>A key down or up by its kernel code; a key this system hasn't is dropped.</summary>
    public void Press(InputKey key, bool down)
    {
        if (!key.OnLinux)
            return;
        this.Act(d => Xlib.XTestFakeKeyEvent(d, (uint)(key.Linux + KeycodeOffset), down ? 1 : 0, 0));
    }

    public void Dispose()
    {
        lock (this.gate)
        {
            if (this.display != IntPtr.Zero)
                Xlib.XCloseDisplay(this.display);
            this.display = IntPtr.Zero;
        }
    }
}

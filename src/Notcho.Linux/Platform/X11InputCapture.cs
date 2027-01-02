using Microsoft.Extensions.Logging;
using Notcho.Deck;
using Notcho.Platform;

namespace Notcho.Linux;

/// <summary>
/// The keyboard and mouse watched and taken on X11 (XWayland too), for the Keyboard and Mouse feature and the
/// Assistant's Drive: XInput2's raw events from every device on a display connection and a thread of the capture's own.
/// Each raw event names the slave device it came from, and what XTest posts (Notcho's <see cref="X11Input"/>, and any
/// other tool's) comes from the server's XTEST devices, so the person's own hands are whatever comes from any other.
/// </summary>
/// <remarks>
/// Capturing grabs the pointer and the keyboard on a second connection (so the reading thread never shares one), holds
/// the pointer where it was by warping it back after every move, and hides it with XFixes; raw events still come while
/// grabbed, and are what's handed on. The limit is kept on the reading thread, which ungrabs by itself once it passes,
/// so input comes back even if Notcho's main thread stops answering. Registered only off Wayland with XInput2 2.2 and
/// XTest (see MauiProgram); under Wayland it's <see cref="PortalInputCapture"/>.
/// </remarks>
sealed class X11InputCapture : IInputCapture, IDisposable
{
    const string KvmOwner = "Kvm";
    const int KeycodeOffset = 8;
    const int PollMilliseconds = 50;

    readonly ILogger logger;
    readonly Lock gate = new();
    readonly HashSet<string> handsOwners = [];
    Thread? reader;
    volatile bool disposed;
    volatile bool watchingPointer;
    volatile bool watchingHands;

    // The grab, on the control connection, under the gate.
    IntPtr control;
    ulong root;
    bool capturing;
    (int X, int Y) held;
    DateTimeOffset deadline;

    public X11InputCapture(ILogger<X11InputCapture> logger) => this.logger = logger;

    public event Action<PointerMove>? PointerMoved;
    public event Action? OwnInput;
    public event Action<CapturedInput>? Captured;
    public event EventHandler? Ended;

    public bool IsSupported => true;

    public bool IsTrusted => true;

    public void RequestTrust()
    {
    }

    public bool IsCapturing
    {
        get
        {
            lock (this.gate)
                return this.capturing;
        }
    }

    public bool CanWatchOwnInput => true;

    // ---------------------------------------------------------------------------------------------
    // Watching
    // ---------------------------------------------------------------------------------------------

    public bool WatchPointer(bool on)
    {
        this.watchingPointer = on;
        return this.EnsureReader();
    }

    public bool WatchOwnInput(bool on) => this.WatchOwnInput(KvmOwner, on);

    public bool WatchOwnInput(string owner, bool on)
    {
        lock (this.handsOwners)
        {
            if (on)
                this.handsOwners.Add(owner);
            else
                this.handsOwners.Remove(owner);
            this.watchingHands = this.handsOwners.Count > 0;
        }
        return this.EnsureReader();
    }

    /// <summary>Anything wants raw events: the reader selects them while so, and none otherwise.</summary>
    bool Wanted => this.watchingPointer || this.watchingHands || this.IsCapturing;

    bool EnsureReader()
    {
        lock (this.gate)
        {
            if (this.reader is { IsAlive: true })
                return true;
            if (this.disposed || !this.Wanted)
                return !this.disposed;
            var ready = new ManualResetEventSlim();
            var started = false;
            this.reader = new Thread(() => this.Read(ready, ok => started = ok)) { IsBackground = true, Name = "Notcho input capture (X11)" };
            this.reader.Start();
            ready.Wait(TimeSpan.FromSeconds(2));
            return started;
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Capturing
    // ---------------------------------------------------------------------------------------------

    public bool Start(TimeSpan limit)
    {
        lock (this.gate)
        {
            if (this.capturing)
            {
                this.deadline = DateTimeOffset.UtcNow + limit;
                return true;
            }
            if (!this.OpenControl())
                return false;
            XInput2.XQueryPointer(this.control, this.root, out _, out _, out var x, out var y, out _, out _, out _);
            var pointer = XInput2.XGrabPointer(this.control, this.root, 0, 0, XInput2.GrabModeAsync, XInput2.GrabModeAsync, 0, 0, 0);
            var keyboard = pointer == XInput2.GrabSuccess
                ? XInput2.XGrabKeyboard(this.control, this.root, 0, XInput2.GrabModeAsync, XInput2.GrabModeAsync, 0)
                : -1;
            if (pointer != XInput2.GrabSuccess || keyboard != XInput2.GrabSuccess)
            {
                // Another app has a grab (a menu open, a screen locker): nothing is taken.
                XInput2.XUngrabPointer(this.control, 0);
                XInput2.XUngrabKeyboard(this.control, 0);
                Xlib.XFlush(this.control);
                this.logger.LogInformation("X11 capture refused: pointer {Pointer}, keyboard {Keyboard}", pointer, keyboard);
                return false;
            }
            Hide(this.control, this.root, true);
            Xlib.XFlush(this.control);
            this.held = (x, y);
            this.deadline = DateTimeOffset.UtcNow + limit;
            this.capturing = true;
        }
        return this.EnsureReader();
    }

    public void Extend(TimeSpan limit)
    {
        lock (this.gate)
        {
            if (this.capturing)
                this.deadline = DateTimeOffset.UtcNow + limit;
        }
    }

    public void Stop(Point? pointer = null) => this.StopCore(pointer);

    /// <summary>Lets go of the grab and shows the pointer again; true when it was capturing.</summary>
    bool StopCore(Point? pointer)
    {
        lock (this.gate)
        {
            if (!this.capturing || this.control == IntPtr.Zero)
                return false;
            this.capturing = false;
            XInput2.XUngrabKeyboard(this.control, 0);
            XInput2.XUngrabPointer(this.control, 0);
            Hide(this.control, this.root, false);
            var (x, y) = pointer is { } at ? ((int)Math.Round(at.X), (int)Math.Round(at.Y)) : this.held;
            XInput2.XWarpPointer(this.control, 0, this.root, 0, 0, 0, 0, x, y);
            Xlib.XFlush(this.control);
            return true;
        }
    }

    bool OpenControl()
    {
        if (this.control != IntPtr.Zero)
            return true;
        try
        {
            this.control = Xlib.XOpenDisplay(null);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            this.control = IntPtr.Zero;
        }
        if (this.control == IntPtr.Zero)
            return false;
        this.root = Xlib.XDefaultRootWindow(this.control);
        return true;
    }

    /// <summary>The pointer hidden or shown: XFixes, where the server has it (the pointer only stays put without it).</summary>
    static void Hide(IntPtr display, ulong root, bool hide)
    {
        try
        {
            if (hide)
                XInput2.XFixesHideCursor(display, root);
            else
                XInput2.XFixesShowCursor(display, root);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // No libXfixes: the pointer shows, still held where it was.
        }
    }

    /// <summary>
    /// Keeps the grab within its limit and the control connection drained: the grab sends the core events to it, which
    /// nothing reads. On the reading thread.
    /// </summary>
    unsafe void Tend()
    {
        var expired = false;
        lock (this.gate)
        {
            if (this.control != IntPtr.Zero)
            {
                var buffer = stackalloc byte[XInput2.EventSize];
                while (Xlib.XPending(this.control) > 0)
                    Xlib.XNextEvent(this.control, (IntPtr)buffer);
            }
            expired = this.capturing && DateTimeOffset.UtcNow > this.deadline;
        }
        if (expired && this.StopCore(null))
            this.Ended?.Invoke(this, EventArgs.Empty);
    }

    // ---------------------------------------------------------------------------------------------
    // Reading
    // ---------------------------------------------------------------------------------------------

    unsafe void Read(ManualResetEventSlim ready, Action<bool> started)
    {
        IntPtr display;
        try
        {
            display = Xlib.XOpenDisplay(null);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            display = IntPtr.Zero;
        }
        var opcode = display == IntPtr.Zero ? null : XInput2.Opcode(display);
        if (display == IntPtr.Zero || opcode is not { } xi)
        {
            if (display != IntPtr.Zero)
                Xlib.XCloseDisplay(display);
            started(false);
            ready.Set();
            return;
        }
        started(true);
        ready.Set();

        var root = Xlib.XDefaultRootWindow(display);
        var devices = XInput2.Devices(display);
        var selected = false;
        var last = (X: 0, Y: 0);
        var buffer = stackalloc byte[XInput2.EventSize];
        var fds = stackalloc Xlib.PollFd[1];
        fds[0] = new Xlib.PollFd { Fd = Xlib.XConnectionNumber(display), Events = Xlib.PollIn };
        try
        {
            while (!this.disposed)
            {
                var wanted = this.Wanted;
                if (wanted != selected)
                {
                    Select(display, root, wanted);
                    selected = wanted;
                    if (wanted)
                        last = Pointer(display, root);
                }
                while (Xlib.XPending(display) > 0)
                {
                    Xlib.XNextEvent(display, (IntPtr)buffer);
                    var cookie = (XInput2.Cookie*)buffer;
                    if (cookie->Type == XInput2.GenericEvent && cookie->Extension == xi && XInput2.XGetEventData(display, cookie) != 0)
                    {
                        try
                        {
                            var e = (XInput2.RawEvent*)cookie->Data;
                            if (!devices.ContainsKey(e->SourceId))
                                devices = XInput2.Devices(display);
                            var device = devices.GetValueOrDefault(e->SourceId, new XInput2.Device(false, false));
                            if (!device.IsXTest)
                                last = this.Heard(display, root, e, device, last);
                        }
                        catch (Exception ex)
                        {
                            this.logger.LogDebug(ex, "X11 capture: an event couldn't be handled");
                        }
                        finally
                        {
                            XInput2.XFreeEventData(display, cookie);
                        }
                    }
                }
                this.Tend();
                if (!this.Wanted && !selected)
                {
                    // Nothing wanted for a while: the thread goes, and comes back when something is.
                    lock (this.gate)
                    {
                        if (!this.Wanted)
                        {
                            this.reader = null;
                            return;
                        }
                    }
                }
                Xlib.poll(fds, 1, PollMilliseconds);
            }
        }
        finally
        {
            Xlib.XCloseDisplay(display);
        }
    }

    static unsafe void Select(IntPtr display, ulong root, bool on)
    {
        var bits = stackalloc byte[3];
        bits[0] = bits[1] = bits[2] = 0;
        if (on)
        {
            foreach (var type in new[] { XInput2.RawKeyPress, XInput2.RawKeyRelease, XInput2.RawButtonPress, XInput2.RawButtonRelease, XInput2.RawMotion })
                bits[type >> 3] |= (byte)(1 << (type & 7));
        }
        // On the master devices, so each event comes once, naming the slave it came from.
        var mask = new XInput2.EventMask { DeviceId = XInput2.AllMasterDevices, MaskLength = 3, Mask = bits };
        XInput2.XISelectEvents(display, root, &mask, 1);
        Xlib.XFlush(display);
    }

    static (int X, int Y) Pointer(IntPtr display, ulong root)
    {
        XInput2.XQueryPointer(display, root, out _, out _, out var x, out var y, out _, out _, out _);
        return (x, y);
    }

    /// <summary>
    /// One raw event of the person's own (never XTest's): the hands watch told, the pointer's move raised while watched,
    /// and, capturing, the event handed on and the pointer put back. What came before is <paramref name="last"/>, the
    /// pointer's place, given back as it is now.
    /// </summary>
    unsafe (int X, int Y) Heard(IntPtr display, ulong root, XInput2.RawEvent* e, XInput2.Device device, (int X, int Y) last)
    {
        if (this.watchingHands)
            this.OwnInput?.Invoke();
        var capturing = this.IsCapturing;
        switch (e->EvType)
        {
            case XInput2.RawMotion:
            {
                var now = Pointer(display, root);
                var (rawX, rawY) = XInput2.XY(e, raw: true);
                // A relative device says how far it went even against an edge; an absolute one only where it is.
                var dx = device.IsAbsolute ? now.X - last.X : rawX ?? 0;
                var dy = device.IsAbsolute ? now.Y - last.Y : rawY ?? 0;
                if (capturing)
                {
                    this.Captured?.Invoke(CapturedInput.Move(device.IsAbsolute ? now.X - this.held.X : dx, device.IsAbsolute ? now.Y - this.held.Y : dy));
                    lock (this.gate)
                    {
                        if (this.capturing)
                        {
                            XInput2.XWarpPointer(this.control, 0, this.root, 0, 0, 0, 0, this.held.X, this.held.Y);
                            Xlib.XFlush(this.control);
                        }
                    }
                    return this.held;
                }
                if (this.watchingPointer)
                    this.PointerMoved?.Invoke(new PointerMove(new Point(now.X, now.Y), dx, dy));
                return now;
            }
            case XInput2.RawButtonPress or XInput2.RawButtonRelease when capturing:
            {
                var down = e->EvType == XInput2.RawButtonPress;
                if (X11InputRules.Wheel(e->Detail) is { } wheel)
                {
                    if (down)
                        this.Captured?.Invoke(CapturedInput.Scroll(wheel.Dx, wheel.Dy, lines: true));
                }
                else if (X11InputRules.ButtonOf(e->Detail) is { } button)
                {
                    this.Captured?.Invoke(CapturedInput.Click(button, down));
                }
                return last;
            }
            case XInput2.RawKeyPress or XInput2.RawKeyRelease when capturing:
            {
                if (e->Detail >= KeycodeOffset && InputKeys.FromLinux((ushort)(e->Detail - KeycodeOffset)) is { } key)
                    this.Captured?.Invoke(CapturedInput.Press(key, e->EvType == XInput2.RawKeyPress));
                return last;
            }
            default:
                return last;
        }
    }

    public void Dispose()
    {
        this.disposed = true;
        this.StopCore(null);
        lock (this.gate)
        {
            if (this.control != IntPtr.Zero)
                Xlib.XCloseDisplay(this.control);
            this.control = IntPtr.Zero;
        }
    }
}

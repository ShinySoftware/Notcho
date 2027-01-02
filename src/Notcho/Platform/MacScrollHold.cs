using System.Runtime.InteropServices;
using Foundation;

namespace Notcho.MacOS;

/// <summary>
/// Keeps scrolls from reaching apps while a slide along a Magic Mouse's back is under way (the same finger scrolls what's
/// under the pointer): an active tap on scroll events alone, at the session, made on a thread of its own as the slide
/// begins and taken down as it ends. It has a limit of its own (<see cref="Longest"/>), past which everything goes through
/// and the tap goes, so a slide that never said it ended can't keep scrolling away. It needs Accessibility, which Notcho
/// asks for for keys: without it, nothing is held and the slide scrolls too.
/// </summary>
sealed class MacScrollHold
{
    const string CoreGraphicsLib = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    const string CoreFoundationLib = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    const int SessionEventTap = 1;
    const int HeadInsertEventTap = 0;
    const int TapOptionDefault = 0;
    const uint ScrollWheel = 22;
    const uint TapDisabledByTimeout = 0xFFFFFFFE;
    const uint TapDisabledByUserInput = 0xFFFFFFFF;

    /// <summary>The longest scrolls are held, however long a slide seems to go on.</summary>
    public static readonly TimeSpan Longest = TimeSpan.FromSeconds(15);

    static MacScrollHold? current;

    readonly object gate = new();
    Thread? thread;
    IntPtr tap, loop;
    long deadline;
    volatile bool stopping;

    /// <summary>Holds scrolls back, or lets them through again.</summary>
    public void Hold(bool hold)
    {
        lock (this.gate)
        {
            if (hold)
                this.Start();
            else
                this.Stop();
        }
    }

    void Start()
    {
        Interlocked.Exchange(ref this.deadline, Environment.TickCount64 + (long)Longest.TotalMilliseconds);
        if (this.thread != null || !MacTapGuard.Allowed)
            return;
        current = this;
        this.stopping = false;
        using var ready = new ManualResetEventSlim();
        var worker = new Thread(() => this.Run(ready)) { IsBackground = true, Name = "Notcho scroll hold" };
        worker.Start();
        ready.Wait(TimeSpan.FromSeconds(1));
        if (this.tap != IntPtr.Zero)
            this.thread = worker;
    }

    void Stop()
    {
        if (this.thread == null)
            return;
        this.stopping = true;
        if (this.loop != IntPtr.Zero)
            CFRunLoopStop(this.loop);
        this.thread.Join(TimeSpan.FromSeconds(2));
        this.thread = null;
        this.tap = IntPtr.Zero;
        this.loop = IntPtr.Zero;
    }

    unsafe void Run(ManualResetEventSlim ready)
    {
        var port = CGEventTapCreate(SessionEventTap, HeadInsertEventTap, TapOptionDefault, 1UL << (int)ScrollWheel, &OnEvent, IntPtr.Zero);
        if (port == IntPtr.Zero)
        {
            ready.Set();
            return;
        }
        var runLoop = CFRunLoopGetCurrent();
        var source = CFMachPortCreateRunLoopSource(IntPtr.Zero, port, 0);
        using var defaultMode = new NSString("kCFRunLoopDefaultMode");
        CFRunLoopAddSource(runLoop, source, defaultMode.Handle);
        CGEventTapEnable(port, true);
        this.loop = runLoop;
        this.tap = port;
        MacTapGuard.Add(this, port);
        ready.Set();

        var expired = false;
        while (!this.stopping && !expired)
        {
            CFRunLoopRunInMode(defaultMode.Handle, 0.25, false);
            expired = Environment.TickCount64 >= Interlocked.Read(ref this.deadline);
        }

        MacTapGuard.Remove(this);
        CGEventTapEnable(port, false);
        CFRunLoopRemoveSource(runLoop, source, defaultMode.Handle);
        CFMachPortInvalidate(port);
        CFRelease(source);
        CFRelease(port);
        if (!expired)
            return;
        // Gone by itself: the next slide makes it again.
        lock (this.gate)
        {
            this.thread = null;
            this.tap = IntPtr.Zero;
            this.loop = IntPtr.Zero;
        }
    }

    [UnmanagedCallersOnly]
    static IntPtr OnEvent(IntPtr proxy, uint type, IntPtr evt, IntPtr userInfo)
    {
        try
        {
            var hold = current;
            if (hold == null)
                return evt;
            if (type is TapDisabledByTimeout or TapDisabledByUserInput)
            {
                if (hold.tap != IntPtr.Zero && MacTapGuard.Allowed)
                    CGEventTapEnable(hold.tap, true);
                return evt;
            }
            var held = type == ScrollWheel && !hold.stopping && Environment.TickCount64 < Interlocked.Read(ref hold.deadline);
            return held ? IntPtr.Zero : evt;
        }
        catch
        {
            // Nothing may escape into the event system; a scroll that can't be read goes through.
            return evt;
        }
    }

    [DllImport(CoreGraphicsLib)]
    static extern unsafe IntPtr CGEventTapCreate(int tap, int place, int options, ulong eventsOfInterest, delegate* unmanaged<IntPtr, uint, IntPtr, IntPtr, IntPtr> callback, IntPtr userInfo);

    [DllImport(CoreGraphicsLib)]
    static extern void CGEventTapEnable(IntPtr tap, [MarshalAs(UnmanagedType.I1)] bool enable);

    [DllImport(CoreFoundationLib)]
    static extern IntPtr CFMachPortCreateRunLoopSource(IntPtr allocator, IntPtr port, nint order);

    [DllImport(CoreFoundationLib)]
    static extern void CFMachPortInvalidate(IntPtr port);

    [DllImport(CoreFoundationLib)]
    static extern IntPtr CFRunLoopGetCurrent();

    [DllImport(CoreFoundationLib)]
    static extern int CFRunLoopRunInMode(IntPtr mode, double seconds, [MarshalAs(UnmanagedType.I1)] bool returnAfterSourceHandled);

    [DllImport(CoreFoundationLib)]
    static extern void CFRunLoopStop(IntPtr runLoop);

    [DllImport(CoreFoundationLib)]
    static extern void CFRunLoopAddSource(IntPtr runLoop, IntPtr source, IntPtr mode);

    [DllImport(CoreFoundationLib)]
    static extern void CFRunLoopRemoveSource(IntPtr runLoop, IntPtr source, IntPtr mode);

    [DllImport(CoreFoundationLib)]
    static extern void CFRelease(IntPtr value);
}

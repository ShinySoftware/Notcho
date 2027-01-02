using System.Runtime.InteropServices;
using AppKit;
using CoreGraphics;
using Foundation;
using Notcho.Deck;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// The Keyboard and Mouse feature's taps on a Mac. Capturing is an active tap where HID events enter the window server,
/// at the head, as Clean's blocker is: every key, modifier, click, scroll, move and gesture is swallowed and handed on,
/// with the pointer unhooked from the mouse (<c>CGAssociateMouseAndMouseCursorPosition</c>) so the moves keep coming
/// however far the mouse goes, and hidden. Watching is a listen-only tap at the session, taking nothing: where the
/// pointer goes, for the edges, and, on a Mac being driven, any key, click or move that isn't one Notcho posted (its
/// mark in the event's source user data, see <see cref="MacRemoteInput.PostedMark"/>). Both need Accessibility.
/// </summary>
/// <remarks>
/// Each tap runs on a thread and run loop of its own, so it never waits on the main thread. The capture keeps its own
/// limit, pushed on by the feature as the other computer answers: past it, everything goes through, the pointer comes
/// back, and the tap goes, even if Notcho's main thread has stopped answering. macOS turns a slow tap off; it's turned
/// straight back on.
/// </remarks>
[Singleton]
sealed class MacInputCapture : IInputCapture
{
    const string CoreGraphicsLib = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    const string CoreFoundationLib = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    const string CarbonLib = "/System/Library/Frameworks/Carbon.framework/Carbon";

    const int HidEventTap = 0;
    const int SessionEventTap = 1;
    const int HeadInsertEventTap = 0;
    const int TapOptionDefault = 0;
    const int TapOptionListenOnly = 1;

    const uint LeftMouseDown = 1;
    const uint LeftMouseUp = 2;
    const uint RightMouseDown = 3;
    const uint RightMouseUp = 4;
    const uint MouseMoved = 5;
    const uint LeftMouseDragged = 6;
    const uint RightMouseDragged = 7;
    const uint KeyDown = 10;
    const uint KeyUp = 11;
    const uint FlagsChanged = 12;
    const uint ScrollWheel = 22;
    const uint OtherMouseDown = 25;
    const uint OtherMouseUp = 26;
    const uint OtherMouseDragged = 27;
    const uint TapDisabledByTimeout = 0xFFFFFFFE;
    const uint TapDisabledByUserInput = 0xFFFFFFFF;

    const int MouseButtonNumberField = 3;
    const int MouseDeltaXField = 4;
    const int MouseDeltaYField = 5;
    const int AutorepeatField = 8;
    const int KeycodeField = 9;
    const int ScrollLinesYField = 11;
    const int ScrollLinesXField = 12;
    const int SourceUserDataField = 42;
    const int ScrollIsContinuousField = 88;
    const int ScrollPointsYField = 96;
    const int ScrollPointsXField = 97;

    const ushort CapsLockKey = 0x39;

    /// <summary>Moves and drags: what the edge watch listens to.</summary>
    const ulong MoveMask = (1UL << (int)MouseMoved) | (1UL << (int)LeftMouseDragged) | (1UL << (int)RightMouseDragged) | (1UL << (int)OtherMouseDragged);

    /// <summary>Keys, clicks and scrolls as well: what the person's own hands are told by.</summary>
    const ulong HandsMask = MoveMask | (1UL << (int)KeyDown) | (1UL << (int)FlagsChanged) | (1UL << (int)LeftMouseDown)
        | (1UL << (int)RightMouseDown) | (1UL << (int)OtherMouseDown) | (1UL << (int)ScrollWheel);

    /// <summary>kCGEventMaskForAllEvents: a capture takes gestures and tablets too, so nothing reaches this Mac's apps.</summary>
    const ulong AllMask = ~0UL;

    /// <summary>Each modifier key's own bit in an event's flags (the device-dependent ones), so left and right are told apart.</summary>
    static readonly Dictionary<ushort, ulong> ModifierBits = new()
    {
        [0x38] = 0x0002, [0x3C] = 0x0004, // Shift
        [0x3B] = 0x0001, [0x3E] = 0x2000, // Control
        [0x3A] = 0x0020, [0x3D] = 0x0040, // Option
        [0x37] = 0x0008, [0x36] = 0x0010  // Command
    };

    [DllImport(CoreGraphicsLib)]
    static extern unsafe IntPtr CGEventTapCreate(int tap, int place, int options, ulong eventsOfInterest, delegate* unmanaged<IntPtr, uint, IntPtr, IntPtr, IntPtr> callback, IntPtr userInfo);

    [DllImport(CoreGraphicsLib)]
    static extern void CGEventTapEnable(IntPtr tap, [MarshalAs(UnmanagedType.I1)] bool enable);

    [DllImport(CoreGraphicsLib)]
    static extern long CGEventGetIntegerValueField(IntPtr evt, int field);

    [DllImport(CoreGraphicsLib)]
    static extern double CGEventGetDoubleValueField(IntPtr evt, int field);

    [DllImport(CoreGraphicsLib)]
    static extern ulong CGEventGetFlags(IntPtr evt);

    [DllImport(CoreGraphicsLib)]
    static extern CGPoint CGEventGetLocation(IntPtr evt);

    [DllImport(CoreGraphicsLib)]
    static extern int CGAssociateMouseAndMouseCursorPosition([MarshalAs(UnmanagedType.I1)] bool connected);

    [DllImport(CoreGraphicsLib)]
    static extern int CGWarpMouseCursorPosition(CGPoint point);

    [DllImport(CoreGraphicsLib)]
    static extern uint CGMainDisplayID();

    [DllImport(CoreGraphicsLib)]
    static extern int CGDisplayHideCursor(uint display);

    [DllImport(CoreGraphicsLib)]
    static extern int CGDisplayShowCursor(uint display);

    [DllImport(CarbonLib)]
    [return: MarshalAs(UnmanagedType.I1)]
    static extern bool IsSecureEventInputEnabled();

    [DllImport(CoreFoundationLib)]
    static extern IntPtr CFMachPortCreateRunLoopSource(IntPtr allocator, IntPtr port, nint order);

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
    static extern void CFMachPortInvalidate(IntPtr port);

    [DllImport(CoreFoundationLib)]
    static extern void CFRelease(IntPtr value);

    /// <summary>The one capture, for the unmanaged callbacks.</summary>
    static MacInputCapture? current;

    readonly IRemoteInput input;
    readonly Lock gate = new();
    readonly TapLoop capture;
    readonly TapLoop watch;
    /// <summary>The buttons this capture took, so one held as the pointer crossed is let go of here (on the tap's thread).</summary>
    readonly CapturedButtons buttons = new();
    /// <summary>When the capture lets everything through and goes, on <see cref="Environment.TickCount64"/>'s clock.</summary>
    long deadline;
    /// <summary>Where the pointer was when capturing started, so it's put back there by default.</summary>
    CGPoint parked;
    /// <summary>1 while the pointer is unhooked and hidden; put back exactly once.</summary>
    int unhooked;
    volatile bool watchingPointer;
    volatile bool watchingHands;
    /// <summary>Who wants the person's own hands watched: the KVM's guest, the Assistant driving.</summary>
    readonly HashSet<string> handsOwners = [];
    const string KvmOwner = "Kvm";

    public MacInputCapture(IRemoteInput input)
    {
        this.input = input;
        current = this;
        this.capture = new TapLoop("Notcho keyboard and mouse", HidEventTap, TapOptionDefault);
        this.watch = new TapLoop("Notcho keyboard and mouse watch", SessionEventTap, TapOptionListenOnly);
        // Accessibility taken away: the capture ends at once rather than hold the input, and the watch goes.
        MacTapGuard.Lost += () =>
        {
            if (this.IsCapturing)
            {
                this.Stop();
                this.Ended?.Invoke(this, EventArgs.Empty);
            }
            this.watch.Stop();
        };
    }

    public event Action<PointerMove>? PointerMoved;

    public event Action? OwnInput;

    public event Action<CapturedInput>? Captured;

    public event EventHandler? Ended;

    public bool IsSupported => true;

    public bool IsTrusted => this.input.IsTrusted;

    public void RequestTrust() => this.input.RequestTrust();

    public bool IsSecureInput => IsSecureEventInputEnabled();

    public bool IsCapturing => this.capture.IsRunning;

    // ---------------------------------------------------------------------------------------------
    // Watching
    // ---------------------------------------------------------------------------------------------

    public bool WatchPointer(bool on)
    {
        this.watchingPointer = on;
        return this.Rewatch();
    }

    public bool WatchOwnInput(bool on) => this.WatchOwnInput(KvmOwner, on);

    public bool CanWatchOwnInput => true;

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
        return this.Rewatch();
    }

    /// <summary>The watch tap with what's wanted of it now: none, moves, or the person's hands as well.</summary>
    bool Rewatch()
    {
        lock (this.gate)
        {
            var mask = this.watchingHands ? HandsMask : this.watchingPointer ? MoveMask : 0;
            if (mask == this.watch.Mask && (mask == 0 || this.watch.IsRunning))
                return true;
            this.watch.Stop();
            if (mask == 0)
                return true;
            return this.IsTrusted && this.watch.Start(mask, () => false);
        }
    }

    /// <summary>A watched event: never kept back.</summary>
    void Watched(uint type, IntPtr evt)
    {
        var posted = CGEventGetIntegerValueField(evt, SourceUserDataField) == MacRemoteInput.PostedMark;
        if (this.watchingHands && !posted)
            this.OwnInput?.Invoke();
        var move = type is MouseMoved or LeftMouseDragged or RightMouseDragged or OtherMouseDragged;
        if (this.watchingPointer && move && !posted)
        {
            var at = CGEventGetLocation(evt);
            this.PointerMoved?.Invoke(new PointerMove(new Point(at.X, at.Y), CGEventGetDoubleValueField(evt, MouseDeltaXField), CGEventGetDoubleValueField(evt, MouseDeltaYField)));
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Capturing
    // ---------------------------------------------------------------------------------------------

    public bool Start(TimeSpan limit)
    {
        this.Stop();
        if (!this.IsTrusted)
            return false;
        this.Extend(limit);
        this.buttons.Clear();
        using (var now = new CGEvent((CGEventSource?)null))
            this.parked = now.Location;
        this.capture.Expired = () =>
        {
            this.PutPointerBack(null);
            this.Ended?.Invoke(this, EventArgs.Empty);
        };
        if (!this.capture.Start(AllMask, () => Environment.TickCount64 >= Interlocked.Read(ref this.deadline)))
            return false;

        // The mouse moves nothing on this Mac now: its moves still come, as deltas, however far it goes.
        CGAssociateMouseAndMouseCursorPosition(false);
        CGDisplayHideCursor(CGMainDisplayID());
        Interlocked.Exchange(ref this.unhooked, 1);
        return true;
    }

    public void Extend(TimeSpan limit) => Interlocked.Exchange(ref this.deadline, Environment.TickCount64 + (long)limit.TotalMilliseconds);

    public void Stop(Point? pointer = null)
    {
        this.capture.Expired = null;
        this.capture.Stop();
        this.PutPointerBack(pointer);
    }

    /// <summary>The pointer hooked to the mouse again and shown, where it's asked to be or where it was. Once per capture.</summary>
    void PutPointerBack(Point? pointer)
    {
        if (Interlocked.Exchange(ref this.unhooked, 0) == 0)
            return;
        var at = pointer is { } p ? new CGPoint(p.X, p.Y) : this.parked;
        CGWarpMouseCursorPosition(at);
        CGAssociateMouseAndMouseCursorPosition(true);
        CGDisplayShowCursor(CGMainDisplayID());
    }

    /// <summary>A captured event: handed on, and kept back. Zero swallows it.</summary>
    IntPtr Take(uint type, IntPtr evt)
    {
        // Past the limit, everything goes through, though the tap is still there for a moment.
        if (Environment.TickCount64 >= Interlocked.Read(ref this.deadline))
            return evt;
        // What Notcho posted itself (Escape calling a drag off as the pointer crosses) is this Mac's, never the other's.
        if (CGEventGetIntegerValueField(evt, SourceUserDataField) == MacRemoteInput.PostedMark)
            return evt;
        var taken = Read(type, evt);
        // A button held as the pointer crossed (a drag reaching the edge) is let go of here, and not sent: the other
        // computer never had its down, and this Mac would otherwise think it still held when the pointer came back.
        if (taken is { Kind: CapturedKind.Button } click && !this.buttons.Take(click.Button, click.Down))
            return evt;
        if (taken is { } input)
            this.Captured?.Invoke(input);
        // A key let go of goes through here too: one held as the pointer crossed (a Shift) would otherwise stay down on
        // this Mac. An up alone does nothing in an app.
        var up = type == KeyUp || (type == FlagsChanged && taken is { Down: false });
        return up ? evt : IntPtr.Zero;
    }

    /// <summary>An event as input to hand on, or null for one that isn't (a gesture, fn, a key no other system has).</summary>
    static CapturedInput? Read(uint type, IntPtr evt)
    {
        switch (type)
        {
            case MouseMoved:
            case LeftMouseDragged:
            case RightMouseDragged:
            case OtherMouseDragged:
                return CapturedInput.Move(CGEventGetDoubleValueField(evt, MouseDeltaXField), CGEventGetDoubleValueField(evt, MouseDeltaYField));
            case LeftMouseDown:
            case LeftMouseUp:
                return CapturedInput.Click(0, type == LeftMouseDown);
            case RightMouseDown:
            case RightMouseUp:
                return CapturedInput.Click(1, type == RightMouseDown);
            case OtherMouseDown:
            case OtherMouseUp:
                var button = (int)CGEventGetIntegerValueField(evt, MouseButtonNumberField);
                return button is >= 2 and <= 4 ? CapturedInput.Click(button, type == OtherMouseDown) : null;
            case ScrollWheel:
                // A trackpad's (continuous) in pixels, a wheel's in lines; up is positive here, down the way the page moves.
                return CGEventGetIntegerValueField(evt, ScrollIsContinuousField) != 0
                    ? CapturedInput.Scroll(-CGEventGetDoubleValueField(evt, ScrollPointsXField), -CGEventGetDoubleValueField(evt, ScrollPointsYField), false)
                    : CapturedInput.Scroll(-CGEventGetIntegerValueField(evt, ScrollLinesXField), -CGEventGetIntegerValueField(evt, ScrollLinesYField), true);
            case KeyDown:
            case KeyUp:
                return InputKeys.FromMac((ushort)CGEventGetIntegerValueField(evt, KeycodeField)) is { } key
                    ? CapturedInput.Press(key, type == KeyDown)
                    : null;
            case FlagsChanged:
                return Modifier(evt);
            default:
                return null;
        }
    }

    /// <summary>
    /// A modifier went down or up: told by its own bit in the flags after it. Caps Lock comes once per press, as a
    /// toggle; it's handed on as a press, which the other computer toggles by.
    /// </summary>
    static CapturedInput? Modifier(IntPtr evt)
    {
        var code = (ushort)CGEventGetIntegerValueField(evt, KeycodeField);
        if (InputKeys.FromMac(code) is not { } key)
            return null;
        if (code == CapsLockKey)
            return CapturedInput.Press(key, true);
        var down = ModifierBits.TryGetValue(code, out var bit) && (CGEventGetFlags(evt) & bit) != 0;
        return CapturedInput.Press(key, down);
    }

    [UnmanagedCallersOnly]
    static IntPtr OnCapture(IntPtr proxy, uint type, IntPtr evt, IntPtr userInfo)
    {
        try
        {
            if (current is not { } self)
                return evt;
            if (type is TapDisabledByTimeout or TapDisabledByUserInput)
            {
                self.capture.Rearm();
                return evt;
            }
            return self.Take(type, evt);
        }
        catch
        {
            // Nothing may escape into the event system; an event that can't be read is still kept back.
            return IntPtr.Zero;
        }
    }

    [UnmanagedCallersOnly]
    static IntPtr OnWatch(IntPtr proxy, uint type, IntPtr evt, IntPtr userInfo)
    {
        try
        {
            if (current is not { } self)
                return evt;
            if (type is TapDisabledByTimeout or TapDisabledByUserInput)
                self.watch.Rearm();
            else
                self.Watched(type, evt);
        }
        catch
        {
            // A listening tap keeps nothing back, whatever happens here.
        }
        return evt;
    }

    /// <summary>
    /// One tap on a thread and run loop of its own, run in short slices so a limit is seen within a quarter of a second
    /// whatever the main thread is doing. Stopped from any thread, its own included.
    /// </summary>
    sealed class TapLoop(string name, int place, int options)
    {
        IntPtr tap;
        IntPtr loop;
        Thread? thread;
        volatile bool stopping;

        public ulong Mask { get; private set; }

        public bool IsRunning => this.tap != IntPtr.Zero;

        /// <summary>Called on the tap's thread when its limit stopped it, not a <see cref="Stop"/>.</summary>
        public Action? Expired { get; set; }

        public bool Start(ulong mask, Func<bool> expired)
        {
            this.Stop();
            this.stopping = false;
            this.Mask = mask;
            using var ready = new ManualResetEventSlim();
            var worker = new Thread(() => this.Run(ready, mask, expired)) { IsBackground = true, Name = name };
            worker.Start();
            ready.Wait();
            if (this.tap == IntPtr.Zero)
            {
                worker.Join(TimeSpan.FromSeconds(1));
                this.Mask = 0;
                return false;
            }
            this.thread = worker;
            return true;
        }

        public void Rearm()
        {
            // Never armed again once Notcho isn't allowed: macOS would hold every key and click for it (see MacTapGuard).
            if (this.tap != IntPtr.Zero && MacTapGuard.Allowed)
                CGEventTapEnable(this.tap, true);
        }

        public void Stop()
        {
            this.Mask = 0;
            if (this.tap == IntPtr.Zero)
                return;
            this.stopping = true;
            CFRunLoopStop(this.loop);
            // From the tap's own thread (a key that brings the pointer home), it ends as the callback returns.
            if (Thread.CurrentThread != this.thread)
                this.thread?.Join(TimeSpan.FromSeconds(2));
            this.thread = null;
            this.tap = IntPtr.Zero;
            this.loop = IntPtr.Zero;
        }

        unsafe void Run(ManualResetEventSlim ready, ulong mask, Func<bool> expired)
        {
            delegate* unmanaged<IntPtr, uint, IntPtr, IntPtr, IntPtr> callback = options == TapOptionListenOnly ? &OnWatch : &OnCapture;
            var port = CGEventTapCreate(place, HeadInsertEventTap, options, mask, callback, IntPtr.Zero);
            if (port == IntPtr.Zero && place == HidEventTap)
                port = CGEventTapCreate(SessionEventTap, HeadInsertEventTap, options, mask, callback, IntPtr.Zero);
            if (port == IntPtr.Zero)
            {
                ready.Set();
                return;
            }

            var runLoop = CFRunLoopGetCurrent();
            var source = CFMachPortCreateRunLoopSource(IntPtr.Zero, port, 0);
            // The default mode by name, which this thread runs (see MacGlobalKey for why not "common modes").
            using var defaultMode = new NSString("kCFRunLoopDefaultMode");
            CFRunLoopAddSource(runLoop, source, defaultMode.Handle);
            CGEventTapEnable(port, true);
            this.loop = runLoop;
            this.tap = port;
            MacTapGuard.Add(this, port);
            ready.Set();

            var ended = false;
            while (!this.stopping && !ended)
            {
                CFRunLoopRunInMode(defaultMode.Handle, 0.25, false);
                ended = expired();
            }

            MacTapGuard.Remove(this);
            CGEventTapEnable(port, false);
            CFRunLoopRemoveSource(runLoop, source, defaultMode.Handle);
            CFMachPortInvalidate(port);
            CFRelease(source);
            CFRelease(port);
            if (ended && !this.stopping)
            {
                this.tap = IntPtr.Zero;
                this.loop = IntPtr.Zero;
                this.Mask = 0;
                this.Expired?.Invoke();
            }
        }
    }
}

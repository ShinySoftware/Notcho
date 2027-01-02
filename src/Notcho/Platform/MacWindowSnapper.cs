using System.Runtime.InteropServices;
using AppKit;
using CoreGraphics;
using Foundation;
using Shiny;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// Snap on a Mac: other apps' windows found through the window server's list (the front one, or the one under the
/// pointer) and moved and resized through Accessibility, which macOS asks to allow once. Drags are followed with an event
/// tap on the left button's events, on a thread of its own: with the drag key held, the click is kept from the app and the
/// window follows the pointer; with title bars, a window the app moves itself is watched as it goes. The preview is a
/// see-through panel per display, above the windows, that ignores the mouse and never takes the keyboard.
/// </summary>
/// <remarks>
/// Every frame here is in points from the primary display's top-left corner, y down: Accessibility's and the window
/// list's own. AppKit's screens (from the bottom left, y up) are flipped against the primary display's height
/// (<see cref="SnapGeometry.Flip"/>). The keys stay with <see cref="IGlobalKey"/>'s one tap; this tap sees only the left
/// button, and only while dragging is turned on.
/// </remarks>
[Singleton]
sealed class MacWindowSnapper : IWindowSnapper
{
    const string ApplicationServicesLib = "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices";
    const string CoreGraphicsLib = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    const string CoreFoundationLib = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    const int AXValueCGPointType = 1;
    const int AXValueCGSizeType = 2;
    /// <summary>How long an app gets to answer: one that's stuck is given up on rather than holding the main thread.</summary>
    const float MessagingTimeout = 0.5f;

    const int SessionEventTap = 1;
    const int HeadInsertEventTap = 0;
    const int TapOptionDefault = 0;
    const uint LeftMouseDown = 1;
    const uint LeftMouseUp = 2;
    const uint LeftMouseDragged = 6;
    const uint TapDisabledByTimeout = 0xFFFFFFFE;
    const uint TapDisabledByUserInput = 0xFFFFFFFF;
    const ulong ControlFlag = 0x40000;
    const ulong OptionFlag = 0x80000;
    const ulong ShiftFlag = 0x20000;
    const ulong CommandFlag = 0x100000;
    const ulong ModifierMask = ControlFlag | OptionFlag | ShiftFlag | CommandFlag;

    const uint OnScreenOnly = 1;
    const uint IncludingWindow = 8;
    const uint ExcludeDesktopElements = 16;

    [DllImport(ApplicationServicesLib)]
    static extern IntPtr AXUIElementCreateApplication(int pid);

    [DllImport(ApplicationServicesLib)]
    static extern int AXUIElementSetMessagingTimeout(IntPtr element, float seconds);

    [DllImport(ApplicationServicesLib)]
    static extern int AXUIElementCopyAttributeValue(IntPtr element, IntPtr attribute, out IntPtr value);

    [DllImport(ApplicationServicesLib)]
    static extern int AXUIElementSetAttributeValue(IntPtr element, IntPtr attribute, IntPtr value);

    [DllImport(ApplicationServicesLib)]
    static extern IntPtr AXValueCreate(int type, IntPtr value);

    [DllImport(ApplicationServicesLib)]
    [return: MarshalAs(UnmanagedType.I1)]
    static extern bool AXValueGetValue(IntPtr value, int type, IntPtr result);

    [DllImport(CoreGraphicsLib)]
    static extern IntPtr CGWindowListCopyWindowInfo(uint option, uint relativeToWindow);

    [DllImport(CoreGraphicsLib)]
    static extern unsafe IntPtr CGEventTapCreate(int tap, int place, int options, ulong eventsOfInterest, delegate* unmanaged<IntPtr, uint, IntPtr, IntPtr, IntPtr> callback, IntPtr userInfo);

    [DllImport(CoreGraphicsLib)]
    static extern void CGEventTapEnable(IntPtr tap, [MarshalAs(UnmanagedType.I1)] bool enable);

    [DllImport(CoreGraphicsLib)]
    static extern ulong CGEventGetFlags(IntPtr evt);

    [DllImport(CoreGraphicsLib)]
    static extern CGPoint CGEventGetLocation(IntPtr evt);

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
    static extern IntPtr CFRetain(IntPtr value);

    [DllImport(CoreFoundationLib)]
    static extern void CFRelease(IntPtr value);

    [DllImport(CoreFoundationLib)]
    static extern nint CFArrayGetCount(IntPtr array);

    [DllImport(CoreFoundationLib)]
    static extern IntPtr CFArrayGetValueAtIndex(IntPtr array, nint index);

    [DllImport(CoreFoundationLib)]
    static extern byte CFBooleanGetValue(IntPtr boolean);

    static readonly NSString WindowsAttribute = new("AXWindows");
    static readonly NSString FocusedWindow = new("AXFocusedWindow");
    static readonly NSString Position = new("AXPosition");
    static readonly NSString Size = new("AXSize");
    static readonly NSString FullScreen = new("AXFullScreen");
    static readonly NSString Minimized = new("AXMinimized");

    static readonly NSString NumberKey = new("kCGWindowNumber");
    static readonly NSString OwnerPidKey = new("kCGWindowOwnerPID");
    static readonly NSString OwnerNameKey = new("kCGWindowOwnerName");
    static readonly NSString LayerKey = new("kCGWindowLayer");
    static readonly NSString BoundsKey = new("kCGWindowBounds");
    static readonly NSString AlphaKey = new("kCGWindowAlpha");

    /// <summary>The snapper whose tap is running, for the unmanaged callback.</summary>
    static MacWindowSnapper? current;

    readonly IRemoteInput input;
    /// <summary>Guards the drag's state, set on the tap's thread and read on the main one.</summary>
    readonly object gate = new();
    /// <summary>The preview's panel on each display, by its place in the list of screens, made when first shown there.</summary>
    readonly Dictionary<int, NSPanel> previews = [];
    NSObject? screensObserver;

    IntPtr tap;
    IntPtr loop;
    Thread? thread;
    volatile bool stopping;
    /// <summary>The modifiers held to drag a window from anywhere in it; zero for none. Read on the tap's thread.</summary>
    volatile uint dragFlags;
    volatile bool titleBars;

    /// <summary>The drag going on: the window, and whether it's being moved here (a key held) or watched as its app moves it.</summary>
    Drag? drag;
    /// <summary>Where the pointer is now in a drag, from the tap; the main thread catches up with it.</summary>
    CGPoint pointer;
    /// <summary>A catch-up is already on its way to the main thread, so the tap doesn't send one for every event.</summary>
    bool catchingUp;

    /// <summary>One drag: the window, its frame when it started, and where the pointer was then.</summary>
    sealed class Drag(CgWindow window, bool moving, CGPoint from)
    {
        public CgWindow Window { get; } = window;
        /// <summary>Moved here with the drag key held, rather than by its app from its title bar.</summary>
        public bool Moving { get; } = moving;
        public CGPoint From { get; } = from;
        /// <summary>Its app has moved it since the drag started: it's being dragged by its title bar, not clicked in.</summary>
        public bool Moved { get; set; }
        public SnapWindow? Snap { get; set; }
    }

    public MacWindowSnapper(IRemoteInput input)
    {
        this.input = input;
        // Accessibility taken away: the tap goes at once, keeping what's followed; given back, it's made again for that.
        MacTapGuard.Lost += () =>
        {
            this.TakeDownTap();
            lock (this.gate)
                this.drag = null;
            this.Preview(null);
        };
        MacTapGuard.Regained += () =>
        {
            if (this.dragFlags != 0 || this.titleBars)
                this.EnsureTap();
        };
    }

    public event EventHandler<SnapDrag>? Dragging;

    public event EventHandler<SnapDrag>? Dropped;

    public bool IsTrusted => this.input.IsTrusted;

    public void RequestTrust() => this.input.RequestTrust();

    public bool CanFollowTitleBars => true;

    // ---------------------------------------------------------------------------------------------
    // Displays and windows
    // ---------------------------------------------------------------------------------------------

    public IReadOnlyList<SnapDisplay> Displays()
    {
        var screens = NSScreen.Screens;
        if (screens.Length == 0)
            return [];
        var height = screens[0].Frame.Height;
        return screens.Select((s, i) => new SnapDisplay(
            (s.DeviceDescription["NSScreenNumber"] as NSNumber)?.ToString() ?? i.ToString(),
            s.LocalizedName,
            SnapGeometry.Flip(ToRect(s.Frame), height),
            SnapGeometry.Flip(ToRect(s.VisibleFrame), height))).ToList();
    }

    public SnapWindow? FrontWindow()
    {
        var me = Environment.ProcessId;
        var front = OnScreen().FirstOrDefault(w => w.Pid != me && w.Layer == 0);
        return front == null ? null : ToSnap(front);
    }

    public IReadOnlyList<SnapWindow> Windows()
    {
        var me = Environment.ProcessId;
        var paths = new Dictionary<int, string?>();
        string? PathOf(int pid)
        {
            if (!paths.TryGetValue(pid, out var path))
            {
                path = NSRunningApplication.GetRunningApplication(pid)?.BundleUrl?.Path;
                paths[pid] = path;
            }
            return path;
        }
        return OnScreen().Where(w => w.Pid != me && w.Layer == 0).Select(w => ToSnap(w) with { AppPath = PathOf(w.Pid) }).ToList();
    }

    /// <summary>The window is minimised to the Dock, asked of its Accessibility element (kept from when it was listed).</summary>
    internal static bool IsMinimized(SnapWindow window)
    {
        if (window.Handle is not AxWindow ax)
            return false;
        var element = ax.Element();
        return element != IntPtr.Zero && Flag(element, Minimized);
    }

    /// <summary>Minimises a window to the Dock, or brings it back, through its Accessibility element.</summary>
    internal static bool SetMinimized(SnapWindow window, bool minimized)
    {
        if (window.Handle is not AxWindow ax)
            return false;
        var element = ax.Element();
        if (element == IntPtr.Zero)
            return false;
        // An NSNumber made from a bool is a CFBoolean, toll-free.
        using var value = NSNumber.FromBoolean(minimized);
        return AXUIElementSetAttributeValue(element, Minimized.Handle, value.Handle) == 0;
    }

    /// <summary>A window as Snap knows it: its number for an id, with a handle that finds its Accessibility element when moved.</summary>
    static SnapWindow ToSnap(CgWindow window)
        => new(window.Number.ToString(), window.App, ToRect(window.Bounds)) { Handle = new AxWindow(window.Pid, window.Bounds) };

    public Rect? Move(SnapWindow window, Rect frame)
    {
        if (window.Handle is not AxWindow ax || !this.IsTrusted)
            return null;
        var element = ax.Element();
        // Full screen windows have a Space of their own, and minimised ones aren't anywhere to move.
        if (element == IntPtr.Zero || Flag(element, FullScreen) || Flag(element, Minimized))
            return null;
        // Size, then place, then size again: a window too big for where it starts may be kept from growing until it's moved,
        // and one moved to another display may be made to fit the first before it's there.
        WriteSize(element, new CGSize(frame.Width, frame.Height));
        WritePoint(element, new CGPoint(frame.X, frame.Y));
        WriteSize(element, new CGSize(frame.Width, frame.Height));
        // A window that keeps a size of its own (fixed, or a minimum) is left at the place, at the size it chose.
        return ReadPoint(element) is { } at && ReadSize(element) is { } size ? new Rect(at.X, at.Y, size.Width, size.Height) : frame;
    }

    /// <summary>
    /// A window on the window server's list: its number, its app's process and name, its layer (0 for an app's ordinary
    /// windows) and its frame from the primary display's top-left corner.
    /// </summary>
    internal sealed record CgWindow(uint Number, int Pid, string App, int Layer, CGRect Bounds);

    /// <summary>Every window on screen that can be seen, front to back, Notcho's own and every layer's included.</summary>
    internal static List<CgWindow> OnScreen() => List(OnScreenOnly | ExcludeDesktopElements, 0);

    static List<CgWindow> List(uint option, uint relativeTo)
    {
        using var pool = new NSAutoreleasePool();
        var handle = CGWindowListCopyWindowInfo(option, relativeTo);
        if (handle == IntPtr.Zero)
            return [];
        using var list = ObjCRuntime.Runtime.GetNSObject<NSArray>(handle, owns: true);
        if (list == null)
            return [];
        return Enumerable.Range(0, (int)list.Count)
            .Select(i => list.GetItem<NSDictionary>((nuint)i))
            .OfType<NSDictionary>()
            .Select(Read)
            .OfType<CgWindow>()
            .Where(w => w.Bounds.Width >= 24 && w.Bounds.Height >= 24)
            .ToList();
    }

    static CgWindow? Read(NSDictionary entry)
    {
        if (entry[NumberKey] is not NSNumber number || entry[BoundsKey] is not NSDictionary boundsEntry || !CGRect.TryParse(boundsEntry, out var bounds))
            return null;
        var alpha = (entry[AlphaKey] as NSNumber)?.DoubleValue ?? 1;
        if (alpha <= 0)
            return null;
        var pid = (entry[OwnerPidKey] as NSNumber)?.Int32Value ?? 0;
        var layer = (entry[LayerKey] as NSNumber)?.Int32Value ?? -1;
        return new CgWindow(number.UInt32Value, pid, entry[OwnerNameKey]?.ToString() ?? "", layer, bounds);
    }

    /// <summary>
    /// The window under a point, if it's another app's ordinary window: the front-most window there of any layer, so a
    /// menu, a panel or Notcho's own notch over it keeps the click.
    /// </summary>
    static CgWindow? WindowAt(CGPoint point)
    {
        var me = Environment.ProcessId;
        var displays = NSScreen.Screens.Select(s => s.Frame.Size).ToList();
        var top = OnScreen().FirstOrDefault(w => w.Layer >= 0 && w.Bounds.Contains(point) && !IsDockOverlay(w, displays) && w.App != WindowServer);
        return top is { Layer: 0 } && top.Pid != me ? top : null;
    }

    /// <summary>
    /// The window server's own windows: the pointer itself is one, listed right where it points (once Notcho may record
    /// the screen), so it's under every point asked about and never a window to stop at.
    /// </summary>
    const string WindowServer = "Window Server";

    /// <summary>
    /// The Dock's see-through window over a whole display (there at times, for its gestures and Mission Control): clicks
    /// go through it, so it's no window to stop at when looking for the one under the pointer.
    /// </summary>
    static bool IsDockOverlay(CgWindow window, IReadOnlyList<CGSize> displays)
        => window.App == "Dock" && window.Layer > 0 && displays.Any(d => Math.Abs(d.Width - window.Bounds.Width) < 1 && Math.Abs(d.Height - window.Bounds.Height) < 1);

    /// <summary>
    /// Another app's ordinary window under a point (from the primary display's top-left corner), with its number to
    /// follow it by: for the virtual display's window, which takes windows dropped on it and moves them with <see cref="Move"/>.
    /// </summary>
    internal static (SnapWindow Window, uint Number)? WindowUnder(CGPoint point)
        => WindowAt(point) is { } window ? (ToSnap(window), window.Number) : null;

    /// <summary>
    /// A window by its number as it is now, for moving: its handle finds its Accessibility element by the frame it has
    /// now, not where it was when it was first found (a window dragged since would match nothing). Null once it's gone.
    /// </summary>
    internal static SnapWindow? WindowNow(uint number) => List(IncludingWindow, number).FirstOrDefault(w => w.Number == number) is { } window ? ToSnap(window) : null;

    /// <summary>A window's frame now by its number, as <see cref="WindowUnder"/> gave it, or null once it's gone.</summary>
    internal static CGRect? FrameOf(uint number) => BoundsOf(number);

    /// <summary>A window's frame now, from the window server, or null once it's gone.</summary>
    static CGRect? BoundsOf(uint number) => List(IncludingWindow, number).FirstOrDefault(w => w.Number == number)?.Bounds;

    /// <summary>
    /// A window's Accessibility element, found the first time it's needed: among its app's windows, the one with the
    /// frame the window server gave, or the app's focused window when none matches. Kept until the handle goes.
    /// </summary>
    sealed class AxWindow(int pid, CGRect bounds)
    {
        IntPtr element;

        public IntPtr Element()
        {
            if (this.element != IntPtr.Zero)
                return this.element;
            var app = AXUIElementCreateApplication(pid);
            if (app == IntPtr.Zero)
                return IntPtr.Zero;
            try
            {
                AXUIElementSetMessagingTimeout(app, MessagingTimeout);
                this.element = this.Matching(app);
                if (this.element == IntPtr.Zero && AXUIElementCopyAttributeValue(app, FocusedWindow.Handle, out var focused) == 0)
                    this.element = focused;
                return this.element;
            }
            finally
            {
                CFRelease(app);
            }
        }

        /// <summary>The app's window with the window server's frame, retained; zero when none has it.</summary>
        IntPtr Matching(IntPtr app)
        {
            if (AXUIElementCopyAttributeValue(app, WindowsAttribute.Handle, out var list) != 0 || list == IntPtr.Zero)
                return IntPtr.Zero;
            try
            {
                var frame = ToRect(bounds);
                var found = Enumerable.Range(0, (int)CFArrayGetCount(list))
                    .Select(i => CFArrayGetValueAtIndex(list, i))
                    .FirstOrDefault(w => ReadPoint(w) is { } at && ReadSize(w) is { } size && SnapGeometry.Near(new Rect(at.X, at.Y, size.Width, size.Height), frame, 2));
                return found == IntPtr.Zero ? IntPtr.Zero : CFRetain(found);
            }
            finally
            {
                CFRelease(list);
            }
        }

        ~AxWindow()
        {
            if (this.element != IntPtr.Zero)
                CFRelease(this.element);
        }
    }

    static bool Flag(IntPtr element, NSString attribute)
    {
        if (AXUIElementCopyAttributeValue(element, attribute.Handle, out var value) != 0 || value == IntPtr.Zero)
            return false;
        try
        {
            return CFBooleanGetValue(value) != 0;
        }
        finally
        {
            CFRelease(value);
        }
    }

    static unsafe CGPoint? ReadPoint(IntPtr element)
    {
        if (AXUIElementCopyAttributeValue(element, Position.Handle, out var value) != 0 || value == IntPtr.Zero)
            return null;
        try
        {
            CGPoint point;
            return AXValueGetValue(value, AXValueCGPointType, (IntPtr)(&point)) ? point : null;
        }
        finally
        {
            CFRelease(value);
        }
    }

    static unsafe CGSize? ReadSize(IntPtr element)
    {
        if (AXUIElementCopyAttributeValue(element, Size.Handle, out var value) != 0 || value == IntPtr.Zero)
            return null;
        try
        {
            CGSize size;
            return AXValueGetValue(value, AXValueCGSizeType, (IntPtr)(&size)) ? size : null;
        }
        finally
        {
            CFRelease(value);
        }
    }

    static unsafe void WritePoint(IntPtr element, CGPoint point)
    {
        var value = AXValueCreate(AXValueCGPointType, (IntPtr)(&point));
        if (value == IntPtr.Zero)
            return;
        AXUIElementSetAttributeValue(element, Position.Handle, value);
        CFRelease(value);
    }

    static unsafe void WriteSize(IntPtr element, CGSize size)
    {
        var value = AXValueCreate(AXValueCGSizeType, (IntPtr)(&size));
        if (value == IntPtr.Zero)
            return;
        AXUIElementSetAttributeValue(element, Size.Handle, value);
        CFRelease(value);
    }

    static Rect ToRect(CGRect r) => new(r.X, r.Y, r.Width, r.Height);

    // ---------------------------------------------------------------------------------------------
    // Drags
    // ---------------------------------------------------------------------------------------------

    public bool FollowDrags(SnapDragKey key, bool titleBars)
    {
        this.dragFlags = key switch
        {
            SnapDragKey.Option => (uint)(OptionFlag >> 16),
            SnapDragKey.ControlOption => (uint)((ControlFlag | OptionFlag) >> 16),
            _ => 0
        };
        this.titleBars = titleBars;
        return this.EnsureTap();
    }

    public void StopDrags()
    {
        this.dragFlags = 0;
        this.titleBars = false;
        this.TakeDownTap();
        lock (this.gate)
            this.drag = null;
        this.Preview(null);
    }

    /// <summary>Takes the tap down, whatever's followed: on a stop, or when Accessibility has gone.</summary>
    void TakeDownTap()
    {
        if (this.tap != IntPtr.Zero)
        {
            this.stopping = true;
            CFRunLoopStop(this.loop);
            this.thread?.Join(TimeSpan.FromSeconds(2));
        }
        this.thread = null;
        this.tap = IntPtr.Zero;
        this.loop = IntPtr.Zero;
        if (current == this)
            current = null;
    }

    /// <summary>The tap, made on a thread of its own when there's none yet. False when macOS won't allow it (Accessibility).</summary>
    bool EnsureTap()
    {
        if (this.tap != IntPtr.Zero)
            return true;
        if (!this.IsTrusted)
            return false;

        current = this;
        this.stopping = false;
        using var ready = new ManualResetEventSlim();
        var worker = new Thread(() => this.Run(ready)) { IsBackground = true, Name = "Notcho snap drags" };
        worker.Start();
        ready.Wait();
        if (this.tap == IntPtr.Zero)
        {
            worker.Join(TimeSpan.FromSeconds(1));
            return false;
        }
        this.thread = worker;
        return true;
    }

    /// <summary>The tap's thread: makes the tap on the left button's events, runs its run loop until stopped, then takes it down.</summary>
    unsafe void Run(ManualResetEventSlim ready)
    {
        var mask = (1UL << (int)LeftMouseDown) | (1UL << (int)LeftMouseUp) | (1UL << (int)LeftMouseDragged);
        var port = CGEventTapCreate(SessionEventTap, HeadInsertEventTap, TapOptionDefault, mask, &OnEvent, IntPtr.Zero);
        if (port == IntPtr.Zero)
        {
            ready.Set();
            return;
        }

        var runLoop = CFRunLoopGetCurrent();
        var source = CFMachPortCreateRunLoopSource(IntPtr.Zero, port, 0);
        // The default mode by its own name, as the key tap does: "common modes" only works by CFRunLoop's own constant.
        using var defaultMode = new NSString("kCFRunLoopDefaultMode");
        CFRunLoopAddSource(runLoop, source, defaultMode.Handle);
        CGEventTapEnable(port, true);
        this.loop = runLoop;
        this.tap = port;
        MacTapGuard.Add(this, port);
        ready.Set();

        while (!this.stopping)
            CFRunLoopRunInMode(defaultMode.Handle, 1.0, false);

        MacTapGuard.Remove(this);
        CGEventTapEnable(port, false);
        CFRunLoopRemoveSource(runLoop, source, defaultMode.Handle);
        CFMachPortInvalidate(port);
        CFRelease(source);
        CFRelease(port);
    }

    [UnmanagedCallersOnly]
    static IntPtr OnEvent(IntPtr proxy, uint type, IntPtr evt, IntPtr userInfo)
    {
        try
        {
            return current?.Handle(type, evt) ?? evt;
        }
        catch
        {
            // Nothing may escape into the event system.
            return evt;
        }
    }

    /// <summary>
    /// One of the left button's events, on the tap's thread: the event to pass on, or zero to keep it from the app. A
    /// press with the drag key held on another app's window starts moving it, and that press and its release are kept
    /// from the app; any other press may be a title bar drag, watched as it goes. The drags between are always passed on,
    /// so the pointer moves as ever.
    /// </summary>
    IntPtr Handle(uint type, IntPtr evt)
    {
        if (type is TapDisabledByTimeout or TapDisabledByUserInput)
        {
            // Never armed again once Notcho isn't allowed: macOS would hold every key and click for it (see MacTapGuard).
            if (this.tap != IntPtr.Zero && MacTapGuard.Allowed)
                CGEventTapEnable(this.tap, true);
            return evt;
        }

        var at = CGEventGetLocation(evt);
        var held = (uint)((CGEventGetFlags(evt) & ModifierMask) >> 16);
        switch (type)
        {
            case LeftMouseDown:
                return this.Pressed(evt, at, held);
            case LeftMouseDragged:
                this.Moved(at);
                return evt;
            case LeftMouseUp:
                return this.Released(evt, at);
            default:
                return evt;
        }
    }

    IntPtr Pressed(IntPtr evt, CGPoint at, uint held)
    {
        var wanted = this.dragFlags;
        if (wanted != 0 && held == wanted && WindowAt(at) is { } window)
        {
            this.Start(new Drag(window, moving: true, at));
            return IntPtr.Zero;
        }
        // A plain press may start a title bar drag: which window it's on is found on the main thread, as it's passed on.
        if (this.titleBars && held == 0)
            NSApplication.SharedApplication.BeginInvokeOnMainThread(() => this.Watch(at));
        return evt;
    }

    /// <summary>On the main thread: the window under a plain press, watched in case its app moves it.</summary>
    void Watch(CGPoint at)
    {
        // Let go already (a click, not a drag): there's nothing to watch.
        if ((NSEvent.CurrentPressedMouseButtons & 1) == 0)
            return;
        if (WindowAt(at) is { } window)
            this.Start(new Drag(window, moving: false, at));
    }

    void Start(Drag started)
    {
        lock (this.gate)
        {
            this.drag = started;
            this.pointer = started.From;
        }
    }

    void Moved(CGPoint at)
    {
        lock (this.gate)
        {
            if (this.drag == null)
                return;
            this.pointer = at;
            if (this.catchingUp)
                return;
            this.catchingUp = true;
        }
        NSApplication.SharedApplication.BeginInvokeOnMainThread(this.CatchUp);
    }

    IntPtr Released(IntPtr evt, CGPoint at)
    {
        Drag? ended;
        lock (this.gate)
        {
            ended = this.drag;
            this.drag = null;
            this.pointer = at;
        }
        if (ended == null)
            return evt;
        NSApplication.SharedApplication.BeginInvokeOnMainThread(() => this.End(ended, at));
        // The release of a press kept from the app is kept from it too.
        return ended.Moving ? IntPtr.Zero : evt;
    }

    /// <summary>
    /// On the main thread, with the pointer where it is now: a window moved here follows it, keeping where it was
    /// grabbed; a window watched counts as dragged once its app has moved it. Either way, Snap hears where the pointer is.
    /// </summary>
    void CatchUp()
    {
        Drag? going;
        CGPoint at;
        lock (this.gate)
        {
            this.catchingUp = false;
            going = this.drag;
            at = this.pointer;
        }
        if (going == null)
            return;
        going.Snap ??= ToSnap(going.Window);
        if (going.Moving)
        {
            var element = ((AxWindow)going.Snap.Handle!).Element();
            if (element != IntPtr.Zero)
                WritePoint(element, new CGPoint(going.Window.Bounds.X + at.X - going.From.X, going.Window.Bounds.Y + at.Y - going.From.Y));
        }
        else if (!going.Moved)
        {
            going.Moved = BoundsOf(going.Window.Number) is { } now && now.Size == going.Window.Bounds.Size
                && (Math.Abs(now.X - going.Window.Bounds.X) > 2 || Math.Abs(now.Y - going.Window.Bounds.Y) > 2);
        }
        if (going.Moving || going.Moved)
            this.Dragging?.Invoke(this, new SnapDrag(going.Snap, new Point(at.X, at.Y)));
    }

    /// <summary>On the main thread: a drag let go of, which Snap hears of if the window was moved at all.</summary>
    void End(Drag ended, CGPoint at)
    {
        if (!ended.Moving && !ended.Moved)
            return;
        ended.Snap ??= ToSnap(ended.Window);
        this.Dropped?.Invoke(this, new SnapDrag(ended.Snap, new Point(at.X, at.Y)));
    }

    // ---------------------------------------------------------------------------------------------
    // The preview
    // ---------------------------------------------------------------------------------------------

    /// <summary>How long the preview takes to move to a new frame on its display, or to fade in.</summary>
    const double PreviewMove = 0.12;

    public void Preview(Rect? frame)
    {
        if (!NSThread.IsMain)
        {
            NSApplication.SharedApplication.BeginInvokeOnMainThread(() => this.Preview(frame));
            return;
        }
        var screens = NSScreen.Screens;
        var index = frame is { } shown && screens.Length > 0
            ? SnapGeometry.DisplayAt(shown.Center, this.Displays().Select(d => d.Frame).ToList())
            : -1;
        foreach (var (_, panel) in this.previews.Where(p => p.Key != index && p.Value.IsVisible))
            panel.OrderOut(null);
        if (frame is not { } wanted || index < 0)
            return;

        this.screensObserver ??= NSNotificationCenter.DefaultCenter.AddObserver(NSApplication.DidChangeScreenParametersNotification, _ => this.DropPreviews());
        if (!this.previews.TryGetValue(index, out var preview))
        {
            preview = MakePreview();
            this.previews[index] = preview;
        }
        var flipped = SnapGeometry.Flip(wanted, screens[0].Frame.Height);
        var appKit = new CGRect(flipped.X, flipped.Y, flipped.Width, flipped.Height);
        if (!preview.IsVisible)
        {
            preview.SetFrame(appKit, true);
            preview.AlphaValue = 0;
            preview.OrderFrontRegardless();
        }
        NSAnimationContext.RunAnimation(context =>
        {
            context.Duration = PreviewMove;
            context.AllowsImplicitAnimation = true;
            var animator = (NSWindow)preview.Animator;
            animator.SetFrame(appKit, true);
            animator.AlphaValue = 1;
        });
    }

    /// <summary>The displays changed: the panels go, and the next preview makes its own for where the displays are now.</summary>
    void DropPreviews()
    {
        foreach (var panel in this.previews.Values)
        {
            panel.OrderOut(null);
            panel.Close();
            panel.Dispose();
        }
        this.previews.Clear();
    }

    /// <summary>
    /// A see-through panel above the windows, on every Space and over full screen apps, that ignores the mouse and never
    /// becomes key: a wash of the system's accent colour with a rounded edge, drawn by Core Animation.
    /// </summary>
    static NSPanel MakePreview()
    {
        var panel = new NSPanel(new CGRect(0, 0, 100, 100), NSWindowStyle.Borderless | NSWindowStyle.NonactivatingPanel, NSBackingStore.Buffered, false)
        {
            IsOpaque = false,
            BackgroundColor = NSColor.Clear,
            HasShadow = false,
            Level = NSWindowLevel.Floating,
            IgnoresMouseEvents = true,
            HidesOnDeactivate = false,
            CollectionBehavior = NSWindowCollectionBehavior.CanJoinAllSpaces | NSWindowCollectionBehavior.FullScreenAuxiliary | NSWindowCollectionBehavior.Stationary | NSWindowCollectionBehavior.IgnoresCycle
        };
        panel.ReleaseWhenClosed(false);
        var accent = NSColor.ControlAccent;
        panel.ContentView = new NSView(new CGRect(0, 0, 100, 100))
        {
            WantsLayer = true,
            AutoresizingMask = NSViewResizingMask.WidthSizable | NSViewResizingMask.HeightSizable
        };
        var layer = panel.ContentView.Layer!;
        layer.BackgroundColor = accent.ColorWithAlphaComponent(0.22f).CGColor;
        layer.BorderColor = accent.ColorWithAlphaComponent(0.8f).CGColor;
        layer.BorderWidth = 2;
        layer.CornerRadius = 10;
        return panel;
    }
}

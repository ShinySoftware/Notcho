using System.Runtime.InteropServices;
using AppKit;
using CoreGraphics;
using Foundation;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// Blocking input on a Mac, for Clean: an active event tap where HID events enter the window server, put in at the head
/// so it sees them before any other tap (Notcho's own watched keys included), that swallows every key down and up,
/// modifier change and system-defined event (the media, volume and brightness keys) by returning null, and in Everything
/// mode every mouse, scroll, tablet and gesture event too. Needs Accessibility, as the watched keys do.
/// </summary>
/// <remarks>
/// <para>
/// The tap runs on a thread and run loop of its own, so it never waits on the main thread, and it keeps its own limit:
/// once the clean's time and a little more has passed it lets everything through and takes itself down, even if
/// Notcho's main thread has stopped answering. macOS turns a tap off when it's slow; it's turned straight back on.
/// </para>
/// <para>
/// The overlay follows the full-screen pattern: a borderless, non-activating panel per display just above the screen
/// saver's level (over a slide show too) and on every Space, black, with the time left and how to finish faint in the
/// middle; in Keyboard mode only a small indicator at the top of the main display with its Finish button. A display
/// plugged in or taken away lays them out again. The power button, Touch ID and whatever macOS keeps for itself (Secure
/// Input, the login window) never reach a tap, so they can't be blocked.
/// </para>
/// </remarks>
[Singleton]
sealed class MacInputBlocker : IInputBlocker
{
    const string CoreGraphicsLib = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    const string CoreFoundationLib = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    const int HidEventTap = 0;
    const int SessionEventTap = 1;
    const int HeadInsertEventTap = 0;
    const int TapOptionDefault = 0;
    const uint KeyDown = 10;
    const uint KeyUp = 11;
    const uint FlagsChanged = 12;
    const uint SystemDefined = 14;
    const uint TapDisabledByTimeout = 0xFFFFFFFE;
    const uint TapDisabledByUserInput = 0xFFFFFFFF;
    const int KeycodeField = 9;
    const int AutorepeatField = 8;
    const long EscapeKey = 53;
    /// <summary>NX_SUBTYPE_AUX_MOUSE_BUTTONS: a mouse's extra buttons, which Keyboard mode leaves alone.</summary>
    const short AuxMouseButtons = 7;
    /// <summary>NX_SUBTYPE_AUX_CONTROL_BUTTONS: the media, volume and brightness keys.</summary>
    const short AuxControlButtons = 8;

    /// <summary>Keys, modifiers and the system-defined events the media keys come as.</summary>
    const ulong KeyMask = (1UL << (int)KeyDown) | (1UL << (int)KeyUp) | (1UL << (int)FlagsChanged) | (1UL << (int)SystemDefined);
    /// <summary>kCGEventMaskForAllEvents: every mouse, scroll, tablet and gesture event as well.</summary>
    const ulong AllMask = ~0UL;

    [DllImport(CoreGraphicsLib)]
    static extern unsafe IntPtr CGEventTapCreate(int tap, int place, int options, ulong eventsOfInterest, delegate* unmanaged<IntPtr, uint, IntPtr, IntPtr, IntPtr> callback, IntPtr userInfo);

    [DllImport(CoreGraphicsLib)]
    static extern void CGEventTapEnable(IntPtr tap, [MarshalAs(UnmanagedType.I1)] bool enable);

    [DllImport(CoreGraphicsLib)]
    static extern long CGEventGetIntegerValueField(IntPtr evt, int field);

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

    /// <summary>The blocker running now, for the unmanaged callback.</summary>
    static MacInputBlocker? current;

    readonly IRemoteInput input;
    readonly List<CleanPanel> panels = [];
    IntPtr tap;
    IntPtr loop;
    Thread? thread;
    volatile bool stopping;
    /// <summary>When the tap lets everything through and goes, on <see cref="Environment.TickCount64"/>'s clock, which no wall clock change moves.</summary>
    long deadline;
    /// <summary>The mode the tap blocks for; read on the tap's thread.</summary>
    volatile int blocking;
    CleanMode mode;
    CleanFace? face;
    NSObject? screensObserver;

    public MacInputBlocker(IRemoteInput input)
    {
        this.input = input;
        // Accessibility taken away mid-clean: it ends at once, as if its time were up, rather than hold the input.
        MacTapGuard.Lost += () =>
        {
            if (this.tap == IntPtr.Zero)
                return;
            this.Stop();
            this.Ended?.Invoke(this, EventArgs.Empty);
        };
    }

    public event EventHandler<CleanKey>? Key;

    public event EventHandler? FinishPressed;

    public event EventHandler? Ended;

    public bool IsTrusted => this.input.IsTrusted;

    public void RequestTrust() => this.input.RequestTrust();

    public bool Start(CleanMode mode, CleanFace face, TimeSpan limit)
    {
        this.Stop();
        if (!this.IsTrusted)
            return false;

        this.mode = mode;
        this.face = face;
        this.blocking = (int)mode;
        Interlocked.Exchange(ref this.deadline, Environment.TickCount64 + (long)limit.TotalMilliseconds);
        if (!this.StartTap(mode.BlocksPointer() ? AllMask : KeyMask))
            return false;

        try
        {
            this.Layout();
            this.screensObserver = NSNotificationCenter.DefaultCenter.AddObserver(NSApplication.DidChangeScreenParametersNotification, _ => this.Layout());
            return true;
        }
        catch (Exception ex)
        {
            // No overlay, no clean: the keyboard is never left blocked behind nothing.
            System.Diagnostics.Debug.WriteLine($"Clean: {ex}");
            this.Stop();
            return false;
        }
    }

    public void Show(CleanFace face)
    {
        this.face = face;
        foreach (var panel in this.panels)
            panel.View.Show(face);
    }

    public void Stop()
    {
        this.StopTap();
        if (this.screensObserver is { } observer)
            NSNotificationCenter.DefaultCenter.RemoveObserver(observer);
        this.screensObserver = null;
        this.DropPanels();
        this.face = null;
    }

    // ---------------------------------------------------------------------------------------------
    // The tap
    // ---------------------------------------------------------------------------------------------

    /// <summary>The tap, made on a thread of its own. False when macOS won't allow it.</summary>
    bool StartTap(ulong mask)
    {
        current = this;
        this.stopping = false;
        using var ready = new ManualResetEventSlim();
        var worker = new Thread(() => this.Run(ready, mask)) { IsBackground = true, Name = "Notcho clean" };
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

    /// <summary>The tap's thread: makes the tap, runs until stopped or its limit has passed, then takes the tap down.</summary>
    unsafe void Run(ManualResetEventSlim ready, ulong mask)
    {
        // Where HID events enter, so nothing sees a key before it; the session's tap if that's refused.
        var port = CGEventTapCreate(HidEventTap, HeadInsertEventTap, TapOptionDefault, mask, &OnEvent, IntPtr.Zero);
        if (port == IntPtr.Zero)
            port = CGEventTapCreate(SessionEventTap, HeadInsertEventTap, TapOptionDefault, mask, &OnEvent, IntPtr.Zero);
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

        // In short slices, so the limit is seen within a quarter of a second whatever the main thread is doing.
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
        if (expired && !this.stopping)
            this.Ended?.Invoke(this, EventArgs.Empty);
    }

    void StopTap()
    {
        if (this.tap == IntPtr.Zero)
            return;
        this.stopping = true;
        CFRunLoopStop(this.loop);
        this.thread?.Join(TimeSpan.FromSeconds(2));
        this.thread = null;
        this.tap = IntPtr.Zero;
        this.loop = IntPtr.Zero;
        if (current == this)
            current = null;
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
            // Nothing may escape into the event system; an event that can't be read is still kept back.
            return IntPtr.Zero;
        }
    }

    /// <summary>Reads one event: zero to swallow it, or the event to let it through.</summary>
    IntPtr Handle(uint type, IntPtr evt)
    {
        if (type is TapDisabledByTimeout or TapDisabledByUserInput)
        {
            // Never armed again once Notcho isn't allowed: macOS would hold every key and click for it (see MacTapGuard).
            if (this.tap != IntPtr.Zero && MacTapGuard.Allowed)
                CGEventTapEnable(this.tap, true);
            return evt;
        }
        // Past its limit everything goes through, though the tap is still there for a moment.
        if (this.stopping || Environment.TickCount64 >= Interlocked.Read(ref this.deadline))
            return evt;

        var mode = (CleanMode)this.blocking;
        switch (type)
        {
            case KeyDown:
            case KeyUp:
                this.OnKey(type, evt);
                return IntPtr.Zero;
            case FlagsChanged:
                this.Key?.Invoke(this, CleanKey.Other);
                return IntPtr.Zero;
            case SystemDefined:
                return this.OnSystemDefined(evt, mode);
            default:
                return mode.BlocksPointer() ? IntPtr.Zero : evt;
        }
    }

    /// <summary>A key down or up: Esc's own, any other key's down as another key; repeats say nothing new.</summary>
    void OnKey(uint type, IntPtr evt)
    {
        var escape = CGEventGetIntegerValueField(evt, KeycodeField) == EscapeKey;
        var repeat = CGEventGetIntegerValueField(evt, AutorepeatField) != 0;
        if (type == KeyUp && escape)
            this.Key?.Invoke(this, CleanKey.EscapeUp);
        else if (type == KeyDown && !repeat)
            this.Key?.Invoke(this, escape ? CleanKey.EscapeDown : CleanKey.Other);
    }

    /// <summary>
    /// A system-defined event: the media, volume and brightness keys are swallowed (and count as another key going down);
    /// a mouse's extra buttons only in Everything mode.
    /// </summary>
    IntPtr OnSystemDefined(IntPtr evt, CleanMode mode)
    {
        using var pool = new NSAutoreleasePool();
        // Read through AppKit, which knows the subtype and data1; the wrapper only borrows the tap's event.
        using var cg = ObjCRuntime.Runtime.GetINativeObject<CGEvent>(evt, false);
        var e = cg == null ? null : NSEvent.Create(cg);
        var subtype = e?.Subtype ?? AuxControlButtons;
        if (subtype == AuxMouseButtons)
            return mode.BlocksPointer() ? IntPtr.Zero : evt;
        // The key's state is the second byte of data1: 0x0A going down.
        var down = subtype == AuxControlButtons && ((e?.Data1 ?? 0) & 0xFF00) >> 8 == 0x0A;
        if (down)
            this.Key?.Invoke(this, CleanKey.Other);
        return IntPtr.Zero;
    }

    // ---------------------------------------------------------------------------------------------
    // The overlay
    // ---------------------------------------------------------------------------------------------

    /// <summary>A black panel on every display, or in Keyboard mode the indicator on the main one; made again from scratch.</summary>
    void Layout()
    {
        if (this.face is not { } face)
            return;
        this.DropPanels();
        var screens = NSScreen.Screens;
        if (this.mode.BlacksOut())
        {
            foreach (var screen in screens)
                this.panels.Add(new CleanPanel(screen.Frame, CleanView.Kind.Blackout, face, this.Finish));
        }
        else if (screens.Length > 0)
        {
            this.panels.Add(new CleanPanel(IndicatorFrame(screens[0]), CleanView.Kind.Indicator, face, this.Finish));
        }
        foreach (var panel in this.panels)
            panel.OrderFrontRegardless();
    }

    /// <summary>Centred at the top of the display with the menu bar, just under it (and the notch).</summary>
    static CGRect IndicatorFrame(NSScreen screen)
    {
        var frame = screen.Frame;
        var menuBar = frame.GetMaxY() - screen.VisibleFrame.GetMaxY();
        return new CGRect(frame.GetMidX() - CleanView.IndicatorWidth / 2, frame.GetMaxY() - menuBar - CleanView.IndicatorHeight - 10, CleanView.IndicatorWidth, CleanView.IndicatorHeight);
    }

    void Finish() => this.FinishPressed?.Invoke(this, EventArgs.Empty);

    void DropPanels()
    {
        foreach (var panel in this.panels)
        {
            panel.OrderOut(null);
            panel.Close();
            panel.Dispose();
        }
        this.panels.Clear();
    }

    /// <summary>
    /// A borderless, non-activating panel just above the screen saver's level, on every Space: it takes the clicks on it
    /// (on black, the pointer does nothing below; on the indicator, Finish) without ever taking the keyboard or bringing
    /// Notcho to the front.
    /// </summary>
    sealed class CleanPanel : NSPanel
    {
        public CleanPanel(CGRect frame, CleanView.Kind kind, CleanFace face, Action finish)
            : base(frame, NSWindowStyle.Borderless | NSWindowStyle.NonactivatingPanel, NSBackingStore.Buffered, false)
        {
            var black = kind == CleanView.Kind.Blackout;
            this.IsOpaque = black;
            this.BackgroundColor = black ? NSColor.Black : NSColor.Clear;
            this.HasShadow = !black;
            // Over the slide show's audience window, which is at the screen saver's level.
            this.Level = NSWindowLevel.ScreenSaver + 1;
            this.IgnoresMouseEvents = false;
            this.HidesOnDeactivate = false;
            this.BecomesKeyOnlyIfNeeded = true;
            this.ReleaseWhenClosed(false);
            this.CollectionBehavior = NSWindowCollectionBehavior.CanJoinAllSpaces | NSWindowCollectionBehavior.FullScreenAuxiliary | NSWindowCollectionBehavior.Stationary | NSWindowCollectionBehavior.IgnoresCycle;
            this.View = new CleanView(new CGRect(CGPoint.Empty, frame.Size), kind, face, finish);
            this.ContentView = this.View;
        }

        public CleanView View { get; }

        public override bool CanBecomeKeyWindow => false;

        public override bool CanBecomeMainWindow => false;
    }

    /// <summary>What a panel shows: on black, the time left, the title and how to finish, faint; or the indicator's pill.</summary>
    sealed class CleanView : NSView
    {
        public enum Kind { Blackout, Indicator }

        public const double IndicatorWidth = 420;
        public const double IndicatorHeight = 64;
        const double ButtonWidth = 84;
        const double ButtonHeight = 28;

        readonly Kind kind;
        readonly Action finish;
        CleanFace face;
        bool pressing;

        public CleanView(CGRect frame, Kind kind, CleanFace face, Action finish) : base(frame)
        {
            this.kind = kind;
            this.face = face;
            this.finish = finish;
            this.AutoresizingMask = NSViewResizingMask.WidthSizable | NSViewResizingMask.HeightSizable;
        }

        /// <summary>Measured from the top-left, so the layout reads top to bottom.</summary>
        public override bool IsFlipped => true;

        /// <summary>The first click counts at once: the panel never becomes key to be clicked into.</summary>
        public override bool AcceptsFirstMouse(NSEvent? theEvent) => true;

        public void Show(CleanFace face)
        {
            this.face = face;
            this.NeedsDisplay = true;
        }

        CGRect ButtonFrame => new(this.Bounds.Width - ButtonWidth - 18, (this.Bounds.Height - ButtonHeight) / 2, ButtonWidth, ButtonHeight);

        public override void MouseDown(NSEvent theEvent)
            => this.pressing = this.kind == Kind.Indicator && this.ButtonFrame.Contains(this.ConvertPointFromView(theEvent.LocationInWindow, null));

        public override void MouseUp(NSEvent theEvent)
        {
            var inside = this.ButtonFrame.Contains(this.ConvertPointFromView(theEvent.LocationInWindow, null));
            if (this.pressing && inside)
                this.finish();
            this.pressing = false;
        }

        public override void DrawRect(CGRect dirtyRect)
        {
            using var context = NSGraphicsContext.CurrentContext?.CGContext;
            if (context == null)
                return;
            if (this.kind == Kind.Blackout)
                this.DrawBlackout(context);
            else
                this.DrawIndicator(context);
        }

        /// <summary>Black, and in the middle, dim enough not to matter: the title, the time left, how to finish, and the hold filling.</summary>
        void DrawBlackout(CGContext context)
        {
            context.SetFillColor(new CGColor(0, 0, 0, 1));
            context.FillRect(this.Bounds);
            var middle = this.Bounds.Height / 2;
            Text(this.face.Title, 15, NSFontWeight.Medium, 0.2, this.Bounds.Width / 2, middle - 62, centred: true);
            Text(this.face.Time, 54, NSFontWeight.Light, 0.24, this.Bounds.Width / 2, middle - 40, centred: true);
            Text(this.face.Hint, 14, NSFontWeight.Regular, 0.2, this.Bounds.Width / 2, middle + 30, centred: true);
            Bar(context, new CGRect(this.Bounds.Width / 2 - 110, middle + 58, 220, 4), this.face.Hold, 0.08, 0.5);
        }

        /// <summary>The notch-style pill: what's off and how long for, how to finish, the hold filling, and Finish.</summary>
        void DrawIndicator(CGContext context)
        {
            var bounds = this.Bounds;
            using (var pill = CGPath.FromRoundedRect(bounds, (nfloat)18, (nfloat)18))
            {
                context.SetFillColor(new CGColor(0, 0, 0, (nfloat)0.9));
                context.AddPath(pill);
                context.FillPath();
            }
            Text($"{this.face.Title} · {this.face.Time}", 13, NSFontWeight.Semibold, 1, 20, 14, centred: false);
            Text(this.face.Hint, 11, NSFontWeight.Regular, 0.6, 20, 34, centred: false);
            if (this.face.Hold > 0)
                Bar(context, new CGRect(20, bounds.Height - 9, bounds.Width - ButtonWidth - 58, 3), this.face.Hold, 0.15, 0.9);

            var button = this.ButtonFrame;
            using (var shape = CGPath.FromRoundedRect(button, (nfloat)(button.Height / 2), (nfloat)(button.Height / 2)))
            {
                context.SetFillColor(new CGColor((nfloat)0.04, (nfloat)0.52, 1, 1));
                context.AddPath(shape);
                context.FillPath();
            }
            Text(this.face.Finish, 12, NSFontWeight.Semibold, 1, button.GetMidX(), button.Y + 6, centred: true);
        }

        /// <summary>White text at an alpha, its top-left (or top-centre) at the point.</summary>
        static void Text(string text, double size, nfloat weight, double alpha, double x, double y, bool centred)
        {
            var attributes = new NSStringAttributes
            {
                Font = NSFont.SystemFontOfSize((nfloat)size, weight),
                ForegroundColor = NSColor.White.ColorWithAlphaComponent((nfloat)alpha)
            };
            using var label = new NSAttributedString(text, attributes);
            var width = (double)label.Size.Width;
            label.DrawAtPoint(new CGPoint(centred ? x - width / 2 : x, y));
        }

        /// <summary>A thin rounded track, and as much of it filled as the hold has got.</summary>
        static void Bar(CGContext context, CGRect track, double fill, double trackAlpha, double fillAlpha)
        {
            var radius = (nfloat)(track.Height / 2);
            using (var path = CGPath.FromRoundedRect(track, radius, radius))
            {
                context.SetFillColor(new CGColor(1, 1, 1, (nfloat)trackAlpha));
                context.AddPath(path);
                context.FillPath();
            }
            if (fill <= 0)
                return;
            var filled = new CGRect(track.X, track.Y, track.Width * Math.Clamp(fill, 0, 1), track.Height);
            using var done = CGPath.FromRoundedRect(filled, radius, radius);
            context.SetFillColor(new CGColor(1, 1, 1, (nfloat)fillAlpha));
            context.AddPath(done);
            context.FillPath();
        }
    }
}

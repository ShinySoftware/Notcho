using System.Runtime.InteropServices;
using AppKit;
using CoreGraphics;
using Foundation;
using Notcho.Services;

namespace Notcho.MacOS;

/// <summary>
/// Keeps other apps' windows out of the plate's band, as the taskbar keeps windows out of its own on Windows: macOS
/// has no reserved space for an app's bar, so with Accessibility each app's windows are watched (created, moved,
/// resized) and any that reach into the band are moved away from the plate's edge (up, for a plate at the bottom), and
/// made smaller if they don't fit in the room left. A window
/// being dragged is left alone until it's let go. Started only while Keep clear is in effect.
/// </summary>
/// <remarks>
/// Accessibility's coordinates are points from the top left of the primary display, y down: the plate's own.
/// Full-screen windows, minimized ones, sheets, panels and anything that isn't a standard window are never touched.
/// Nothing is put back when it stops, as a taskbar wouldn't.
/// </remarks>
sealed class MacWindowKeeper : IDisposable
{
    const string ApplicationServicesLib = "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices";
    const string CoreFoundationLib = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    /// <summary>A moved or resized window is looked at this long after its last change, so a drag or a live resize settles first.</summary>
    static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(350);
    /// <summary>
    /// How long an app is waited on for each question or move. Every call here is on the main thread, and an app that
    /// has hung would otherwise hold it for Accessibility's default of about six seconds a call.
    /// </summary>
    const float MessagingTimeout = 0.5f;

    const int kAXValueCGPointType = 1;
    const int kAXValueCGSizeType = 2;

    [DllImport(ApplicationServicesLib)]
    static extern IntPtr AXUIElementCreateApplication(int pid);

    [DllImport(ApplicationServicesLib)]
    static extern IntPtr AXUIElementCreateSystemWide();

    [DllImport(ApplicationServicesLib)]
    static extern int AXUIElementSetMessagingTimeout(IntPtr element, float seconds);

    [DllImport(ApplicationServicesLib)]
    static extern int AXUIElementCopyAttributeValue(IntPtr element, IntPtr attribute, out IntPtr value);

    [DllImport(ApplicationServicesLib)]
    static extern int AXUIElementSetAttributeValue(IntPtr element, IntPtr attribute, IntPtr value);

    [DllImport(ApplicationServicesLib)]
    static extern unsafe int AXObserverCreate(int pid, delegate* unmanaged<IntPtr, IntPtr, IntPtr, IntPtr, void> callback, out IntPtr observer);

    [DllImport(ApplicationServicesLib)]
    static extern int AXObserverAddNotification(IntPtr observer, IntPtr element, IntPtr notification, IntPtr refcon);

    [DllImport(ApplicationServicesLib)]
    static extern IntPtr AXObserverGetRunLoopSource(IntPtr observer);

    [DllImport(ApplicationServicesLib)]
    static extern IntPtr AXValueCreate(int type, IntPtr value);

    [DllImport(ApplicationServicesLib)]
    [return: MarshalAs(UnmanagedType.I1)]
    static extern bool AXValueGetValue(IntPtr value, int type, IntPtr result);

    [DllImport(CoreFoundationLib)]
    static extern IntPtr CFRunLoopGetMain();

    [DllImport(CoreFoundationLib)]
    static extern void CFRunLoopAddSource(IntPtr runLoop, IntPtr source, IntPtr mode);

    [DllImport(CoreFoundationLib)]
    static extern void CFRunLoopRemoveSource(IntPtr runLoop, IntPtr source, IntPtr mode);

    [DllImport(CoreFoundationLib)]
    static extern void CFRelease(IntPtr value);

    [DllImport(CoreFoundationLib)]
    static extern IntPtr CFRetain(IntPtr value);

    [DllImport(CoreFoundationLib)]
    static extern nint CFHash(IntPtr value);

    [DllImport(CoreFoundationLib)]
    static extern nint CFArrayGetCount(IntPtr array);

    [DllImport(CoreFoundationLib)]
    static extern IntPtr CFArrayGetValueAtIndex(IntPtr array, nint index);

    [DllImport(CoreFoundationLib)]
    static extern byte CFBooleanGetValue(IntPtr boolean);

    static readonly NSString Windows = new("AXWindows");
    static readonly NSString Position = new("AXPosition");
    static readonly NSString Size = new("AXSize");
    static readonly NSString Subrole = new("AXSubrole");
    static readonly NSString Minimized = new("AXMinimized");
    static readonly NSString FullScreen = new("AXFullScreen");
    static readonly NSString StandardWindow = new("AXStandardWindow");
    static readonly NSString WindowCreated = new("AXWindowCreated");
    static readonly NSString WindowMoved = new("AXWindowMoved");
    static readonly NSString WindowResized = new("AXWindowResized");
    static readonly NSString DefaultMode = new("kCFRunLoopDefaultMode");

    /// <summary>The keeper running now, for the unmanaged callback to find.</summary>
    static MacWindowKeeper? current;

    readonly Dictionary<int, (IntPtr App, IntPtr Observer)> watched = new();
    /// <summary>Windows waiting to be looked at once they settle, by their hash, retained until then.</summary>
    readonly Dictionary<nint, (IntPtr Window, int Token)> pending = new();
    readonly List<NSObject> workspaceObservers = [];
    PlateScreen? screen;
    Rect band;
    PlateEdge edge;
    int token;
    bool running;

    /// <summary>Keeps windows out of a band along an edge, starting now; called again with a new band or edge to move it.</summary>
    public void Keep(PlateScreen screen, Rect band, PlateEdge edge)
    {
        var moved = !this.running || this.band != band || this.edge != edge || this.screen?.Frame != screen.Frame;
        this.screen = screen;
        this.band = band;
        this.edge = edge;
        if (!this.running)
            this.Start();
        if (moved)
            this.SweepAll();
    }

    void Start()
    {
        this.running = true;
        current = this;
        // Set on the system-wide element, it's the timeout for every element this app asks about, windows included.
        var systemWide = AXUIElementCreateSystemWide();
        if (systemWide != IntPtr.Zero)
        {
            AXUIElementSetMessagingTimeout(systemWide, MessagingTimeout);
            CFRelease(systemWide);
        }
        foreach (var app in NSWorkspace.SharedWorkspace.RunningApplications.Where(IsWatchable))
            this.Watch(app.ProcessIdentifier);

        var center = NSWorkspace.SharedWorkspace.NotificationCenter;
        this.workspaceObservers.Add(center.AddObserver(NSWorkspace.DidLaunchApplicationNotification, n =>
        {
            if (n.UserInfo?["NSWorkspaceApplicationKey"] is NSRunningApplication app && IsWatchable(app))
                this.Watch(app.ProcessIdentifier);
        }));
        this.workspaceObservers.Add(center.AddObserver(NSWorkspace.DidTerminateApplicationNotification, n =>
        {
            if (n.UserInfo?["NSWorkspaceApplicationKey"] is NSRunningApplication app)
                this.Unwatch(app.ProcessIdentifier);
        }));
    }

    /// <summary>Stops watching. Windows stay where they were put.</summary>
    public void Stop()
    {
        if (!this.running)
            return;
        this.running = false;
        if (current == this)
            current = null;
        foreach (var observer in this.workspaceObservers)
            NSWorkspace.SharedWorkspace.NotificationCenter.RemoveObserver(observer);
        this.workspaceObservers.Clear();
        foreach (var pid in this.watched.Keys.ToList())
            this.Unwatch(pid);
        foreach (var (window, _) in this.pending.Values)
            CFRelease(window);
        this.pending.Clear();
    }

    public void Dispose() => this.Stop();

    /// <summary>Apps with windows of their own, other than Notcho.</summary>
    static bool IsWatchable(NSRunningApplication app)
        => app.ActivationPolicy == NSApplicationActivationPolicy.Regular && app.ProcessIdentifier != Environment.ProcessId;

    unsafe void Watch(int pid)
    {
        if (this.watched.ContainsKey(pid))
            return;
        var app = AXUIElementCreateApplication(pid);
        if (app == IntPtr.Zero)
            return;
        if (AXObserverCreate(pid, &OnNotification, out var observer) != 0 || observer == IntPtr.Zero)
        {
            CFRelease(app);
            return;
        }
        AXObserverAddNotification(observer, app, WindowCreated.Handle, IntPtr.Zero);
        AXObserverAddNotification(observer, app, WindowMoved.Handle, IntPtr.Zero);
        AXObserverAddNotification(observer, app, WindowResized.Handle, IntPtr.Zero);
        CFRunLoopAddSource(CFRunLoopGetMain(), AXObserverGetRunLoopSource(observer), DefaultMode.Handle);
        this.watched[pid] = (app, observer);
    }

    void Unwatch(int pid)
    {
        if (!this.watched.Remove(pid, out var entry))
            return;
        CFRunLoopRemoveSource(CFRunLoopGetMain(), AXObserverGetRunLoopSource(entry.Observer), DefaultMode.Handle);
        CFRelease(entry.Observer);
        CFRelease(entry.App);
    }

    [UnmanagedCallersOnly]
    static void OnNotification(IntPtr observer, IntPtr element, IntPtr notification, IntPtr refcon)
    {
        try
        {
            current?.Later(element);
        }
        catch
        {
            // Nothing from a callback may escape into the run loop.
        }
    }

    /// <summary>A window was made, moved or resized: looked at once it has settled.</summary>
    void Later(IntPtr window)
    {
        if (!this.running)
            return;
        var key = CFHash(window);
        var mine = ++this.token;
        if (this.pending.Remove(key, out var old))
            CFRelease(old.Window);
        this.pending[key] = (CFRetain(window), mine);
        NSTimer.CreateScheduledTimer(Settle, _ => this.Settled(key, mine));
    }

    void Settled(nint key, int token)
    {
        if (!this.pending.TryGetValue(key, out var entry) || entry.Token != token)
            return;
        // Still being dragged or resized: wait for the button to come up.
        if (NSEvent.CurrentPressedMouseButtons != 0)
        {
            NSTimer.CreateScheduledTimer(Settle, _ => this.Settled(key, token));
            return;
        }
        this.pending.Remove(key);
        if (this.running)
            this.Fit(entry.Window);
        CFRelease(entry.Window);
    }

    /// <summary>Every standard window of every watched app, as when the band is first kept or moves.</summary>
    void SweepAll()
    {
        var lists = this.watched.Values
            .Select(w => AXUIElementCopyAttributeValue(w.App, Windows.Handle, out var list) == 0 ? list : IntPtr.Zero)
            .Where(list => list != IntPtr.Zero)
            .ToList();
        foreach (var list in lists)
        {
            try
            {
                var count = CFArrayGetCount(list);
                for (nint i = 0; i < count; i++)
                    this.Fit(CFArrayGetValueAtIndex(list, i));
            }
            finally
            {
                CFRelease(list);
            }
        }
    }

    /// <summary>Moves (and if need be shrinks) one window out of the band.</summary>
    void Fit(IntPtr window)
    {
        if (this.screen is not { } screen || !IsStandard(window) || Flag(window, Minimized) || Flag(window, FullScreen))
            return;
        if (ReadPoint(window) is not { } at || ReadSize(window) is not { } size)
            return;
        if (PlateLayout.KeepClear(new Rect(at.X, at.Y, size.Width, size.Height), screen, this.band, this.edge) is not { } clear)
            return;

        if (Math.Abs(clear.Height - size.Height) >= 1 || Math.Abs(clear.Width - size.Width) >= 1)
            WriteSize(window, new CGSize(clear.Width, clear.Height));
        WritePoint(window, new CGPoint(clear.X, clear.Y));
        // A window that refuses to be smaller: as far from the band as it goes at its own size.
        if (ReadSize(window) is { } now && (now.Height > clear.Height + 1 || now.Width > clear.Width + 1))
        {
            var away = PlateLayout.Away(new Rect(clear.X, clear.Y, now.Width, now.Height), screen, this.band, this.edge);
            WritePoint(window, new CGPoint(away.X, away.Y));
        }
    }

    static bool IsStandard(IntPtr window)
    {
        if (AXUIElementCopyAttributeValue(window, Subrole.Handle, out var value) != 0 || value == IntPtr.Zero)
            return false;
        try
        {
            return ObjCRuntime.Runtime.GetNSObject<NSString>(value)?.ToString() == StandardWindow.ToString();
        }
        finally
        {
            CFRelease(value);
        }
    }

    static bool Flag(IntPtr window, NSString attribute)
    {
        if (AXUIElementCopyAttributeValue(window, attribute.Handle, out var value) != 0 || value == IntPtr.Zero)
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

    static unsafe CGPoint? ReadPoint(IntPtr window)
    {
        if (AXUIElementCopyAttributeValue(window, Position.Handle, out var value) != 0 || value == IntPtr.Zero)
            return null;
        try
        {
            CGPoint point;
            return AXValueGetValue(value, kAXValueCGPointType, (IntPtr)(&point)) ? point : null;
        }
        finally
        {
            CFRelease(value);
        }
    }

    static unsafe CGSize? ReadSize(IntPtr window)
    {
        if (AXUIElementCopyAttributeValue(window, Size.Handle, out var value) != 0 || value == IntPtr.Zero)
            return null;
        try
        {
            CGSize size;
            return AXValueGetValue(value, kAXValueCGSizeType, (IntPtr)(&size)) ? size : null;
        }
        finally
        {
            CFRelease(value);
        }
    }

    static unsafe void WritePoint(IntPtr window, CGPoint point)
    {
        var value = AXValueCreate(kAXValueCGPointType, (IntPtr)(&point));
        if (value == IntPtr.Zero)
            return;
        AXUIElementSetAttributeValue(window, Position.Handle, value);
        CFRelease(value);
    }

    static unsafe void WriteSize(IntPtr window, CGSize size)
    {
        var value = AXValueCreate(kAXValueCGSizeType, (IntPtr)(&size));
        if (value == IntPtr.Zero)
            return;
        AXUIElementSetAttributeValue(window, Size.Handle, value);
        CFRelease(value);
    }
}

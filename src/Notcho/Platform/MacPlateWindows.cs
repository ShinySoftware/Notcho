using System.Runtime.InteropServices;
using AppKit;
using CoreGraphics;
using Foundation;
using Shiny;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.MacOS;

/// <summary>
/// The plate's window on AppKit: borderless (so it never takes the keyboard from the app in front), clear round the
/// plate, on every Space but not over full-screen apps, left out of Mission Control's shuffling and the window cycle.
/// Above app windows and below the Dock, or one level above the desktop's icons behind apps. The Dock is read from
/// each screen's visible frame and the Dock's own settings; windows are kept clear with Accessibility
/// (<see cref="MacWindowKeeper"/>).
/// </summary>
[Singleton]
sealed class MacPlateWindows : IPlateWindows, IDisposable
{
    const string CoreGraphicsLib = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    /// <summary>kCGDesktopIconWindowLevelKey: the level Finder draws the desktop's icons at.</summary>
    const int DesktopIconWindowLevelKey = 18;
    /// <summary>kCGDockWindowLevelKey: the Dock's level. The plate goes just under it, above every app's windows.</summary>
    const int DockWindowLevelKey = 7;
    /// <summary>The Dock's settings are read at most this often.</summary>
    static readonly TimeSpan DockReadEvery = TimeSpan.FromSeconds(3);

    [DllImport(CoreGraphicsLib)]
    static extern int CGWindowLevelForKey(int key);

    [DllImport(CoreGraphicsLib)]
    static extern uint CGDisplayVendorNumber(uint display);

    [DllImport(CoreGraphicsLib)]
    static extern uint CGDisplayModelNumber(uint display);

    [DllImport(CoreGraphicsLib)]
    static extern uint CGDisplaySerialNumber(uint display);

    readonly IRemoteInput input;
    readonly MacWindowKeeper keeper = new();
    readonly NSObject accessibilityObserver;
    (bool HidesAtBottom, DateTimeOffset At) dock = (false, DateTimeOffset.MinValue);
    bool trusted;

    public MacPlateWindows(IRemoteInput input)
    {
        this.input = input;
        this.trusted = input.IsTrusted;
        // Accessibility allowed or taken away in System Settings while Notcho runs: say so, once the system has caught up.
        this.accessibilityObserver = NSDistributedNotificationCenter.DefaultCenter.AddObserver(new NSString("com.apple.accessibility.api"), _ =>
            NSTimer.CreateScheduledTimer(TimeSpan.FromMilliseconds(500), _ => this.CheckTrust()));
    }

    public event EventHandler? CanReserveChanged;

    public bool CanReserve => this.input.IsTrusted;

    public void AskToReserve()
    {
        this.input.RequestTrust();
        // The notification doesn't always come for an app allowed for the first time: look again for a while.
        foreach (var seconds in new[] { 2, 5, 10, 20, 40 })
            NSTimer.CreateScheduledTimer(TimeSpan.FromSeconds(seconds), _ => this.CheckTrust());
    }

    void CheckTrust()
    {
        var now = this.input.IsTrusted;
        if (now == this.trusted)
            return;
        this.trusted = now;
        if (!now)
            this.keeper.Stop();
        this.CanReserveChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Configure(Window window)
    {
        if (window.Handler?.PlatformView is not NSWindow native)
            return;

        native.StyleMask = NSWindowStyle.Borderless;
        native.IsOpaque = false;
        native.BackgroundColor = NSColor.Clear;
        native.HasShadow = true;
        native.Appearance = NSAppearance.GetAppearance(NSAppearance.NameDarkAqua);
        native.CollectionBehavior = NSWindowCollectionBehavior.CanJoinAllSpaces | NSWindowCollectionBehavior.Stationary | NSWindowCollectionBehavior.IgnoresCycle;
        native.MovableByWindowBackground = false;
        native.ReleasedWhenClosed = false;
        native.HidesOnDeactivate = false;

        if (native.ContentView is { } content)
        {
            content.WantsLayer = true;
            if (content.Layer != null)
                content.Layer.BackgroundColor = NSColor.Clear.CGColor;
        }
        native.OrderFrontRegardless();
    }

    public void SetMode(Window window, PlateWindowMode mode)
    {
        if (window.Handler?.PlatformView is not NSWindow native)
            return;
        native.Level = mode == PlateWindowMode.Behind
            ? (NSWindowLevel)(CGWindowLevelForKey(DesktopIconWindowLevelKey) + 1)
            : (NSWindowLevel)(CGWindowLevelForKey(DockWindowLevelKey) - 1);
        if (native.AlphaValue > 0)
            native.OrderFrontRegardless();
    }

    public PlateScreen GetScreen(string? displayId)
    {
        var screens = NSScreen.Screens;
        var primary = screens.FirstOrDefault();
        var screen = (String.IsNullOrEmpty(displayId) ? null : screens.FirstOrDefault(s => Matches(s, displayId))) ?? primary;
        if (screen == null || primary == null)
            return new PlateScreen(null, new Rect(0, 0, 1440, 900), new Rect(0, 25, 1440, 875), false);

        var height = primary.Frame.Height;
        Rect Flip(CGRect r) => new(r.X, height - (r.Y + r.Height), r.Width, r.Height);
        var frame = Flip(screen.Frame);
        var visible = Flip(screen.VisibleFrame);
        // The Dock hides at the bottom of whichever display it's on: with the visible frame reaching (almost) the
        // bottom edge, there's no Dock shown along it.
        var hidesAtBottom = this.DockHidesAtBottom() && frame.Bottom - visible.Bottom < 8;
        return new PlateScreen(screen == primary ? null : IdOf(screen), frame, visible, hidesAtBottom);
    }

    /// <summary>The Dock is at the bottom and hides itself, from its own settings.</summary>
    bool DockHidesAtBottom()
    {
        var now = DateTimeOffset.UtcNow;
        if (now - this.dock.At < DockReadEvery)
            return this.dock.HidesAtBottom;
        using var defaults = new NSUserDefaults("com.apple.dock", NSUserDefaultsType.SuiteName);
        var orientation = defaults.StringForKey("orientation");
        var hides = defaults.BoolForKey("autohide") && (orientation == null || orientation == "bottom");
        this.dock = (hides, now);
        return hides;
    }

    /// <summary>
    /// The notch's id for a screen: its vendor, model and serial number. The notch library's exact spelling isn't
    /// promised, so a match is any id holding the same three numbers.
    /// </summary>
    static string IdOf(NSScreen screen)
    {
        var display = DisplayOf(screen);
        return $"{CGDisplayVendorNumber(display)}-{CGDisplayModelNumber(display)}-{CGDisplaySerialNumber(display)}";
    }

    static bool Matches(NSScreen screen, string id)
    {
        var display = DisplayOf(screen);
        var numbers = new[] { CGDisplayVendorNumber(display), CGDisplayModelNumber(display), CGDisplaySerialNumber(display) }.Select(n => n.ToString()).ToList();
        var parts = id.Split(['-', ':', '|', ' ', '_', ','], StringSplitOptions.RemoveEmptyEntries).ToList();
        return id == IdOf(screen) || (parts.Count >= 3 && numbers.All(parts.Contains));
    }

    static uint DisplayOf(NSScreen screen)
        => screen.DeviceDescription["NSScreenNumber"] is NSNumber number ? number.UInt32Value : 0;

    static double PrimaryHeight => NSScreen.Screens.FirstOrDefault()?.Frame.Height ?? 0;

    public Rect? GetFrame(Window window)
    {
        if (window.Handler?.PlatformView is not NSWindow native)
            return null;
        var frame = native.Frame;
        return new Rect(frame.X, PrimaryHeight - (frame.Y + frame.Height), frame.Width, frame.Height);
    }

    public void SetFrame(Window window, Rect frame)
    {
        if (window.Handler?.PlatformView is not NSWindow native)
            return;
        // MAUI's own size is set too, or it puts the window back to that on its next layout.
        window.Width = frame.Width;
        window.Height = frame.Height;
        var target = new CGRect(frame.X, PrimaryHeight - (frame.Y + frame.Height), frame.Width, frame.Height);
        if (native.Frame != target)
            native.SetFrame(target, true);
    }

    public void SetVisible(Window window, bool visible)
    {
        if (window.Handler?.PlatformView is not NSWindow native)
            return;
        native.IgnoresMouseEvents = !visible;
        if (visible)
            native.OrderFrontRegardless();
        NSAnimationContext.RunAnimation(context =>
        {
            context.Duration = 0.18;
            ((NSWindow)native.Animator).AlphaValue = visible ? 1 : 0;
        });
    }

    public void AttachDrag(Window window, View handle)
    {
        Attach(handle);
        handle.HandlerChanged += (_, _) => Attach(handle);
    }

    /// <summary>Lays a clear view over the grip that drags the window when pressed.</summary>
    static void Attach(View handle)
    {
        if (handle.Handler?.PlatformView is not NSView view || view.Subviews.OfType<DragView>().Any())
            return;
        view.AddSubview(new DragView(view.Bounds) { AutoresizingMask = NSViewResizingMask.WidthSizable | NSViewResizingMask.HeightSizable });
    }

    public void Reserve(Window window, PlateScreen screen, Rect band)
    {
        if (this.input.IsTrusted)
            this.keeper.Keep(screen, band);
    }

    public void Release(Window window) => this.keeper.Stop();

    public Point PointerPosition
    {
        get
        {
            var at = NSEvent.CurrentMouseLocation;
            return new Point(at.X, PrimaryHeight - at.Y);
        }
    }

    /// <summary>
    /// A window covers the whole display: a game or a video made full screen without a Space of its own. (One with a
    /// Space of its own never shows the plate: it isn't a full-screen auxiliary window.)
    /// </summary>
    public bool IsFullScreen(PlateScreen screen)
    {
        // kCGWindowListOptionOnScreenOnly | kCGWindowListExcludeDesktopElements
        var handle = CGWindowListCopyWindowInfo(1 | 16, 0);
        if (handle == IntPtr.Zero)
            return false;
        using var windows = ObjCRuntime.Runtime.GetNSObject<NSArray>(handle, true);
        if (windows == null)
            return false;
        var frame = screen.Frame;
        var me = Environment.ProcessId;
        return Enumerable.Range(0, (int)windows.Count)
            .Select(i => windows.GetItem<NSDictionary>((nuint)i))
            .Any(info =>
                info["kCGWindowLayer"] is NSNumber { Int32Value: 0 }
                && info["kCGWindowOwnerPID"] is NSNumber pid && pid.Int32Value != me
                && info["kCGWindowBounds"] is NSDictionary bounds
                && CGRect.TryParse(bounds, out var rect)
                && Math.Abs(rect.X - frame.X) < 1 && Math.Abs(rect.Y - frame.Y) < 1
                && Math.Abs(rect.Width - frame.Width) < 1 && Math.Abs(rect.Height - frame.Height) < 1);
    }

    [DllImport(CoreGraphicsLib)]
    static extern IntPtr CGWindowListCopyWindowInfo(uint option, uint relativeToWindow);

    public void Dispose()
    {
        NSDistributedNotificationCenter.DefaultCenter.RemoveObserver(this.accessibilityObserver);
        this.keeper.Dispose();
    }

    /// <summary>Starts a window drag on a press, as a title bar would.</summary>
    sealed class DragView : NSView
    {
        public DragView(CGRect frame) : base(frame)
        {
        }

        public override bool AcceptsFirstMouse(NSEvent? theEvent) => true;

        public override bool MouseDownCanMoveWindow => true;

        public override void MouseDown(NSEvent theEvent) => this.Window?.PerformWindowDrag(theEvent);
    }
}

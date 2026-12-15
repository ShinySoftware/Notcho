using System.Runtime.InteropServices;
using AppKit;
using CoreGraphics;
using Foundation;
using Shiny;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// Desktop widgets on AppKit: a window with its title bar gone (still titled underneath, so its contents can
/// take the keyboard), clear around the card, one level above the desktop's icons so every app window
/// covers it, on every Space and left out of Mission Control's shuffling. The header is dragged by.
/// </summary>
[Singleton]
sealed class MacDesktopWidgetWindows : IDesktopWidgetWindows
{
    const string CoreGraphicsLib = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    /// <summary>kCGDesktopIconWindowLevelKey: the level Finder draws the desktop's icons at.</summary>
    const int DesktopIconWindowLevelKey = 18;

    [DllImport(CoreGraphicsLib)]
    static extern int CGWindowLevelForKey(int key);

    public void Configure(Window window, View dragHandle)
    {
        if (window.Handler?.PlatformView is not NSWindow native)
            return;

        native.StyleMask = NSWindowStyle.Titled | NSWindowStyle.FullSizeContentView;
        native.TitlebarAppearsTransparent = true;
        native.TitleVisibility = NSWindowTitleVisibility.Hidden;
        foreach (var kind in new[] { NSWindowButton.CloseButton, NSWindowButton.MiniaturizeButton, NSWindowButton.ZoomButton })
        {
            var button = native.StandardWindowButton(kind);
            if (button != null)
                button.Hidden = true;
        }

        native.IsOpaque = false;
        native.BackgroundColor = NSColor.Clear;
        native.HasShadow = true;
        native.Appearance = NSAppearance.GetAppearance(NSAppearance.NameDarkAqua);
        native.Level = (NSWindowLevel)(CGWindowLevelForKey(DesktopIconWindowLevelKey) + 1);
        native.CollectionBehavior = NSWindowCollectionBehavior.CanJoinAllSpaces | NSWindowCollectionBehavior.Stationary | NSWindowCollectionBehavior.IgnoresCycle;
        native.MovableByWindowBackground = false;
        native.ReleaseWhenClosed(false);

        if (native.ContentView is { } content)
        {
            content.WantsLayer = true;
            if (content.Layer != null)
                content.Layer.BackgroundColor = NSColor.Clear.CGColor;
        }

        AttachDrag(dragHandle);
        dragHandle.HandlerChanged += (_, _) => AttachDrag(dragHandle);
    }

    /// <summary>Lays a clear view over the header that drags the window when pressed.</summary>
    static void AttachDrag(View handle)
    {
        if (handle.Handler?.PlatformView is not NSView view || view.Subviews.OfType<DragView>().Any())
            return;
        var drag = new DragView(view.Bounds) { AutoresizingMask = NSViewResizingMask.WidthSizable | NSViewResizingMask.HeightSizable };
        view.AddSubview(drag);
    }

    public Point? GetPosition(Window window)
    {
        if (window.Handler?.PlatformView is not NSWindow native)
            return null;
        var frame = native.Frame;
        return new Point(frame.X, PrimaryHeight - (frame.Y + frame.Height));
    }

    public void SetPosition(Window window, Point topLeft)
    {
        if (window.Handler?.PlatformView is NSWindow native)
            native.SetFrameTopLeftPoint(new CGPoint(topLeft.X, PrimaryHeight - topLeft.Y));
    }

    public void SetSize(Window window, Size size)
    {
        if (window.Handler?.PlatformView is not NSWindow native)
            return;
        // Grows and shrinks downwards: the top left stays where it was put. MAUI's own size is set too, or
        // it puts the window back to that on its next layout.
        var frame = native.Frame;
        var top = frame.Y + frame.Height;
        window.Width = size.Width;
        window.Height = size.Height;
        native.SetFrame(new CGRect(frame.X, top - size.Height, size.Width, size.Height), true);
    }

    /// <summary>The title bar's height: the window's frame less the part content is laid out in.</summary>
    public double TopInset(Window window)
        => window.Handler?.PlatformView is NSWindow native ? Math.Max(0, native.Frame.Height - native.ContentLayoutRect.Height) : 0;

    /// <summary>The resign-key watch of each widget presented from the plate, until it fires or the widget is presented again.</summary>
    readonly Dictionary<IntPtr, NSObject> resignWatches = new();

    public void Present(Window window, Action? lostFocus)
    {
        if (window.Handler?.PlatformView is not NSWindow native)
            return;
        var handle = native.Handle.Handle;
        if (this.resignWatches.Remove(handle, out var old))
            old.Dispose();
        if (lostFocus != null)
        {
            NSObject? watch = null;
            watch = NSWindow.Notifications.ObserveDidResignKey(native, (_, _) =>
            {
                if (watch != null && this.resignWatches.Remove(handle, out var mine))
                    mine.Dispose();
                lostFocus();
            });
            this.resignWatches[handle] = watch;
        }
        // Above app windows while it's open from the plate: one level above the desktop would put it behind them.
        native.Level = lostFocus != null ? NSWindowLevel.Floating : (NSWindowLevel)(CGWindowLevelForKey(DesktopIconWindowLevelKey) + 1);
        NSApplication.SharedApplication.Activate();
        native.MakeKeyAndOrderFront(null);
    }

    public void Rest(Window window)
    {
        if (window.Handler?.PlatformView is not NSWindow native)
            return;
        if (this.resignWatches.Remove(native.Handle.Handle, out var watch))
            watch.Dispose();
        native.Level = (NSWindowLevel)(CGWindowLevelForKey(DesktopIconWindowLevelKey) + 1);
    }

    public void Float(Window window)
    {
        if (window.Handler?.PlatformView is NSWindow native)
            native.Level = NSWindowLevel.Floating;
    }

    public Rect WorkArea
    {
        get
        {
            var primary = NSScreen.Screens.FirstOrDefault();
            if (primary == null)
                return new Rect(0, 0, 1440, 900);
            var visible = primary.VisibleFrame;
            return new Rect(visible.X, primary.Frame.Height - (visible.Y + visible.Height), visible.Width, visible.Height);
        }
    }

    /// <summary>The height of the primary display: AppKit counts up from its bottom edge, the widgets down from its top.</summary>
    static double PrimaryHeight => NSScreen.Screens.FirstOrDefault()?.Frame.Height ?? 0;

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

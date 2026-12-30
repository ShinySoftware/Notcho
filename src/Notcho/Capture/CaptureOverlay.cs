using System.Runtime.InteropServices;
using AppKit;
using CoreGraphics;
using Foundation;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.MacOS;

/// <summary>
/// Picking what to capture, on screen: a see-through window over each display, above everything. For an area the
/// screen dims and a rectangle is dragged out, its size beside it; for a window, the one under the pointer lights up
/// and a click takes it. Esc calls either off.
/// </summary>
/// <remarks>
/// <para>
/// With the screen frozen (<see cref="MacFrozenScreen"/>), each display's picture is the overlay's backdrop, a layer
/// under the dimming, so the area is picked on the screen as it was when the screenshot started; the windows are then
/// opaque, and above a slide show (<c>ScreenSaver + 1</c>) as everything that must be seen over one is.
/// </para>
/// <para>
/// The windows are read once, front to back, from the window server when picking starts (their owners, layers and
/// frames need no permission; their titles do, which picking only runs with). Only ordinary windows (layer 0) of other
/// apps count, so the menu bar, the Dock and Notcho itself can't be picked.
/// </para>
/// </remarks>
static class CaptureOverlay
{
    // The hints drawn on the overlay. A static class can't own a table, so they're in the capture's.
    static readonly MacScreenCaptureLocalized L = new(Strings.For<MacScreenCapture>());

    /// <summary>An area dragged out on a display, in points from its top-left corner.</summary>
    public readonly record struct AreaPick(NSScreen Screen, CaptureRect Rect);

    /// <summary>A window clicked: the window server's number for it, which ScreenCaptureKit knows it by.</summary>
    public readonly record struct WindowPick(uint Id, string Name);

    /// <param name="frozen">The screen held still to pick on; null to pick on the live screen.</param>
    public static Task<AreaPick?> PickAreaAsync(MacFrozenScreen? frozen, CancellationToken cancellationToken)
        => new Session(window: false, frozen: frozen).RunAsync<AreaPick?>(s => s.Area, cancellationToken);

    public static Task<WindowPick?> PickWindowAsync(CancellationToken cancellationToken)
        => new Session(window: true).RunAsync<WindowPick?>(s => s.Window, cancellationToken);

    /// <summary>The front-most ordinary window of another app, by the window server's number and its app's name and title; null when there's none.</summary>
    public static (uint Id, string Name)? FrontWindow() => WindowInfo.OnScreen().Select(w => ((uint Id, string Name)?)(w.Id, w.Name)).FirstOrDefault();

    /// <summary>
    /// Holds a pick on screen: everything else dimmed, it lit, until it's clicked to take it, clicked outside to
    /// pick again, or Esc (or a right click) calls it off.
    /// </summary>
    /// <param name="frame">The pick, from the primary display's top-left, in points.</param>
    /// <param name="frozen">The screen held still it was picked on, shown behind it; null for the live screen.</param>
    public static Task<CaptureConfirm> ConfirmAsync(CGRect frame, MacFrozenScreen? frozen, CancellationToken cancellationToken)
        => new Session(window: false, confirm: frame, frozen: frozen).RunAsync(s => s.Confirmation, cancellationToken);

    /// <summary>
    /// Where a target is on screen, from the primary display's top-left (the window server's way), in points; null
    /// for a window that's gone.
    /// </summary>
    public static CGRect? GlobalFrame(CaptureTarget target)
    {
        var primary = Session.PrimaryHeight;
        var screen = NSScreen.Screens.FirstOrDefault(s => MacScreenCapture.DisplayId(s).ToString() == target.DisplayId) ?? NSScreen.Screens.FirstOrDefault();
        var whole = screen == null ? CGRect.Empty : new CGRect(screen.Frame.X, primary - screen.Frame.Bottom, screen.Frame.Width, screen.Frame.Height);
        switch (target.Scope)
        {
            case CaptureScope.Area when target.Area is { } area:
                return new CGRect(whole.X + area.X, whole.Y + area.Y, area.Width, area.Height);
            case CaptureScope.Window:
                var window = WindowInfo.OnScreen().FirstOrDefault(w => w.Id.ToString() == target.WindowId);
                return window?.Bounds;
            default:
                return screen == null ? null : whole;
        }
    }

    /// <summary>A rectangle from the primary display's top-left, in one display's own flipped coordinates.</summary>
    public static CGRect ToLocal(CGRect global, NSScreen screen)
    {
        var top = Session.PrimaryHeight - screen.Frame.Bottom;
        return new CGRect(global.X - screen.Frame.X, global.Y - top, global.Width, global.Height);
    }

    /// <summary>One picking: the overlays on every display, and what's been picked so far.</summary>
    sealed class Session
    {
        readonly List<OverlayWindow> overlays = [];
        readonly List<WindowInfo> windows;
        /// <summary>
        /// Completed on the main thread, its continuation running there too: the overlays are closed by the code after
        /// the await, which AppKit only allows on the main thread.
        /// </summary>
        readonly TaskCompletionSource<bool> done = new();

        public Session(bool window, CGRect? confirm = null, MacFrozenScreen? frozen = null)
        {
            this.PicksWindows = window;
            this.ConfirmFrame = confirm;
            this.Frozen = frozen;
            this.windows = window ? WindowInfo.OnScreen() : [];
        }

        /// <summary>The screen held still, drawn behind the dimming; null to see the live screen through it.</summary>
        public MacFrozenScreen? Frozen { get; }

        /// <summary>A pick held on screen to be clicked, from the primary display's top-left; null while picking.</summary>
        public CGRect? ConfirmFrame { get; }

        /// <summary>What was done with the held pick; Esc leaves it at Cancel.</summary>
        public CaptureConfirm Confirmation { get; private set; } = CaptureConfirm.Cancel;

        /// <summary>A click while a pick is held: on it takes it, anywhere else picks again.</summary>
        public void Confirm(CGPoint pointer)
        {
            if (this.ConfirmFrame is not { } frame)
                return;
            var at = new CGPoint(pointer.X, PrimaryHeight - pointer.Y);
            this.Confirmation = frame.Contains(at) ? CaptureConfirm.Take : CaptureConfirm.Again;
            this.Finish();
        }

        public bool PicksWindows { get; }

        /// <summary>The window under the pointer, while picking windows.</summary>
        public WindowInfo? Hovered { get; private set; }

        public AreaPick? Area { get; private set; }

        public WindowPick? Window { get; private set; }

        /// <summary>The height AppKit's screen coordinates (from the bottom-left) are flipped in: the primary display's.</summary>
        public static double PrimaryHeight => NSScreen.Screens.FirstOrDefault()?.Frame.Height ?? 0;

        public async Task<T> RunAsync<T>(Func<Session, T> result, CancellationToken cancellationToken)
        {
            var app = NSApplication.SharedApplication;
            foreach (var screen in NSScreen.Screens)
            {
                var overlay = new OverlayWindow(this, screen);
                this.overlays.Add(overlay);
                overlay.OrderFrontRegardless();
            }

            // Esc only reaches a key window of the active app: the overlay under the pointer takes the keyboard.
            app.Activate();
            var pointer = NSEvent.CurrentMouseLocation;
            var keyed = this.overlays.FirstOrDefault(o => o.Frame.Contains(pointer)) ?? this.overlays.FirstOrDefault();
            keyed?.MakeKeyAndOrderFront(null);
            this.Hover(pointer);

            using var registration = cancellationToken.Register(this.Finish);
            await this.done.Task;
            foreach (var overlay in this.overlays)
            {
                overlay.OrderOut(null);
                overlay.Close();
            }
            this.overlays.Clear();
            NSCursor.ArrowCursor.Set();
            // Back to whichever app was in front, as the window server saw it before the overlay.
            app.Deactivate();
            cancellationToken.ThrowIfCancellationRequested();
            return result(this);
        }

        /// <summary>The pointer moved, in AppKit's screen coordinates: the window under it lights up.</summary>
        public void Hover(CGPoint pointer)
        {
            if (!this.PicksWindows)
                return;
            var at = new CGPoint(pointer.X, PrimaryHeight - pointer.Y);
            var hovered = this.windows.FirstOrDefault(w => w.Bounds.Contains(at));
            if (hovered == this.Hovered)
                return;
            this.Hovered = hovered;
            this.Redraw();
        }

        public void Redraw()
        {
            foreach (var overlay in this.overlays)
                overlay.View.NeedsDisplay = true;
        }

        public void PickArea(NSScreen screen, CaptureRect rect)
        {
            this.Area = new AreaPick(screen, rect);
            this.Finish();
        }

        public void PickHovered()
        {
            if (this.Hovered is not { } window)
                return;
            this.Window = new WindowPick(window.Id, window.Name);
            this.Finish();
        }

        /// <summary>Ends the picking on the main thread's next turn, after the event that ended it.</summary>
        public void Finish() => NSApplication.SharedApplication.BeginInvokeOnMainThread(() => this.done.TrySetResult(true));
    }

    /// <summary>
    /// A borderless window covering one display, that takes the keyboard for Esc: see-through over the live screen, or
    /// opaque with the display's frozen picture behind the dimming.
    /// </summary>
    sealed class OverlayWindow : NSWindow
    {
        public OverlayWindow(Session session, NSScreen screen)
            : base(screen.Frame, NSWindowStyle.Borderless, NSBackingStore.Buffered, false)
        {
            var bounds = new CGRect(CGPoint.Empty, screen.Frame.Size);
            var picture = session.Frozen?.Picture(MacScreenCapture.DisplayId(screen));
            this.IsOpaque = picture != null;
            this.BackgroundColor = picture != null ? NSColor.Black : NSColor.Clear;
            this.HasShadow = false;
            // Over a slide show's audience window, which is at ScreenSaver.
            this.Level = NSWindowLevel.ScreenSaver + 1;
            this.IgnoresMouseEvents = false;
            this.AcceptsMouseMovedEvents = true;
            this.ReleaseWhenClosed(false);
            this.CollectionBehavior = NSWindowCollectionBehavior.CanJoinAllSpaces | NSWindowCollectionBehavior.FullScreenAuxiliary | NSWindowCollectionBehavior.Stationary;
            this.View = new OverlayView(session, screen, bounds);
            if (picture == null)
            {
                this.ContentView = this.View;
            }
            else
            {
                // The picture as a layer's contents, drawn once by the window server however often the dimming over it is.
                var backdrop = new NSView(bounds) { WantsLayer = true };
                backdrop.Layer!.Contents = picture;
                backdrop.Layer.ContentsGravity = CoreAnimation.CALayer.GravityResize;
                this.View.WantsLayer = true;
                this.View.AutoresizingMask = NSViewResizingMask.WidthSizable | NSViewResizingMask.HeightSizable;
                backdrop.AddSubview(this.View);
                this.ContentView = backdrop;
            }
            this.MakeFirstResponder(this.View);
        }

        /// <summary>The view that draws the dimming and the pick, and takes the pointer and the keyboard.</summary>
        public OverlayView View { get; }

        public override bool CanBecomeKeyWindow => true;

        public override bool CanBecomeMainWindow => true;
    }

    /// <summary>Draws the dimming, the rectangle or the lit window, and turns the pointer into a pick.</summary>
    sealed class OverlayView : NSView
    {
        const ushort EscapeKey = 53;

        readonly Session session;
        readonly NSScreen screen;
        CGPoint? anchor;
        CaptureRect? dragged;
        CGPoint pointer;

        public OverlayView(Session session, NSScreen screen, CGRect frame) : base(frame)
        {
            this.session = session;
            this.screen = screen;
            this.AddTrackingArea(new NSTrackingArea(frame, NSTrackingAreaOptions.MouseMoved | NSTrackingAreaOptions.ActiveAlways | NSTrackingAreaOptions.InVisibleRect | NSTrackingAreaOptions.CursorUpdate, this, null));
        }

        /// <summary>Measured from the top-left, as the capture's area is.</summary>
        public override bool IsFlipped => true;

        public override bool AcceptsFirstResponder() => true;

        /// <summary>A click on a display whose overlay isn't the key window counts at once.</summary>
        public override bool AcceptsFirstMouse(NSEvent? theEvent) => true;

        public override void ResetCursorRects() => this.AddCursorRect(this.Bounds, this.session.PicksWindows ? NSCursor.PointingHandCursor : NSCursor.CrosshairCursor);

        public override void CursorUpdate(NSEvent theEvent) => (this.session.PicksWindows ? NSCursor.PointingHandCursor : NSCursor.CrosshairCursor).Set();

        public override void KeyDown(NSEvent theEvent)
        {
            if (theEvent.KeyCode == EscapeKey)
                this.session.Finish();
        }

        /// <summary>A right click calls it off too, as with macOS's own.</summary>
        public override void RightMouseDown(NSEvent theEvent) => this.session.Finish();

        public override void MouseMoved(NSEvent theEvent)
        {
            this.pointer = this.Local(theEvent);
            this.session.Hover(NSEvent.CurrentMouseLocation);
            if (!this.session.PicksWindows)
                this.NeedsDisplay = true;
        }

        public override void MouseDown(NSEvent theEvent)
        {
            if (this.session.ConfirmFrame != null)
            {
                this.session.Confirm(NSEvent.CurrentMouseLocation);
                return;
            }
            if (this.session.PicksWindows)
            {
                this.session.Hover(NSEvent.CurrentMouseLocation);
                this.session.PickHovered();
                return;
            }
            this.anchor = this.Local(theEvent);
            this.dragged = null;
        }

        public override void MouseDragged(NSEvent theEvent)
        {
            if (this.anchor is not { } from)
                return;
            this.pointer = this.Local(theEvent);
            var rect = CaptureGeometry.FromDrag(from.X, from.Y, this.pointer.X, this.pointer.Y);
            this.dragged = CaptureGeometry.Clamp(rect, new CaptureRect(0, 0, this.Bounds.Width, this.Bounds.Height));
            this.NeedsDisplay = true;
        }

        public override void MouseUp(NSEvent theEvent)
        {
            var picked = this.dragged;
            this.anchor = null;
            this.dragged = null;
            this.NeedsDisplay = true;
            // A click without a drag picks nothing; picking goes on.
            if (picked is { } rect && CaptureGeometry.IsArea(rect))
                this.session.PickArea(this.screen, rect);
        }

        CGPoint Local(NSEvent e) => this.ConvertPointFromView(e.LocationInWindow, null);

        public override void DrawRect(CGRect dirtyRect)
        {
            using var context = NSGraphicsContext.CurrentContext?.CGContext;
            if (context == null)
                return;

            if (this.session.ConfirmFrame is { } held)
                this.DrawHeld(context, held);
            else if (this.session.PicksWindows)
                this.DrawWindow(context);
            else
                this.DrawArea(context);
        }

        /// <summary>A pick waiting for its click: lit through the dimming, with what to do beside it.</summary>
        void DrawHeld(CGContext context, CGRect held)
        {
            context.SetFillColor(Rgba(0, 0, 0, 0.35));
            context.FillRect(this.Bounds);
            var frame = ToLocal(held, this.screen);
            if (!frame.IntersectsWith(this.Bounds))
                return;
            context.ClearRect(frame);
            context.SetFillColor(Rgba(0.04, 0.52, 1, 0.08));
            context.FillRect(frame);
            context.SetStrokeColor(Rgba(0.04, 0.52, 1, 0.95));
            context.SetLineWidth(3);
            context.StrokeRect(frame.Inset(1.5f, 1.5f));
            var size = $"{Math.Round(held.Width):0} × {Math.Round(held.Height):0}";
            Pill(context, L.ConfirmHintFormat(size), new CGPoint(frame.X + 10, frame.Y + 10), this.Bounds);
        }

        void DrawArea(CGContext context)
        {
            context.SetFillColor(Rgba(0, 0, 0, 0.28));
            context.FillRect(this.Bounds);
            if (this.dragged is not { } rect)
            {
                // Before the drag, the size readout follows the pointer as a hint of what to do.
                Pill(context, L.DragHint, new CGPoint(this.pointer.X + 14, this.pointer.Y + 18), this.Bounds);
                return;
            }

            var cut = new CGRect(rect.X, rect.Y, rect.Width, rect.Height);
            context.ClearRect(cut);
            context.SetFillColor(Rgba(1, 1, 1, 0.02));
            context.FillRect(cut);
            context.SetStrokeColor(Rgba(1, 1, 1, 0.9));
            context.SetLineWidth(1);
            context.StrokeRect(cut.Inset(0.5f, 0.5f));
            Pill(context, CaptureGeometry.SizeLabel(rect), new CGPoint(rect.Right + 8, rect.Bottom + 8), this.Bounds);
        }

        void DrawWindow(CGContext context)
        {
            if (this.session.Hovered is not { } window)
            {
                Pill(context, L.WindowHint, new CGPoint(this.pointer.X + 14, this.pointer.Y + 18), this.Bounds);
                return;
            }

            // The window's frame, from the window server's coordinates (the primary display's top-left) to this display's.
            var mine = this.screen.Frame;
            var top = Session.PrimaryHeight - mine.Bottom;
            var frame = new CGRect(window.Bounds.X - mine.X, window.Bounds.Y - top, window.Bounds.Width, window.Bounds.Height);
            if (!frame.IntersectsWith(this.Bounds))
                return;

            context.SetFillColor(Rgba(0.04, 0.52, 1, 0.28));
            context.FillRect(frame);
            context.SetStrokeColor(Rgba(0.04, 0.52, 1, 0.9));
            context.SetLineWidth(2);
            context.StrokeRect(frame.Inset(1, 1));
            var label = $"{window.Name} · {Math.Round(window.Bounds.Width):0} × {Math.Round(window.Bounds.Height):0}";
            Pill(context, label, new CGPoint(frame.X + 10, frame.Y + 10), this.Bounds);
        }

        static CGColor Rgba(double red, double green, double blue, double alpha) => new((nfloat)red, (nfloat)green, (nfloat)blue, (nfloat)alpha);

        /// <summary>White text on a dark pill, kept on the display.</summary>
        static void Pill(CGContext context, string text, CGPoint at, CGRect bounds)
        {
            var attributes = new NSStringAttributes
            {
                Font = NSFont.MonospacedDigitSystemFontOfSize(12, NSFontWeight.Medium),
                ForegroundColor = NSColor.White
            };
            using var label = new NSAttributedString(text, attributes);
            var size = label.Size;
            var width = (double)size.Width + 16;
            var height = (double)size.Height + 8;
            var x = Math.Clamp((double)at.X, 4, Math.Max(4, (double)bounds.Width - width - 4));
            var y = Math.Clamp((double)at.Y, 4, Math.Max(4, (double)bounds.Height - height - 4));
            var pill = new CGRect(x, y, width, height);

            context.SetFillColor(Rgba(0, 0, 0, 0.75));
            using (var path = CGPath.FromRoundedRect(pill, (nfloat)(height / 2), (nfloat)(height / 2)))
            {
                context.AddPath(path);
                context.FillPath();
            }
            label.DrawAtPoint(new CGPoint(x + 8, y + 4));
        }
    }

    /// <summary>An ordinary window of another app, as the window server lists it.</summary>
    /// <param name="Bounds">Its frame, from the primary display's top-left corner, in points.</param>
    sealed record WindowInfo(uint Id, string Name, CGRect Bounds)
    {
        const uint OnScreenOnly = 1;
        const uint ExcludeDesktopElements = 16;
        static readonly NSString NumberKey = new("kCGWindowNumber");
        static readonly NSString OwnerPidKey = new("kCGWindowOwnerPID");
        static readonly NSString OwnerNameKey = new("kCGWindowOwnerName");
        static readonly NSString NameKey = new("kCGWindowName");
        static readonly NSString LayerKey = new("kCGWindowLayer");
        static readonly NSString BoundsKey = new("kCGWindowBounds");
        static readonly NSString AlphaKey = new("kCGWindowAlpha");

        [DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
        static extern IntPtr CGWindowListCopyWindowInfo(uint option, uint relativeToWindow);

        /// <summary>Every ordinary window of another app on screen, front to back.</summary>
        public static List<WindowInfo> OnScreen()
        {
            var handle = CGWindowListCopyWindowInfo(OnScreenOnly | ExcludeDesktopElements, 0);
            if (handle == IntPtr.Zero)
                return [];
            using var list = ObjCRuntime.Runtime.GetNSObject<NSArray>(handle, owns: true);
            if (list == null)
                return [];

            var me = Environment.ProcessId;
            return Enumerable.Range(0, (int)list.Count)
                .Select(i => list.GetItem<NSDictionary>((nuint)i))
                .OfType<NSDictionary>()
                .Select(Read)
                .OfType<(WindowInfo Window, int Pid, int Layer, double Alpha)>()
                .Where(w => w.Pid != me && w.Layer == 0 && w.Alpha > 0 && w.Window.Bounds.Width >= 24 && w.Window.Bounds.Height >= 24)
                .Select(w => w.Window)
                .ToList();
        }

        static (WindowInfo Window, int Pid, int Layer, double Alpha)? Read(NSDictionary entry)
        {
            if (entry[NumberKey] is not NSNumber number || entry[BoundsKey] is not NSDictionary boundsEntry || !CGRect.TryParse(boundsEntry, out var bounds))
                return null;
            var owner = entry[OwnerNameKey]?.ToString() ?? "";
            var title = entry[NameKey]?.ToString();
            var name = String.IsNullOrWhiteSpace(title) ? owner : $"{owner} · {title}";
            var pid = (entry[OwnerPidKey] as NSNumber)?.Int32Value ?? 0;
            var layer = (entry[LayerKey] as NSNumber)?.Int32Value ?? -1;
            var alpha = (entry[AlphaKey] as NSNumber)?.DoubleValue ?? 1;
            return (new WindowInfo(number.UInt32Value, name, bounds), pid, layer, alpha);
        }
    }
}

using AppKit;
using CoreGraphics;
using Foundation;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// Drawing on the screen on a Mac: a borderless, non-activating panel over each display, just above the screen saver's
/// level (so over a slide show's window too) and on every Space, left in screen shares. While drawing it takes the mouse
/// and a drag draws the tool's shape on the display it started on; otherwise it ignores the mouse and what's drawn stays
/// on top. It never becomes the key window, so the app in front keeps the keyboard and stays in front.
/// </summary>
/// <remarks>
/// The panels are made the first time drawing starts and let go once nothing's drawn and drawing has stopped: each has a
/// screen-sized backing store. A display plugged in, taken away or changed lays them out again, and what was drawn goes,
/// as it was drawn over a picture that's moved.
/// </remarks>
[Singleton]
sealed class MacScreenDrawing : IScreenDrawing
{
    const ushort EscapeKey = 53;

    readonly List<DrawPanel> panels = [];
    NSObject? screensObserver;
    /// <summary>Esc pressed in whichever app is in front, while drawing: the panels never take the keyboard to hear it. Needs Accessibility.</summary>
    NSObject? escapeMonitor;
    DrawTool? tool;
    DrawStyle style = DrawStyle.Default;

    public event EventHandler? Drawn;

    public event EventHandler? StopRequested;

    public void Start(DrawTool tool, DrawStyle style) => OnMain(() =>
    {
        var starting = this.tool == null;
        this.tool = tool;
        this.style = style.Clamped();
        if (this.panels.Count == 0)
            this.Layout();
        foreach (var panel in this.panels)
        {
            // What's drawn from here on is this drawing's, to go when it stops if the tool says.
            if (starting)
                panel.Canvas.Mark();
            panel.Take(true);
            panel.OrderFrontRegardless();
        }
        this.escapeMonitor ??= NSEvent.AddGlobalMonitorForEventsMatchingMask(NSEventMask.KeyDown, e =>
        {
            if (e.KeyCode == EscapeKey)
                this.RaiseStop();
        });
        NSCursor.CrosshairCursor.Set();
    });

    public void Stop(bool discard) => OnMain(() =>
    {
        this.tool = null;
        if (discard)
            foreach (var panel in this.panels)
                panel.Canvas.Discard();
        if (this.escapeMonitor is { } monitor)
            NSEvent.RemoveMonitor(monitor);
        this.escapeMonitor = null;
        foreach (var panel in this.panels)
            panel.Take(false);
        NSCursor.ArrowCursor.Set();
        if (this.panels.All(p => p.Canvas.IsEmpty))
            this.Drop();
    });

    public void Clear() => OnMain(() =>
    {
        foreach (var panel in this.panels)
            panel.Canvas.Clear();
        if (this.tool == null)
            this.Drop();
    });

    /// <summary>What a drag draws with now, read by the views as each drag starts.</summary>
    internal (DrawTool Tool, DrawStyle Style)? Pen => this.tool is { } t ? (t, this.style) : null;

    internal void RaiseDrawn() => this.Drawn?.Invoke(this, EventArgs.Empty);

    internal void RaiseStop() => this.StopRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>A panel over each display, drawing or not as now.</summary>
    void Layout()
    {
        this.Drop();
        this.screensObserver ??= NSNotificationCenter.DefaultCenter.AddObserver(NSApplication.DidChangeScreenParametersNotification, _ =>
        {
            if (this.panels.Count == 0)
                return;
            this.Layout();
            foreach (var panel in this.panels)
                panel.Take(this.tool != null);
        });
        foreach (var screen in NSScreen.Screens)
        {
            var panel = new DrawPanel(this, screen);
            this.panels.Add(panel);
            panel.OrderFrontRegardless();
        }
    }

    /// <summary>Closed and let go, not just hidden; the next start makes its own.</summary>
    void Drop()
    {
        foreach (var panel in this.panels)
        {
            panel.OrderOut(null);
            panel.Close();
            panel.Dispose();
        }
        this.panels.Clear();
        if (this.screensObserver is { } observer && this.tool == null)
        {
            NSNotificationCenter.DefaultCenter.RemoveObserver(observer);
            this.screensObserver = null;
        }
    }

    static void OnMain(Action action)
    {
        if (NSThread.IsMain)
            action();
        else
            NSApplication.SharedApplication.BeginInvokeOnMainThread(action);
    }

    /// <summary>A see-through panel covering one display that never becomes key, so it never takes the keyboard.</summary>
    sealed class DrawPanel : NSPanel
    {
        public DrawPanel(MacScreenDrawing owner, NSScreen screen)
            : base(screen.Frame, NSWindowStyle.Borderless | NSWindowStyle.NonactivatingPanel, NSBackingStore.Buffered, false)
        {
            this.IsOpaque = false;
            this.BackgroundColor = NSColor.Clear;
            this.HasShadow = false;
            // Over the slide show's audience window, which is at the screen saver's level.
            this.Level = NSWindowLevel.ScreenSaver + 1;
            this.IgnoresMouseEvents = true;
            this.AcceptsMouseMovedEvents = false;
            this.HidesOnDeactivate = false;
            this.BecomesKeyOnlyIfNeeded = true;
            this.ReleaseWhenClosed(false);
            this.CollectionBehavior = NSWindowCollectionBehavior.CanJoinAllSpaces | NSWindowCollectionBehavior.FullScreenAuxiliary | NSWindowCollectionBehavior.Stationary | NSWindowCollectionBehavior.IgnoresCycle;
            this.Canvas = new DrawView(owner, new CGRect(CGPoint.Empty, screen.Frame.Size));
            this.ContentView = this.Canvas;
        }

        public DrawView Canvas { get; }

        /// <summary>Takes the mouse to draw, or lets it through.</summary>
        public void Take(bool drawing)
        {
            this.IgnoresMouseEvents = !drawing;
            this.Canvas.Drawing = drawing;
        }

        public override bool CanBecomeKeyWindow => false;

        public override bool CanBecomeMainWindow => false;
    }

    /// <summary>What's drawn on one display, the shape being dragged out, and the pointer turned into shapes.</summary>
    sealed class DrawView : NSView
    {
        readonly MacScreenDrawing owner;
        readonly List<DrawShape> shapes = [];
        /// <summary>The drag in progress: its tool and style as it started, and its points (two for anything but the pen).</summary>
        (DrawTool Tool, DrawStyle Style, List<DrawPoint> Points)? dragging;
        bool drawing;

        public DrawView(MacScreenDrawing owner, CGRect frame) : base(frame)
        {
            this.owner = owner;
            this.AutoresizingMask = NSViewResizingMask.WidthSizable | NSViewResizingMask.HeightSizable;
        }

        /// <summary>Measured from the top-left, as <see cref="DrawPoint"/> is.</summary>
        public override bool IsFlipped => true;

        /// <summary>The first click on a display counts at once: the panel never becomes key to be clicked into.</summary>
        public override bool AcceptsFirstMouse(NSEvent? theEvent) => true;

        public bool IsEmpty => this.shapes.Count == 0;

        /// <summary>Taking the mouse: the view is washed with a colour too faint to see, as the window server sends clicks on clear pixels to the window below.</summary>
        public bool Drawing
        {
            get => this.drawing;
            set
            {
                this.drawing = value;
                if (!value)
                    this.dragging = null;
                this.Window?.InvalidateCursorRectsForView(this);
                this.NeedsDisplay = true;
            }
        }

        /// <summary>Where this drawing's shapes start: those before it were kept by earlier tools.</summary>
        int mark;

        public void Mark() => this.mark = this.shapes.Count;

        /// <summary>Takes away what was drawn since <see cref="Mark"/>.</summary>
        public void Discard()
        {
            if (this.mark < this.shapes.Count)
                this.shapes.RemoveRange(this.mark, this.shapes.Count - this.mark);
            this.dragging = null;
            this.NeedsDisplay = true;
        }

        public void Clear()
        {
            this.mark = 0;
            this.shapes.Clear();
            this.dragging = null;
            this.NeedsDisplay = true;
        }

        public override void ResetCursorRects()
        {
            if (this.drawing)
                this.AddCursorRect(this.Bounds, NSCursor.CrosshairCursor);
        }

        public override void RightMouseDown(NSEvent theEvent)
        {
            this.dragging = null;
            this.owner.RaiseStop();
        }

        public override void MouseDown(NSEvent theEvent)
        {
            if (this.owner.Pen is not { } pen)
                return;
            NSCursor.CrosshairCursor.Set();
            var at = this.Local(theEvent);
            this.dragging = (pen.Tool, pen.Style, [at, at]);
            this.NeedsDisplay = true;
        }

        public override void MouseDragged(NSEvent theEvent)
        {
            if (this.dragging is not { } drag)
                return;
            var at = this.Local(theEvent);
            if (drag.Tool == DrawTool.Pen)
            {
                if (DrawGeometry.Keeps(drag.Points[^1], at))
                    drag.Points.Add(at);
            }
            else
            {
                var shift = theEvent.ModifierFlags.HasFlag(NSEventModifierMask.ShiftKeyMask);
                drag.Points[1] = DrawGeometry.End(drag.Tool, drag.Points[0], at, shift);
            }
            this.NeedsDisplay = true;
        }

        public override void MouseUp(NSEvent theEvent)
        {
            if (this.dragging is not { } drag)
                return;
            this.dragging = null;
            this.NeedsDisplay = true;
            // A click with anything but the pen draws nothing.
            if (!DrawGeometry.IsShape(drag.Tool, drag.Points[0], drag.Points[^1]))
                return;
            this.shapes.Add(new DrawShape(drag.Tool, drag.Style, drag.Points));
            this.owner.RaiseDrawn();
        }

        CGPoint LocalPoint(NSEvent e) => this.ConvertPointFromView(e.LocationInWindow, null);

        DrawPoint Local(NSEvent e)
        {
            var p = this.LocalPoint(e);
            return new DrawPoint(p.X, p.Y);
        }

        public override void DrawRect(CGRect dirtyRect)
        {
            using var context = NSGraphicsContext.CurrentContext?.CGContext;
            if (context == null)
                return;
            if (this.drawing)
            {
                context.SetFillColor(new CGColor(0, 0, 0, (nfloat)0.004));
                context.FillRect(this.Bounds);
            }
            foreach (var shape in this.shapes)
                Draw(context, shape);
            if (this.dragging is { } drag)
                Draw(context, new DrawShape(drag.Tool, drag.Style, drag.Points));
        }

        /// <summary>One shape, with a soft shadow under it so it reads on a light slide and a dark one.</summary>
        static void Draw(CGContext context, DrawShape shape)
        {
            var points = shape.Points;
            if (points.Count == 0)
                return;
            var width = (nfloat)shape.Style.Width;
            using var colour = new CGColor((nfloat)shape.Style.Colour.Red, (nfloat)shape.Style.Colour.Green, (nfloat)shape.Style.Colour.Blue, (nfloat)shape.Style.Colour.Alpha);
            using var shadow = new CGColor(0, 0, 0, (nfloat)0.35);

            context.SaveState();
            context.SetShadow(new CGSize(0, 1), 3, shadow);
            context.SetStrokeColor(colour);
            context.SetFillColor(colour);
            context.SetLineWidth(width);
            context.SetLineCap(CGLineCap.Round);
            context.SetLineJoin(CGLineJoin.Round);

            var from = points[0];
            var to = points[^1];
            switch (shape.Tool)
            {
                case DrawTool.Pen when points.Count == 1 || points.All(p => p == from):
                    // A click: a dot the line's width across.
                    context.FillEllipseInRect(new CGRect(from.X - width / 2, from.Y - width / 2, width, width));
                    break;
                case DrawTool.Pen:
                    using (var path = new CGPath())
                    {
                        path.MoveToPoint((nfloat)from.X, (nfloat)from.Y);
                        foreach (var p in points.Skip(1))
                            path.AddLineToPoint((nfloat)p.X, (nfloat)p.Y);
                        context.AddPath(path);
                        context.StrokePath();
                    }
                    break;
                case DrawTool.Arrow:
                    if (DrawGeometry.Distance(from, to) < 1)
                        break;
                    var (left, right, end) = DrawGeometry.ArrowHead(from, to, shape.Style.Width);
                    using (var path = new CGPath())
                    {
                        path.MoveToPoint((nfloat)from.X, (nfloat)from.Y);
                        path.AddLineToPoint((nfloat)end.X, (nfloat)end.Y);
                        context.AddPath(path);
                        context.StrokePath();
                    }
                    using (var head = new CGPath())
                    {
                        head.MoveToPoint((nfloat)to.X, (nfloat)to.Y);
                        head.AddLineToPoint((nfloat)left.X, (nfloat)left.Y);
                        head.AddLineToPoint((nfloat)right.X, (nfloat)right.Y);
                        head.CloseSubpath();
                        context.AddPath(head);
                        context.DrawPath(CGPathDrawingMode.FillStroke);
                    }
                    break;
                case DrawTool.Circle:
                    var oval = DrawGeometry.Box(from, to);
                    context.StrokeEllipseInRect(new CGRect(oval.X, oval.Y, oval.Width, oval.Height));
                    break;
                case DrawTool.Rectangle:
                    var box = DrawGeometry.Box(from, to);
                    context.StrokeRect(new CGRect(box.X, box.Y, box.Width, box.Height));
                    break;
            }
            context.RestoreState();
        }
    }
}

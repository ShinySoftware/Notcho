using AppKit;
using CoreGraphics;
using Foundation;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// The colour picker, on screen: a window over each display, above everything (a slide show too), washed with a
/// near-invisible colour so it catches the clicks; beside the pointer, a loupe of the pixels round it, magnified, with
/// the one under the pointer outlined and its hex underneath. A click picks that pixel's colour; Esc or a right click
/// calls it off.
/// </summary>
/// <remarks>
/// The pixels are read from a picture of each display taken just before the windows go up (<see cref="Display"/>), at
/// the display's own pixels, so a Retina display reads its real pixels rather than points, and nothing of Notcho is in
/// it. Colours are read in sRGB, whatever the display's own colour space, which is what code and CSS mean by a colour.
/// </remarks>
static class ColourPicker
{
    static readonly MacScreenCaptureLocalized L = new(Strings.For<MacScreenCapture>());

    /// <summary>A display's picture, taken before the picker went up, by the display's id.</summary>
    public sealed record Display(uint Id, CGImage Image);

    /// <summary>Picks a colour off any of the displays given; null when it's called off. On the main thread.</summary>
    public static async Task<ScreenColour?> PickAsync(IReadOnlyList<Display> displays, CancellationToken cancellationToken)
    {
        var session = new Session(displays);
        return await session.RunAsync(cancellationToken);
    }

    /// <summary>The colour of one pixel of a picture, converted to sRGB; null where there's no such pixel.</summary>
    static ScreenColour? Read(CGImage image, int x, int y)
    {
        using var pixel = image.WithImageInRect(new CGRect(x, y, 1, 1));
        if (pixel == null)
            return null;
        var data = new byte[4];
        using var space = CGColorSpace.CreateSrgb();
        using (var context = new CGBitmapContext(data, 1, 1, 8, 4, space, CGImageAlphaInfo.PremultipliedLast))
            context.DrawImage(new CGRect(0, 0, 1, 1), pixel);
        return new ScreenColour(data[0], data[1], data[2]);
    }

    /// <summary>One picking: the windows on every display, and the colour picked.</summary>
    sealed class Session(IReadOnlyList<Display> displays)
    {
        readonly List<PickerWindow> windows = [];
        /// <summary>Completed on the main thread, so the windows are closed there after the await.</summary>
        readonly TaskCompletionSource<bool> done = new();

        public ScreenColour? Picked { get; private set; }

        /// <summary>The window the pointer was last over: only it draws the loupe.</summary>
        public PickerView? Pointed { get; set; }

        public async Task<ScreenColour?> RunAsync(CancellationToken cancellationToken)
        {
            var app = NSApplication.SharedApplication;
            foreach (var screen in NSScreen.Screens)
            {
                var id = MacScreenCapture.DisplayId(screen);
                var picture = displays.FirstOrDefault(d => d.Id == id)?.Image;
                var window = new PickerWindow(this, screen, picture);
                this.windows.Add(window);
                window.OrderFrontRegardless();
            }

            // Esc only reaches a key window of the active app: the window under the pointer takes the keyboard.
            app.ActivateIgnoringOtherApps(true);
            var pointer = NSEvent.CurrentMouseLocation;
            var keyed = this.windows.FirstOrDefault(w => w.Frame.Contains(pointer)) ?? this.windows.FirstOrDefault();
            keyed?.MakeKeyAndOrderFront(null);
            keyed?.View.PointAt(pointer);

            using var registration = cancellationToken.Register(this.Finish);
            await this.done.Task;
            foreach (var window in this.windows)
            {
                window.OrderOut(null);
                window.Close();
            }
            this.windows.Clear();
            NSCursor.ArrowCursor.Set();
            app.Deactivate();
            cancellationToken.ThrowIfCancellationRequested();
            return this.Picked;
        }

        public void Pick(ScreenColour colour)
        {
            this.Picked = colour;
            this.Finish();
        }

        /// <summary>Ends the picking on the main thread's next turn, after the event that ended it.</summary>
        public void Finish() => NSApplication.SharedApplication.BeginInvokeOnMainThread(() => this.done.TrySetResult(true));
    }

    /// <summary>A borderless window covering one display that takes the keyboard for Esc.</summary>
    sealed class PickerWindow : NSWindow
    {
        public PickerWindow(Session session, NSScreen screen, CGImage? picture)
            : base(screen.Frame, NSWindowStyle.Borderless, NSBackingStore.Buffered, false)
        {
            this.IsOpaque = false;
            this.BackgroundColor = NSColor.Clear;
            this.HasShadow = false;
            // Over a slide show's audience window, which is at ScreenSaver.
            this.Level = NSWindowLevel.ScreenSaver + 1;
            this.IgnoresMouseEvents = false;
            this.AcceptsMouseMovedEvents = true;
            this.ReleaseWhenClosed(false);
            this.CollectionBehavior = NSWindowCollectionBehavior.CanJoinAllSpaces | NSWindowCollectionBehavior.FullScreenAuxiliary | NSWindowCollectionBehavior.Stationary;
            this.View = new PickerView(session, screen, picture, new CGRect(CGPoint.Empty, screen.Frame.Size));
            this.ContentView = this.View;
            this.MakeFirstResponder(this.View);
        }

        public PickerView View { get; }

        public override bool CanBecomeKeyWindow => true;

        public override bool CanBecomeMainWindow => true;
    }

    /// <summary>Draws the wash and the loupe, and turns a click into the colour under the pointer.</summary>
    sealed class PickerView : NSView
    {
        const ushort EscapeKey = 53;
        /// <summary>The readout's two pills under the loupe, and the gaps round them, in points.</summary>
        const double ReadoutHeight = 56;

        readonly Session session;
        readonly NSScreen screen;
        readonly CGImage? picture;
        /// <summary>The picture's pixels per point: 2 on a Retina display, whatever its scaled resolution.</summary>
        readonly double scale;
        CGPoint? pointer;
        /// <summary>Where the loupe and its readout were last drawn, to be drawn over when it moves.</summary>
        CGRect drawn = CGRect.Empty;

        public PickerView(Session session, NSScreen screen, CGImage? picture, CGRect frame) : base(frame)
        {
            this.session = session;
            this.screen = screen;
            this.picture = picture;
            this.scale = picture != null && frame.Width > 0 ? picture.Width / (double)frame.Width : screen.BackingScaleFactor;
            this.AddTrackingArea(new NSTrackingArea(frame, NSTrackingAreaOptions.MouseMoved | NSTrackingAreaOptions.ActiveAlways | NSTrackingAreaOptions.InVisibleRect | NSTrackingAreaOptions.CursorUpdate, this, null));
        }

        /// <summary>Measured from the top-left, as a picture's pixels are.</summary>
        public override bool IsFlipped => true;

        public override bool AcceptsFirstResponder() => true;

        public override bool AcceptsFirstMouse(NSEvent? theEvent) => true;

        public override void ResetCursorRects() => this.AddCursorRect(this.Bounds, NSCursor.CrosshairCursor);

        public override void CursorUpdate(NSEvent theEvent) => NSCursor.CrosshairCursor.Set();

        public override void KeyDown(NSEvent theEvent)
        {
            if (theEvent.KeyCode == EscapeKey)
                this.session.Finish();
        }

        public override void RightMouseDown(NSEvent theEvent) => this.session.Finish();

        public override void MouseMoved(NSEvent theEvent) => this.Move(this.ConvertPointFromView(theEvent.LocationInWindow, null));

        /// <summary>The pointer, in AppKit's screen coordinates, at the start: the loupe is there before it moves.</summary>
        public void PointAt(CGPoint global)
            => this.Move(new CGPoint(global.X - this.screen.Frame.X, this.screen.Frame.Bottom - global.Y));

        public override void MouseDown(NSEvent theEvent)
        {
            this.Move(this.ConvertPointFromView(theEvent.LocationInWindow, null));
            if (this.Colour() is { } colour)
                this.session.Pick(colour);
        }

        void Move(CGPoint at)
        {
            // The loupe leaves the display the pointer has left.
            if (this.session.Pointed is { } last && last != this)
                last.Leave();
            this.session.Pointed = this;
            this.pointer = at;
            var next = this.LoupeFrame(at);
            this.SetNeedsDisplayInRect(this.drawn.UnionWith(next));
        }

        void Leave()
        {
            this.pointer = null;
            this.SetNeedsDisplayInRect(this.drawn);
            this.drawn = CGRect.Empty;
        }

        /// <summary>The pixel under the pointer, in the picture.</summary>
        (int X, int Y)? Pixel()
            => this.picture is { } image && this.pointer is { } at
                ? ColourLoupe.Pixel(at.X, at.Y, this.scale, (int)image.Width, (int)image.Height)
                : null;

        ScreenColour? Colour() => this.picture is { } image && this.Pixel() is { } pixel ? Read(image, pixel.X, pixel.Y) : null;

        /// <summary>The loupe with its readout under it, beside the pointer and kept on the display; generous, so the pills fit.</summary>
        CGRect LoupeFrame(CGPoint at)
        {
            var side = ColourLoupe.Side;
            var (x, y) = ColourLoupe.Place(at.X, at.Y, side, side + ReadoutHeight, new CaptureRect(0, 0, this.Bounds.Width, this.Bounds.Height));
            // The pills can be wider than the loupe: room either side of it.
            return new CGRect(x - 120, y - 2, side + 240, side + ReadoutHeight + 4);
        }

        public override void DrawRect(CGRect dirtyRect)
        {
            using var context = NSGraphicsContext.CurrentContext?.CGContext;
            if (context == null)
                return;
            context.ClearRect(dirtyRect);
            // Nearly invisible, but not clear: the window server sends clicks on clear pixels to the window below.
            context.SetFillColor(Rgba(0, 0, 0, 0.02));
            context.FillRect(dirtyRect);
            if (this.picture is { } image && this.pointer is { } at && this.Pixel() is { } pixel)
                this.DrawLoupe(context, image, at, pixel);
        }

        void DrawLoupe(CGContext context, CGImage image, CGPoint at, (int X, int Y) pixel)
        {
            var side = ColourLoupe.Side;
            var zoom = ColourLoupe.Zoom;
            var (x, y) = ColourLoupe.Place(at.X, at.Y, side, side + ReadoutHeight, new CaptureRect(0, 0, this.Bounds.Width, this.Bounds.Height));
            var loupe = new CGRect(x, y, side, side);
            this.drawn = new CGRect(x - 120, y - 2, side + 240, side + ReadoutHeight + 4);

            context.SaveState();
            using (var round = CGPath.FromRoundedRect(loupe, 12, 12))
            {
                context.AddPath(round);
                context.Clip();
            }
            context.SetFillColor(Rgba(0.1, 0.1, 0.1, 1));
            context.FillRect(loupe);
            var (left, top, right, bottom) = ColourLoupe.Square(pixel.X, pixel.Y, (int)image.Width, (int)image.Height);
            using (var square = image.WithImageInRect(new CGRect(left, top, right - left, bottom - top)))
            {
                if (square != null)
                {
                    // Each pixel at its place from the one under the pointer, so that one stays in the middle at the edges too.
                    var into = new CGRect(
                        x + (left - (pixel.X - ColourLoupe.Reach)) * zoom,
                        y + (top - (pixel.Y - ColourLoupe.Reach)) * zoom,
                        (right - left) * zoom,
                        (bottom - top) * zoom);
                    context.InterpolationQuality = CGInterpolationQuality.None;
                    // The view is flipped: the picture is drawn the right way up by flipping it back.
                    context.SaveState();
                    context.TranslateCTM(into.X, into.Y + into.Height);
                    context.ScaleCTM(1, -1);
                    context.DrawImage(new CGRect(0, 0, into.Width, into.Height), square);
                    context.RestoreState();
                }
            }
            context.RestoreState();

            // The pixel under the pointer, outlined in black and white so it shows on any colour.
            var centre = new CGRect(x + ColourLoupe.Reach * zoom, y + ColourLoupe.Reach * zoom, zoom, zoom);
            context.SetLineWidth(1);
            context.SetStrokeColor(Rgba(0, 0, 0, 0.9));
            context.StrokeRect(centre.Inset(-1.5f, -1.5f));
            context.SetStrokeColor(Rgba(1, 1, 1, 0.95));
            context.StrokeRect(centre.Inset(-0.5f, -0.5f));

            context.SetLineWidth(2);
            context.SetStrokeColor(Rgba(1, 1, 1, 0.85));
            using (var outline = CGPath.FromRoundedRect(loupe.Inset(1, 1), 11, 11))
            {
                context.AddPath(outline);
                context.StrokePath();
            }

            if (Read(image, pixel.X, pixel.Y) is { } colour)
            {
                var hex = Pill(context, colour.Hex, new CGPoint(x, y + side + 8), this.Bounds, colour);
                Pill(context, L.ColourHint, new CGPoint(x, hex.Bottom + 4), this.Bounds, null);
            }
        }

        static CGColor Rgba(double red, double green, double blue, double alpha) => new((nfloat)red, (nfloat)green, (nfloat)blue, (nfloat)alpha);

        /// <summary>White text on a dark pill, kept on the display, with a dot of the colour before it when there is one.</summary>
        static CGRect Pill(CGContext context, string text, CGPoint at, CGRect bounds, ScreenColour? colour)
        {
            var attributes = new NSStringAttributes
            {
                Font = NSFont.MonospacedDigitSystemFontOfSize(colour != null ? 13 : 11, colour != null ? NSFontWeight.Semibold : NSFontWeight.Medium),
                ForegroundColor = NSColor.White
            };
            using var label = new NSAttributedString(text, attributes);
            var size = label.Size;
            var dot = colour != null ? (double)size.Height : 0;
            var width = (double)size.Width + 16 + (dot > 0 ? dot + 6 : 0);
            var height = (double)size.Height + 8;
            var x = Math.Clamp((double)at.X, 4, Math.Max(4, (double)bounds.Width - width - 4));
            var y = Math.Clamp((double)at.Y, 4, Math.Max(4, (double)bounds.Height - height - 4));
            var pill = new CGRect(x, y, width, height);

            context.SetFillColor(Rgba(0, 0, 0, 0.78));
            using (var path = CGPath.FromRoundedRect(pill, (nfloat)(height / 2), (nfloat)(height / 2)))
            {
                context.AddPath(path);
                context.FillPath();
            }
            if (colour is { } c)
            {
                var swatch = new CGRect(x + 8, y + 4, dot, dot);
                context.SetFillColor(Rgba(c.Red / 255.0, c.Green / 255.0, c.Blue / 255.0, 1));
                context.FillEllipseInRect(swatch);
                context.SetStrokeColor(Rgba(1, 1, 1, 0.6));
                context.SetLineWidth(1);
                context.StrokeEllipseInRect(swatch.Inset(0.5f, 0.5f));
            }
            label.DrawAtPoint(new CGPoint(x + 8 + (dot > 0 ? dot + 6 : 0), y + 4));
            return pill;
        }
    }
}

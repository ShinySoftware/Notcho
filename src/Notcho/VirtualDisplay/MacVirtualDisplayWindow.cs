using AppKit;
using AVFoundation;
using CoreFoundation;
using CoreGraphics;
using CoreMedia;
using CoreVideo;
using Foundation;
using System.Runtime.InteropServices;
using ScreenCaptureKit;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// A virtual display shown live in a window of its own, as DeskPad does: share this one window in a call and the
/// others see a clean desktop at the display's size. ScreenCaptureKit streams the display (pointer included) into
/// a sample buffer layer, as the AirPlay window shows a device. Needs Screen Recording, as Capture does.
/// <para>
/// ⌘-click the picture and the pointer goes to that spot on the display itself, as BetterDisplay's window does. Drag
/// another app's window by its title bar over the picture and a see-through target says it can be dropped there; let go
/// and the window moves onto the display, where the pointer was over the picture (Accessibility, as Snap needs).
/// </para>
/// </summary>
/// <remarks>
/// A window showing a display, put on that display, would draw itself forever: it's moved back to the main display
/// when it lands there.
/// </remarks>
sealed class MacVirtualDisplayWindow : NSObject, IVirtualDisplayWindow, INSWindowDelegate, ISCStreamOutput
{
    const int FrameRate = 60;
    /// <summary>SCStreamErrorUserDeclined: Screen Recording isn't allowed.</summary>
    const long UserDeclined = -3801;

    readonly uint displayId;
    readonly VirtualDisplaySpec spec;
    readonly NSWindow window;
    readonly AVSampleBufferDisplayLayer layer = new();
    readonly DispatchQueue queue = new("notcho.virtualdisplay");
    readonly Watcher watcher;
    readonly MacVirtualDisplaysLocalized l;
    readonly IWindowSnapper snapper;
    /// <summary>Other apps' left-button events, to see a window dragged over this one; never this app's own.</summary>
    readonly NSObject? dragMonitor;
    /// <summary>The window pressed on in another app, followed in case it's dragged here; null between presses.</summary>
    Carried? carried;
    /// <summary>The see-through target over the picture while a dragged window is over it, made when first needed.</summary>
    NSPanel? dropTarget;
    NSTextField? dropText;
    SCStream? stream;
    AirPlayWindowSize chosen = AirPlayWindowSize.Fit;
    bool closing;

    /// <summary>A window pressed on in another app: which, where it was then, and whether its app has moved it since.</summary>
    sealed class Carried(SnapWindow window, uint number, CGRect from)
    {
        public SnapWindow Window { get; } = window;
        public uint Number { get; } = number;
        public CGRect From { get; } = from;
        public bool Moved { get; set; }
    }

    public MacVirtualDisplayWindow(uint displayId, VirtualDisplaySpec spec, MacVirtualDisplaysLocalized l, IWindowSnapper snapper)
    {
        this.l = l;
        this.snapper = snapper;
        this.displayId = displayId;
        this.spec = spec;
        this.watcher = new Watcher(this);

        // The value of AVLayerVideoGravityResizeAspect, which this binding takes as a plain string.
        this.layer.VideoGravity = "AVLayerVideoGravityResizeAspect";
        this.layer.BackgroundColor = NSColor.Black.CGColor;
        var view = new PictureView(this, new CGRect(0, 0, 640, 360)) { WantsLayer = true, ToolTip = l.PointerHint };
        view.Layer = this.layer;

        this.window = new NSWindow(new CGRect(0, 0, 640, 360), NSWindowStyle.Titled | NSWindowStyle.Closable | NSWindowStyle.Miniaturizable | NSWindowStyle.Resizable, NSBackingStore.Buffered, false, NSScreen.MainScreen)
        {
            Title = $"Notcho {spec.Width} × {spec.Height}",
            ContentView = view,
            BackgroundColor = NSColor.Black,
            ContentAspectRatio = new CGSize(spec.Width, spec.Height),
            Delegate = this
        };
        this.window.ReleaseWhenClosed(false);
        this.Apply(this.chosen);
        this.window.Center();
        this.window.OrderFrontRegardless();
        // Mouse events from other apps need nothing allowed; moving their windows does (Accessibility), asked for on a drop.
        this.dragMonitor = NSEvent.AddGlobalMonitorForEventsMatchingMask(
            NSEventMask.LeftMouseDown | NSEventMask.LeftMouseDragged | NSEventMask.LeftMouseUp, this.OnOtherAppsMouse);
        _ = this.StartAsync();
    }

    public string? Problem { get; private set; }

    public event EventHandler? Closed;

    public event EventHandler? Changed;

    public bool KeepOnTop
    {
        get => this.window.Level == NSWindowLevel.Floating;
        set
        {
            // Floating is under the notch's Status level, so the notch still draws over it.
            this.window.Level = value ? NSWindowLevel.Floating : NSWindowLevel.Normal;
            this.window.CollectionBehavior = value
                ? NSWindowCollectionBehavior.CanJoinAllSpaces | NSWindowCollectionBehavior.FullScreenAuxiliary
                : NSWindowCollectionBehavior.Default;
        }
    }

    async Task StartAsync()
    {
        try
        {
            using var content = await SCShareableContent.GetShareableContentAsync(false, true);
            var display = content.Displays.FirstOrDefault(d => d.DisplayId == this.displayId)
                ?? throw new InvalidOperationException(this.l.DisplayGone);
            // The stream keeps its own reference to the filter.
            using var filter = new SCContentFilter(display, Array.Empty<SCRunningApplication>(), Array.Empty<SCWindow>(), SCContentFilterOption.Exclude);
            using var config = new SCStreamConfiguration
            {
                Width = (nuint)this.spec.PixelWidth,
                Height = (nuint)this.spec.PixelHeight,
                MinimumFrameInterval = new CMTime(1, FrameRate),
                PixelFormat = CVPixelFormatType.CV32BGRA,
                ShowsCursor = true,
                QueueDepth = 5
            };
            var stream = new SCStream(filter, config, this.watcher);
            if (!stream.AddStreamOutput(this, SCStreamOutputType.Screen, this.queue, out var error))
            {
                stream.Dispose();
                throw new InvalidOperationException(error?.LocalizedDescription ?? "");
            }

            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            stream.StartCapture(e =>
            {
                if (e == null)
                    started.TrySetResult();
                else
                    started.TrySetException(new NSErrorException(e));
            });
            try
            {
                await started.Task;
            }
            catch
            {
                Release(stream, this);
                throw;
            }
            if (this.closing)
            {
                // Closed while it started: stopped and let go here, as DisposeAsync found no stream to stop.
                var stopped = new TaskCompletionSource();
                stream.StopCapture(_ => stopped.TrySetResult());
                await Task.WhenAny(stopped.Task, Task.Delay(2000));
                Release(stream, this);
                return;
            }
            this.stream = stream;
            this.Problem = null;
        }
        catch (NSErrorException ex) when (ex.Error.Code == UserDeclined)
        {
            this.Problem = this.l.AllowScreenRecording;
        }
        catch (NSErrorException ex)
        {
            this.Problem = ex.Error.LocalizedDescription;
        }
        catch (Exception ex)
        {
            this.Problem = ex.Message;
        }
        DispatchQueue.MainQueue.DispatchAsync(() => this.Changed?.Invoke(this, EventArgs.Empty));
    }

    [Export("stream:didOutputSampleBuffer:ofType:")]
    public void DidOutputSampleBuffer(SCStream stream, CMSampleBuffer sampleBuffer, SCStreamOutputType type)
    {
        try
        {
            if (type == SCStreamOutputType.Screen && sampleBuffer.IsValid && HasPixels(sampleBuffer))
                this.Show(sampleBuffer);
        }
        finally
        {
            // Released now rather than when the collector gets to it, or ScreenCaptureKit runs out of buffers.
            sampleBuffer.Dispose();
        }
    }

    void Show(CMSampleBuffer sample)
    {
        // Shown as it arrives rather than at its timestamp.
        if (sample.GetSampleAttachments(true) is [{ } first, ..])
            first.DisplayImmediately = true;
        if (this.layer.SampleBufferRenderer.Status == AVQueuedSampleBufferRenderingStatus.Failed)
            this.layer.SampleBufferRenderer.Flush();
        this.layer.SampleBufferRenderer.Enqueue(sample);
    }

    /// <summary>A complete frame: ScreenCaptureKit also sends idle ones (nothing changed), which carry no picture.</summary>
    static bool HasPixels(CMSampleBuffer sample)
    {
        var attachments = sample.GetSampleAttachments(false);
        var info = attachments.Length > 0 ? attachments[0]?.Dictionary : null;
        if (info?[SCStreamFrameInfoKeys.Status] is NSNumber status && status.Int64Value != (long)SCFrameStatus.Complete)
            return false;
        using var pixels = sample.GetImageBuffer();
        return pixels != null;
    }

    public void Resize(AirPlayWindowSize size)
    {
        this.chosen = size;
        this.Apply(size);
    }

    /// <summary>Fit is as big as fits on the window's screen; Half and Actual are of the display's pixels, never bigger than the screen.</summary>
    void Apply(AirPlayWindowSize size)
    {
        var screen = this.window.Screen ?? NSScreen.MainScreen;
        var visible = screen.VisibleFrame;
        var scale = screen.BackingScaleFactor;
        var actual = new CGSize(this.spec.PixelWidth / scale, this.spec.PixelHeight / scale);
        var wanted = size == AirPlayWindowSize.Half ? new CGSize(actual.Width / 2, actual.Height / 2) : actual;

        var room = new CGSize(visible.Width * 0.9, visible.Height * 0.9);
        var fit = Math.Min(room.Width / this.spec.Width, room.Height / this.spec.Height);
        if (size == AirPlayWindowSize.Fit || wanted.Width > room.Width || wanted.Height > room.Height)
            wanted = new CGSize(this.spec.Width * fit, this.spec.Height * fit);

        var frame = this.window.FrameRectFor(new CGRect(0, 0, wanted.Width, wanted.Height));
        var old = this.window.Frame;
        var x = Math.Clamp(old.GetMidX() - frame.Width / 2, visible.X, visible.Right - frame.Width);
        var y = Math.Clamp(old.GetMidY() - frame.Height / 2, visible.Y, visible.Bottom - frame.Height);
        this.window.SetFrame(new CGRect(x, y, frame.Width, frame.Height), true, true);
    }

    /// <summary>Dragged onto the display it shows: back to the main display, centred.</summary>
    [Export("windowDidChangeScreen:")]
    public void DidChangeScreen(NSNotification notification)
    {
        if (this.window.Screen is not { } screen || ScreenId(screen) != this.displayId || NSScreen.MainScreen is not { } main)
            return;
        var frame = this.window.Frame;
        var visible = main.VisibleFrame;
        this.window.SetFrameOrigin(new CGPoint(visible.GetMidX() - frame.Width / 2, visible.GetMidY() - frame.Height / 2));
    }

    static uint ScreenId(NSScreen screen)
    {
        using var key = new NSString("NSScreenNumber");
        return screen.DeviceDescription.ObjectForKey(key) is NSNumber number ? number.UInt32Value : 0;
    }

    // ---------------------------------------------------------------------------------------------
    // ⌘-click: the pointer to the spot on the display
    // ---------------------------------------------------------------------------------------------

    [DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    static extern CGRect CGDisplayBounds(uint display);

    [DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    static extern int CGWarpMouseCursorPosition(CGPoint point);

    [DllImport("/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics")]
    static extern int CGAssociateMouseAndMouseCursorPosition(int connected);

    /// <summary>
    /// The spot on the display under a point in the picture's view, from the primary display's top-left corner as
    /// CoreGraphics counts; null outside the picture (the bars either side of it) or once the display's gone.
    /// </summary>
    CGPoint? DisplayPoint(CGPoint inView)
    {
        var bounds = this.window.ContentView!.Bounds;
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return null;
        // The picture keeps the display's shape inside the view, centred, as the layer's aspect gravity draws it.
        var scale = Math.Min(bounds.Width / this.spec.Width, bounds.Height / this.spec.Height);
        var picture = new CGRect(
            bounds.GetMidX() - this.spec.Width * scale / 2, bounds.GetMidY() - this.spec.Height * scale / 2,
            this.spec.Width * scale, this.spec.Height * scale);
        if (!picture.Contains(inView))
            return null;
        var display = CGDisplayBounds(this.displayId);
        if (display.Width <= 0)
            return null;
        // The view counts up from the bottom, the display down from the top.
        var x = (inView.X - picture.X) / picture.Width;
        var y = 1 - (inView.Y - picture.Y) / picture.Height;
        return new CGPoint(display.X + x * display.Width, display.Y + y * display.Height);
    }

    /// <summary>⌘-clicked: the pointer goes to that spot on the display. True when it went.</summary>
    bool PointAt(NSEvent click)
    {
        if (!click.ModifierFlags.HasFlag(NSEventModifierMask.CommandKeyMask))
            return false;
        var inView = this.window.ContentView!.ConvertPointFromView(click.LocationInWindow, null);
        if (this.DisplayPoint(inView) is not { } spot)
            return false;
        CGWarpMouseCursorPosition(spot);
        // A warp leaves the pointer still for a moment unless it's told to follow the mouse again at once.
        CGAssociateMouseAndMouseCursorPosition(1);
        return true;
    }

    /// <summary>
    /// The picture: a ⌘-click on it moves the pointer onto the display, even while Notcho isn't in front (so the first
    /// click counts); any other click is the window's as usual.
    /// </summary>
    sealed class PictureView(MacVirtualDisplayWindow owner, CGRect frame) : NSView(frame)
    {
        public override bool AcceptsFirstMouse(NSEvent? theEvent) => theEvent?.ModifierFlags.HasFlag(NSEventModifierMask.CommandKeyMask) == true;

        public override void MouseDown(NSEvent theEvent)
        {
            if (!owner.PointAt(theEvent))
                base.MouseDown(theEvent);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Windows dropped on the picture
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Another app's press, drag or release, on the main thread. A press on another app's window is remembered; once its
    /// app moves it (dragged by its title bar), the target shows while the pointer is over the picture; let go there, and
    /// the window goes onto the display.
    /// </summary>
    void OnOtherAppsMouse(NSEvent e)
    {
        var at = ToTopLeft(NSEvent.CurrentMouseLocation);
        switch (e.Type)
        {
            case NSEventType.LeftMouseDown:
                this.carried = MacWindowSnapper.WindowUnder(at) is { } under && MacWindowSnapper.FrameOf(under.Number) is { } from
                    ? new Carried(under.Window, under.Number, from)
                    : null;
                this.ShowDropTarget(false);
                break;
            case NSEventType.LeftMouseDragged when this.carried is { } going:
                // Moved by its app, not resized or clicked in: once seen, it's a drag for the rest of the press.
                going.Moved = going.Moved || (MacWindowSnapper.FrameOf(going.Number) is { } now && now.Size == going.From.Size
                    && (Math.Abs(now.X - going.From.X) > 2 || Math.Abs(now.Y - going.From.Y) > 2));
                this.ShowDropTarget(going.Moved && this.IsOverPicture());
                break;
            case NSEventType.LeftMouseUp:
                var dropped = this.carried is { Moved: true } && this.IsOverPicture() ? this.carried : null;
                this.carried = null;
                this.ShowDropTarget(false);
                // A moment after the release: the window server finishes the drag itself, and would put the window
                // back where it was let go of if it were moved first.
                if (dropped != null)
                    DispatchQueue.MainQueue.DispatchAfter(new DispatchTime(DispatchTime.Now, 150_000_000), () => this.Drop(dropped, at));
                break;
        }
    }

    /// <summary>The pointer is over the picture, and the window is out where it can be dropped on.</summary>
    bool IsOverPicture()
    {
        if (!this.window.IsVisible || this.window.IsMiniaturized || this.closing)
            return false;
        var inWindow = this.window.ConvertPointFromScreen(NSEvent.CurrentMouseLocation);
        var inView = this.window.ContentView!.ConvertPointFromView(inWindow, null);
        return this.DisplayPoint(inView) != null;
    }

    /// <summary>
    /// A window let go over the picture: moved onto the display, its grab point where the pointer was over the
    /// picture, kept inside the display's usable area (made smaller if it's bigger than that).
    /// </summary>
    void Drop(Carried dropped, CGPoint pointer)
    {
        if (!this.snapper.IsTrusted)
        {
            this.snapper.RequestTrust();
            return;
        }
        // Where the pointer was let go of, not where it is now: it may have moved on in the moment since.
        var inWindow = this.window.ConvertPointFromScreen(new CGPoint(pointer.X, (NSScreen.Screens.FirstOrDefault()?.Frame.Height ?? 0) - pointer.Y));
        if (this.DisplayPoint(this.window.ContentView!.ConvertPointFromView(inWindow, null)) is not { } spot
            || MacWindowSnapper.WindowNow(dropped.Number) is not { } moving)
            return;
        var now = moving.Frame;
        var usable = this.UsableArea() ?? CGDisplayBounds(this.displayId);
        var width = Math.Min(now.Width, usable.Width);
        var height = Math.Min(now.Height, usable.Height);
        var x = Math.Clamp(spot.X - (pointer.X - now.X), usable.X, usable.Right - width);
        var y = Math.Clamp(spot.Y - (pointer.Y - now.Y), usable.Y, usable.Bottom - height);
        this.snapper.Move(moving, new Rect(x, y, width, height));
    }

    /// <summary>The display less its menu bar (and the Dock, if it's there), from the primary display's top-left corner.</summary>
    CGRect? UsableArea()
    {
        var screens = NSScreen.Screens;
        var screen = screens.FirstOrDefault(s => ScreenId(s) == this.displayId);
        if (screen == null || screens.Length == 0)
            return null;
        var visible = screen.VisibleFrame;
        return new CGRect(visible.X, screens[0].Frame.Height - visible.Bottom, visible.Width, visible.Height);
    }

    /// <summary>An AppKit point on screen (from the bottom left of the primary display) as CoreGraphics counts (from its top left).</summary>
    static CGPoint ToTopLeft(CGPoint point)
    {
        var screens = NSScreen.Screens;
        return screens.Length == 0 ? point : new CGPoint(point.X, screens[0].Frame.Height - point.Y);
    }

    /// <summary>
    /// The target over the picture, or not: a see-through panel above the dragged window (which is in front of this
    /// one), that ignores the mouse, never becomes key, and says what letting go will do.
    /// </summary>
    void ShowDropTarget(bool show)
    {
        if (!show)
        {
            this.dropTarget?.OrderOut(null);
            return;
        }
        var target = this.dropTarget ??= this.MakeDropTarget();
        this.dropText!.StringValue = this.snapper.IsTrusted ? this.l.DropToMove : this.l.DropNeedsAccessibility;
        var content = this.window.ContentRectFor(this.window.Frame);
        if (!target.IsVisible || target.Frame != content)
            target.SetFrame(content, true);
        if (!target.IsVisible)
            target.OrderFrontRegardless();
    }

    NSPanel MakeDropTarget()
    {
        var panel = new NSPanel(new CGRect(0, 0, 100, 100), NSWindowStyle.Borderless | NSWindowStyle.NonactivatingPanel, NSBackingStore.Buffered, false)
        {
            IsOpaque = false,
            BackgroundColor = NSColor.Clear,
            HasShadow = false,
            // Above a dragged window and above this one when it's kept on top; still under the notch.
            Level = (NSWindowLevel)((long)NSWindowLevel.Floating + 1),
            IgnoresMouseEvents = true,
            HidesOnDeactivate = false,
            CollectionBehavior = NSWindowCollectionBehavior.CanJoinAllSpaces | NSWindowCollectionBehavior.FullScreenAuxiliary | NSWindowCollectionBehavior.IgnoresCycle
        };
        panel.ReleaseWhenClosed(false);
        var accent = NSColor.ControlAccent;
        var view = new NSView(new CGRect(0, 0, 100, 100)) { WantsLayer = true, AutoresizingMask = NSViewResizingMask.WidthSizable | NSViewResizingMask.HeightSizable };
        view.Layer!.BackgroundColor = accent.ColorWithAlphaComponent(0.25f).CGColor;
        view.Layer.BorderColor = accent.CGColor;
        view.Layer.BorderWidth = 3;
        view.Layer.CornerRadius = 10;

        var text = NSTextField.CreateLabel("");
        text.Font = NSFont.BoldSystemFontOfSize(15)!;
        text.TextColor = NSColor.White;
        text.Alignment = NSTextAlignment.Center;
        text.WantsLayer = true;
        text.Layer!.BackgroundColor = NSColor.Black.ColorWithAlphaComponent(0.55f).CGColor;
        text.Layer.CornerRadius = 8;
        text.TranslatesAutoresizingMaskIntoConstraints = false;
        view.AddSubview(text);
        text.CenterXAnchor.ConstraintEqualTo(view.CenterXAnchor).Active = true;
        text.CenterYAnchor.ConstraintEqualTo(view.CenterYAnchor).Active = true;
        text.WidthAnchor.ConstraintLessThanOrEqualTo(view.WidthAnchor, 1, -24).Active = true;

        panel.ContentView = view;
        this.dropText = text;
        return panel;
    }

    [Export("windowWillClose:")]
    public void WillClose(NSNotification notification)
    {
        if (!this.closing)
            this.Closed?.Invoke(this, EventArgs.Empty);
    }

    void OnStopped(NSError? error)
    {
        if (this.closing)
            return;
        this.Problem = error?.Code == UserDeclined ? this.l.AllowScreenRecording : error?.LocalizedDescription;
        DispatchQueue.MainQueue.DispatchAsync(() => this.Changed?.Invoke(this, EventArgs.Empty));
    }

    public async ValueTask DisposeAsync()
    {
        if (this.closing)
            return;
        this.closing = true;
        if (this.stream is { } stream)
        {
            var stopped = new TaskCompletionSource();
            stream.StopCapture(_ => stopped.TrySetResult());
            await Task.WhenAny(stopped.Task, Task.Delay(2000));
            Release(stream, this);
            this.stream = null;
        }
        if (this.dragMonitor != null)
            NSEvent.RemoveMonitor(this.dragMonitor);
        this.carried = null;
        this.dropTarget?.OrderOut(null);
        this.dropTarget?.Close();
        this.window.Close();
        this.layer.SampleBufferRenderer.Flush();
    }

    /// <summary>The stream holds its output (this window) and the window the stream: the output is removed so both can go.</summary>
    static void Release(SCStream stream, MacVirtualDisplayWindow output)
    {
        stream.RemoveStreamOutput(output, SCStreamOutputType.Screen, out _);
        stream.Dispose();
    }

    /// <summary>Hears the stream stopping on its own (the display went); a separate object, as the stream holds its delegate weakly.</summary>
    sealed class Watcher(MacVirtualDisplayWindow owner) : SCStreamDelegate
    {
        public override void DidStop(SCStream stream, NSError error) => owner.OnStopped(error);
    }
}

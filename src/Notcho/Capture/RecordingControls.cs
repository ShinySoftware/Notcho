using AppKit;
using CoreAnimation;
using CoreGraphics;
using Foundation;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// What's being recorded, outlined on screen, with a small bar beside it to start and stop: Record and Cancel,
/// then Stop and the time. Clicks go straight through the outline, and the bar is a panel that never takes focus,
/// so the rest of the screen is used as usual while recording. Both are Notcho's own windows, which the capture
/// leaves out, so neither is in the recording.
/// </summary>
sealed class RecordingControls : IRecordingControls
{
    const double BarWidth = 280;
    const double BarHeight = 44;
    const double Gap = 10;

    readonly List<NSWindow> outlines = [];
    readonly NSPanel bar;
    readonly NSButton primary;
    readonly NSButton secondary;
    readonly NSTextField time;
    readonly RecordingControlsLocalized l;
    NSTimer? clock;
    DateTimeOffset started;
    RecordingControlsState state = RecordingControlsState.Ready;
    bool closed;

    /// <param name="frame">What's recorded, from the primary display's top-left, in points; null to show the bar alone.</param>
    /// <param name="l">The bar's words.</param>
    public RecordingControls(CGRect? frame, RecordingControlsLocalized l)
    {
        this.l = l;
        if (frame is { } outlined)
        {
            foreach (var screen in NSScreen.Screens)
            {
                var local = CaptureOverlay.ToLocal(outlined, screen);
                if (local.IntersectsWith(new CGRect(CGPoint.Empty, screen.Frame.Size)))
                    this.outlines.Add(new OutlineWindow(screen, local));
            }
        }

        this.bar = new NSPanel(this.BarFrame(frame), NSWindowStyle.Borderless | NSWindowStyle.NonactivatingPanel, NSBackingStore.Buffered, false)
        {
            IsOpaque = false,
            BackgroundColor = NSColor.Clear,
            HasShadow = true,
            Level = NSWindowLevel.ScreenSaver,
            FloatingPanel = true,
            HidesOnDeactivate = false,
            BecomesKeyOnlyIfNeeded = true,
            CollectionBehavior = NSWindowCollectionBehavior.CanJoinAllSpaces | NSWindowCollectionBehavior.FullScreenAuxiliary | NSWindowCollectionBehavior.Stationary
        };
        this.bar.ReleaseWhenClosed(false);

        var content = new NSView(new CGRect(0, 0, BarWidth, BarHeight)) { WantsLayer = true };
        content.Layer!.BackgroundColor = new CGColor(0.11f, 0.11f, 0.12f, 0.94f);
        content.Layer.CornerRadius = 12;
        content.Layer.BorderColor = new CGColor(1, 1, 1, 0.12f);
        content.Layer.BorderWidth = 1;

        this.primary = new NSButton(new CGRect(8, 8, 110, 28)) { BezelStyle = NSBezelStyle.Rounded, Title = l.Record };
        this.primary.Activated += (_, _) => this.OnPrimary();
        this.secondary = new NSButton(new CGRect(124, 8, 80, 28)) { BezelStyle = NSBezelStyle.Rounded, Title = l.Cancel };
        this.secondary.Activated += (_, _) => this.CancelPressed?.Invoke(this, EventArgs.Empty);
        this.time = NSTextField.CreateLabel("");
        this.time.Frame = new CGRect(206, 12, BarWidth - 214, 20);
        this.time.TextColor = NSColor.White;
        this.time.Font = NSFont.MonospacedDigitSystemFontOfSize(13, NSFontWeight.Medium)!;
        this.time.Alignment = NSTextAlignment.Right;
        content.AddSubview(this.primary);
        content.AddSubview(this.secondary);
        content.AddSubview(this.time);
        this.bar.ContentView = content;

        foreach (var outline in this.outlines)
            outline.OrderFrontRegardless();
        this.bar.OrderFrontRegardless();
        this.Apply();
    }

    public event EventHandler? StartPressed;

    public event EventHandler? StopPressed;

    public event EventHandler? CancelPressed;

    public void Show(RecordingControlsState state, int countdown = 0) => OnMain(() =>
    {
        if (this.closed)
            return;
        if (state == RecordingControlsState.Recording && this.state != RecordingControlsState.Recording)
            this.started = DateTimeOffset.UtcNow;
        this.state = state;
        this.Apply(countdown);
    });

    public void Close() => OnMain(() =>
    {
        if (this.closed)
            return;
        this.closed = true;
        this.clock?.Invalidate();
        this.clock = null;
        this.bar.OrderOut(null);
        this.bar.Close();
        foreach (var outline in this.outlines)
        {
            outline.OrderOut(null);
            outline.Close();
        }
        this.outlines.Clear();
    });

    void OnPrimary()
    {
        if (this.state == RecordingControlsState.Ready)
            this.StartPressed?.Invoke(this, EventArgs.Empty);
        else if (this.state == RecordingControlsState.Recording)
            this.StopPressed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The buttons and time for the state now; red outline while recording, blue before.</summary>
    void Apply(int countdown = 0)
    {
        var (title, enabled) = this.state switch
        {
            RecordingControlsState.Ready => (this.l.Record, true),
            RecordingControlsState.CountingDown => (this.l.StartingInFormat(countdown), false),
            RecordingControlsState.Recording => (this.l.Stop, true),
            _ => (this.l.Saving, false)
        };
        this.primary.Title = title;
        this.primary.Enabled = enabled;
        this.secondary.Hidden = this.state is RecordingControlsState.Recording or RecordingControlsState.Finishing;

        if (this.state == RecordingControlsState.Recording && this.clock == null)
            this.clock = NSTimer.CreateRepeatingScheduledTimer(TimeSpan.FromSeconds(0.5), _ => this.Tick());
        if (this.state != RecordingControlsState.Recording)
        {
            this.clock?.Invalidate();
            this.clock = null;
        }
        this.Tick();

        var recording = this.state == RecordingControlsState.Recording;
        foreach (var outline in this.outlines.OfType<OutlineWindow>())
            outline.SetRecording(recording);
    }

    void Tick()
    {
        var elapsed = DateTimeOffset.UtcNow - this.started;
        this.time.StringValue = this.state == RecordingControlsState.Recording ? $"{(int)elapsed.TotalMinutes}:{elapsed.Seconds:00}" : "";
    }

    /// <summary>
    /// Under what's recorded, centred; above it when there's no room below; inside its bottom edge when it fills
    /// the display. In AppKit's coordinates, from the bottom-left.
    /// </summary>
    CGRect BarFrame(CGRect? frame)
    {
        var primaryHeight = NSScreen.Screens.FirstOrDefault()?.Frame.Height ?? 0;
        var target = frame ?? new CGRect(0, 0, NSScreen.MainScreen?.Frame.Width ?? 800, primaryHeight);
        var screen = NSScreen.Screens.FirstOrDefault(s => CaptureOverlay.ToLocal(target, s).IntersectsWith(new CGRect(CGPoint.Empty, s.Frame.Size))) ?? NSScreen.MainScreen;
        var visible = screen?.VisibleFrame ?? new CGRect(0, 0, 800, 600);

        // The target's edges in AppKit's coordinates.
        var bottom = primaryHeight - (target.Y + target.Height);
        var top = primaryHeight - target.Y;
        var x = Math.Clamp((double)(target.X + target.Width / 2 - BarWidth / 2), (double)visible.X + Gap, Math.Max((double)visible.X + Gap, (double)visible.Right - BarWidth - Gap));
        var y = bottom - Gap - BarHeight >= visible.Y ? bottom - Gap - BarHeight
            : top + Gap + BarHeight <= visible.Bottom ? top + Gap
            : Math.Max((double)visible.Y + Gap, bottom + Gap);
        return new CGRect(x, y, BarWidth, BarHeight);
    }

    static void OnMain(Action action)
    {
        if (NSThread.IsMain)
            action();
        else
            NSApplication.SharedApplication.InvokeOnMainThread(action);
    }

    /// <summary>A see-through window over one display that draws the outline and lets every click through.</summary>
    sealed class OutlineWindow : NSWindow
    {
        readonly OutlineView view;

        public OutlineWindow(NSScreen screen, CGRect local)
            : base(screen.Frame, NSWindowStyle.Borderless, NSBackingStore.Buffered, false)
        {
            this.IsOpaque = false;
            this.BackgroundColor = NSColor.Clear;
            this.HasShadow = false;
            this.IgnoresMouseEvents = true;
            this.Level = NSWindowLevel.ScreenSaver;
            this.ReleaseWhenClosed(false);
            this.CollectionBehavior = NSWindowCollectionBehavior.CanJoinAllSpaces | NSWindowCollectionBehavior.FullScreenAuxiliary | NSWindowCollectionBehavior.Stationary;
            this.view = new OutlineView(new CGRect(CGPoint.Empty, screen.Frame.Size), local);
            this.ContentView = this.view;
        }

        public void SetRecording(bool recording)
        {
            this.view.Recording = recording;
            this.view.NeedsDisplay = true;
        }
    }

    sealed class OutlineView(CGRect frame, CGRect outline) : NSView(frame)
    {
        public bool Recording { get; set; }

        public override bool IsFlipped => true;

        public override void DrawRect(CGRect dirtyRect)
        {
            using var context = NSGraphicsContext.CurrentContext?.CGContext;
            if (context == null)
                return;
            var color = this.Recording ? new CGColor(1, 0.27f, 0.23f, 0.95f) : new CGColor(0.04f, 0.52f, 1, 0.95f);
            context.SetStrokeColor(color);
            context.SetLineWidth(2);
            context.SetLineDash(0, [6, 4]);
            // Just outside what's recorded, so the outline itself isn't caught at the edges.
            context.StrokeRect(outline.Inset(-2, -2));
        }
    }
}

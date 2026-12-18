using System.Runtime.InteropServices;
using AppKit;
using CoreGraphics;
using Foundation;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// Live captions on a Mac: a borderless, see-through panel over one display, above a slide show's audience window
/// (<c>ScreenSaver + 1</c>) on every Space and over full screen apps, that never takes the mouse or the keyboard
/// (a non-activating panel that ignores the mouse) and shows in shares and recordings. The panel is the captions'
/// region (<see cref="CaptionLayout.Region"/>), so it stays put while the words change; the words and the box behind them
/// are drawn into it with AppKit at the style's font, wrapped and trimmed by <see cref="CaptionLayout"/>.
/// </summary>
/// <remarks>
/// On the display the slide show fills while one runs, else the one Settings picks, the main one when that's not
/// connected; laid out again when displays change (<c>NSApplicationDidChangeScreenParametersNotification</c>).
/// </remarks>
[Singleton]
sealed class MacCaptionOverlay : ICaptionOverlay
{
    NSPanel? panel;
    CaptionView? view;
    CaptionStyle? style;
    string? displayId;
    NSObject? screensObserver;

    public bool IsSupported => true;

    /// <summary>Every screen, the one with the menu bar first, by the notch's ids.</summary>
    public IReadOnlyList<CaptionDisplay> Displays
    {
        get
        {
            IReadOnlyList<CaptionDisplay> found = [];
            void List()
            {
                var screens = NSScreen.Screens;
                var ids = MacPlateWindows.DisplayIds(screens);
                found = screens.Select((s, i) => new CaptionDisplay(ids[i], s.LocalizedName, i == 0)).ToList();
            }
            // AppKit's screens are read only on the main thread.
            if (NSThread.IsMain)
                List();
            else
                NSApplication.SharedApplication.InvokeOnMainThread(List);
            return found;
        }
    }

    public void Show(CaptionStyle style, string? displayId) => OnMain(() =>
    {
        this.style = style;
        this.displayId = displayId;
        var panel = this.panel ?? this.Make();
        this.view!.Apply(style);
        this.Layout();
        this.screensObserver ??= NSNotificationCenter.DefaultCenter.AddObserver(NSApplication.DidChangeScreenParametersNotification, _ => this.Layout());
        panel.OrderFrontRegardless();
    });

    public void Update(IReadOnlyList<string> phrases, string partial) => OnMain(() =>
    {
        if (this.view is not { } view)
            return;
        view.Phrases = phrases;
        view.Partial = partial;
        view.NeedsDisplay = true;
    });

    public void Hide() => OnMain(() =>
    {
        this.style = null;
        this.panel?.OrderOut(null);
        if (this.screensObserver != null)
        {
            NSNotificationCenter.DefaultCenter.RemoveObserver(this.screensObserver);
            this.screensObserver = null;
        }
        if (this.view != null)
        {
            this.view.Phrases = [];
            this.view.Partial = "";
        }
    });

    NSPanel Make()
    {
        var frame = new CGRect(0, 0, 400, 100);
        var panel = new NSPanel(frame, NSWindowStyle.Borderless | NSWindowStyle.NonactivatingPanel, NSBackingStore.Buffered, false)
        {
            IsOpaque = false,
            BackgroundColor = NSColor.Clear,
            HasShadow = false,
            // Above a slide show's audience window, which is at the screen saver's level. No FloatingPanel: setting it
            // puts the level back to floating, under full screen apps.
            Level = NSWindowLevel.ScreenSaver + 1,
            HidesOnDeactivate = false,
            BecomesKeyOnlyIfNeeded = true,
            IgnoresMouseEvents = true,
            // Captions are meant to be seen: in a screen share and a recording too.
            SharingType = NSWindowSharingType.ReadOnly,
            CollectionBehavior = NSWindowCollectionBehavior.CanJoinAllSpaces | NSWindowCollectionBehavior.FullScreenAuxiliary | NSWindowCollectionBehavior.Stationary | NSWindowCollectionBehavior.IgnoresCycle
        };
        panel.ReleaseWhenClosed(false);
        this.view = new CaptionView(frame) { AutoresizingMask = NSViewResizingMask.WidthSizable | NSViewResizingMask.HeightSizable };
        panel.ContentView = this.view;
        this.panel = panel;
        return panel;
    }

    /// <summary>The panel over the captions' region on their display, worked out in points from the display's top left.</summary>
    void Layout()
    {
        if (this.style is not { } style || this.panel is not { } panel || this.view is not { } view)
            return;
        var screens = NSScreen.Screens;
        if (screens.Length == 0)
            return;
        var ids = MacPlateWindows.DisplayIds(screens);
        var index = this.displayId == null ? -1 : Array.IndexOf(ids, this.displayId);
        var frame = screens[index >= 0 ? index : 0].Frame;
        var region = CaptionLayout.Region(style, new CaptionBox(0, 0, frame.Width, frame.Height), view.LineHeight);
        // Counted down from the top in the layout, up from the bottom in AppKit.
        panel.SetFrame(new CGRect(frame.X + region.X, frame.Y + frame.Height - region.Bottom, region.Width, region.Height), true);
        view.NeedsDisplay = true;
    }

    static void OnMain(Action action)
    {
        if (NSThread.IsMain)
            action();
        else
            NSApplication.SharedApplication.BeginInvokeOnMainThread(action);
    }

    /// <summary>
    /// The words and the rounded box behind them, drawn top down (a flipped view) as <see cref="CaptionLayout"/> places
    /// them; with no background, the words carry a shadow so they stand out on any slide.
    /// </summary>
    sealed class CaptionView(CGRect frame) : NSView(frame)
    {
        CaptionStyle? style;
        NSStringAttributes? attributes;
        NSColor? background;
        double textHeight;

        public IReadOnlyList<string> Phrases { get; set; } = [];

        public string Partial { get; set; } = "";

        /// <summary>A line's height at the style's font, with a little room between lines.</summary>
        public double LineHeight { get; private set; } = 40;

        public override bool IsFlipped => true;

        public void Apply(CaptionStyle style)
        {
            this.style = style;
            var font = Font(style);
            this.attributes = new NSStringAttributes
            {
                Font = font,
                ForegroundColor = Colour(style.Text),
                Shadow = style.HasBackground ? null : new NSShadow
                {
                    ShadowColor = NSColor.Black.ColorWithAlphaComponent(0.9f),
                    ShadowOffset = new CGSize(0, -1.5),
                    ShadowBlurRadius = (NFloat)Math.Max(3, style.Size / 10)
                }
            };
            this.background = style.HasBackground ? Colour(style.Background) : null;
            this.textHeight = Math.Ceiling((double)(font.Ascender - font.Descender + font.Leading));
            this.LineHeight = Math.Ceiling(this.textHeight * 1.12);
            this.NeedsDisplay = true;
        }

        double Measure(string text)
        {
            using var measured = new NSAttributedString(text, this.attributes!);
            return Math.Ceiling((double)measured.Size.Width);
        }

        public override void DrawRect(CGRect dirtyRect)
        {
            if (this.style is not { } style || this.attributes == null)
                return;
            var bounds = this.Bounds;
            var region = new CaptionBox(0, 0, bounds.Width, bounds.Height);
            var lines = CaptionLayout.Lines(this.Phrases, this.Partial, CaptionLayout.TextWidth(style, region), style.MaxLines, this.Measure);
            if (lines.Count == 0)
                return;
            var widths = lines.Select(this.Measure).ToList();
            var box = CaptionLayout.Box(style, region, widths, this.LineHeight);
            if (this.background != null)
            {
                this.background.SetFill();
                var radius = (NFloat)style.CornerRadius;
                NSBezierPath.FromRoundedRect(new CGRect(box.X, box.Y, box.Width, box.Height), radius, radius).Fill();
            }
            var lift = (this.LineHeight - this.textHeight) / 2;
            for (var i = 0; i < lines.Count; i++)
            {
                using var line = new NSAttributedString(lines[i], this.attributes);
                line.DrawAtPoint(new CGPoint(CaptionLayout.LineX(style, box, widths[i]), CaptionLayout.LineY(style, box, i, this.LineHeight) + lift));
            }
        }

        /// <summary>The style's font at its size: the system's own, or the family named, made bold when asked.</summary>
        static NSFont Font(CaptionStyle style)
        {
            var size = (NFloat)style.Size;
            if (style.FamilyName is not { } family || NSFont.FromFontName(family, size) is not { } named)
                return NSFont.SystemFontOfSize(size, style.Bold ? NSFontWeight.Bold : NSFontWeight.Medium)!;
            return style.Bold ? NSFontManager.SharedFontManager.ConvertFont(named, NSFontTraitMask.Bold) ?? named : named;
        }

        static NSColor Colour(uint argb) => NSColor.FromSrgb(
            (NFloat)((argb >> 16 & 0xFF) / 255.0),
            (NFloat)((argb >> 8 & 0xFF) / 255.0),
            (NFloat)((argb & 0xFF) / 255.0),
            (NFloat)((argb >> 24 & 0xFF) / 255.0));
    }
}

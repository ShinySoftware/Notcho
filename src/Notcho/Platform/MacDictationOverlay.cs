using System.Runtime.InteropServices;
using AppKit;
using CoreGraphics;
using Foundation;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// Dictation's pill: a frosted, rounded panel near the bottom of the screen the pointer is on, over everything (full
/// screen apps too, on every Space). A symbol for what it's doing, a meter that moves with your voice while listening,
/// and the words, cut from the front so the newest stay in view. It never becomes key and ignores the mouse, so typing
/// and clicking carry on in the app in front, where the words go.
/// </summary>
[Singleton]
sealed class MacDictationOverlay : IDictationOverlay
{
    const double Height = 44;
    const double SymbolSize = 18;
    const double MeterWidth = 34;
    const double Padding = 16;
    const double Spacing = 10;
    const double MinWidth = 180;
    const double MaxWidth = 620;
    /// <summary>
    /// How far above the bottom of the usable area (the Dock's top) it sits: clear of the plate at its largest (80 high,
    /// with its margin), so the words are never under it.
    /// </summary>
    const double Lift = 140;

    NSPanel? panel;
    NSImageView? symbol;
    LevelMeter? meter;
    NSTextField? words;
    DictationOverlayMode? mode;
    bool visible;

    public void Show(DictationOverlayMode mode, string text, bool handsFree) => OnMain(() =>
    {
        var panel = this.panel ?? this.Make();
        if (this.mode != mode || mode == DictationOverlayMode.Listening)
            this.symbol!.Image = Symbol(SymbolName(mode, handsFree), Tint(mode));
        if (this.mode != DictationOverlayMode.Listening && mode == DictationOverlayMode.Listening)
            this.meter!.Clear();
        this.mode = mode;
        this.meter!.Hidden = mode != DictationOverlayMode.Listening;
        this.words!.StringValue = text;
        this.words.TextColor = mode == DictationOverlayMode.Problem ? NSColor.SystemOrange : NSColor.White;

        // A new dictation opens on the screen the pointer is on now; while it's showing it only grows and shrinks in place.
        var appearing = !this.visible;
        this.Layout(panel, appearing);
        if (appearing)
        {
            this.visible = true;
            panel.AlphaValue = 0;
            panel.OrderFrontRegardless();
        }
        NSAnimationContext.RunAnimation(context =>
        {
            context.Duration = 0.15;
            ((NSWindow)panel.Animator).AlphaValue = 1;
        });
    });

    public void Level(double level) => OnMain(() => this.meter?.Push(level));

    public void Hide() => OnMain(() =>
    {
        if (this.panel is not { } panel || !this.visible)
            return;
        this.visible = false;
        this.mode = null;
        NSAnimationContext.RunAnimation(context =>
        {
            context.Duration = 0.2;
            ((NSWindow)panel.Animator).AlphaValue = 0;
        }, () =>
        {
            // Shown again while fading out: it stays.
            if (!this.visible)
                panel.OrderOut(null);
        });
    });

    NSPanel Make()
    {
        var panel = new NSPanel(new CGRect(0, 0, MinWidth, Height), NSWindowStyle.Borderless | NSWindowStyle.NonactivatingPanel, NSBackingStore.Buffered, false)
        {
            IsOpaque = false,
            BackgroundColor = NSColor.Clear,
            HasShadow = true,
            // No FloatingPanel: setting it puts the level back to floating, under full screen apps.
            Level = NSWindowLevel.ScreenSaver,
            HidesOnDeactivate = false,
            BecomesKeyOnlyIfNeeded = true,
            IgnoresMouseEvents = true,
            Appearance = NSAppearance.GetAppearance(NSAppearance.NameDarkAqua),
            CollectionBehavior = NSWindowCollectionBehavior.CanJoinAllSpaces | NSWindowCollectionBehavior.FullScreenAuxiliary | NSWindowCollectionBehavior.Stationary | NSWindowCollectionBehavior.IgnoresCycle
        };
        panel.ReleaseWhenClosed(false);

        var frost = new NSVisualEffectView(new CGRect(0, 0, MinWidth, Height))
        {
            Material = NSVisualEffectMaterial.HudWindow,
            BlendingMode = NSVisualEffectBlendingMode.BehindWindow,
            State = NSVisualEffectState.Active,
            WantsLayer = true,
            AutoresizingMask = NSViewResizingMask.WidthSizable | NSViewResizingMask.HeightSizable
        };
        frost.Layer!.CornerRadius = (NFloat)(Height / 2);
        frost.Layer.MasksToBounds = true;
        frost.Layer.BorderColor = new CGColor(1, 1, 1, 0.14f);
        frost.Layer.BorderWidth = 1;

        this.symbol = new NSImageView(new CGRect(Padding, (Height - SymbolSize) / 2, SymbolSize, SymbolSize)) { ImageScaling = NSImageScale.ProportionallyUpOrDown };
        this.meter = new LevelMeter(new CGRect(0, (Height - 20) / 2, MeterWidth, 20));
        this.words = NSTextField.CreateLabel("");
        this.words.Font = NSFont.SystemFontOfSize(14, NSFontWeight.Medium)!;
        this.words.TextColor = NSColor.White;
        this.words.LineBreakMode = NSLineBreakMode.TruncatingHead;
        this.words.UsesSingleLineMode = true;
        this.words.MaximumNumberOfLines = 1;

        frost.AddSubview(this.symbol);
        frost.AddSubview(this.meter);
        frost.AddSubview(this.words);
        panel.ContentView = frost;
        this.panel = panel;
        return panel;
    }

    /// <summary>As wide as the words need, between the narrowest and widest it gets; centred on its screen.</summary>
    void Layout(NSPanel panel, bool appearing)
    {
        var listening = this.mode == DictationOverlayMode.Listening;
        var lead = Padding + SymbolSize + Spacing + (listening ? MeterWidth + Spacing : 0);
        // The words' own width, not the label's: a label that truncates reports the width it was last given.
        var textWidth = Math.Ceiling((double)this.words!.AttributedStringValue.Size.Width) + 4;
        var width = Math.Clamp(lead + textWidth + Padding, MinWidth, MaxWidth);

        this.meter!.SetFrameOrigin(new CGPoint(Padding + SymbolSize + Spacing, (Height - 20) / 2));
        this.words.Frame = new CGRect(lead, (Height - 20) / 2, width - lead - Padding, 20);

        var screen = appearing ? PointerScreen() : panel.Screen ?? PointerScreen();
        var visible = screen?.VisibleFrame ?? new CGRect(0, 0, 800, 600);
        var x = visible.X + (visible.Width - width) / 2;
        var y = visible.Y + Lift;
        panel.SetFrame(new CGRect(x, y, width, Height), true, !appearing);
    }

    static NSScreen? PointerScreen()
    {
        var pointer = NSEvent.CurrentMouseLocation;
        return NSScreen.Screens.FirstOrDefault(s => s.Frame.Contains(pointer)) ?? NSScreen.MainScreen;
    }

    static string SymbolName(DictationOverlayMode mode, bool handsFree) => mode switch
    {
        DictationOverlayMode.Listening => handsFree ? "mic.circle.fill" : "mic.fill",
        DictationOverlayMode.Working => "waveform",
        DictationOverlayMode.Done => "checkmark.circle.fill",
        _ => "exclamationmark.triangle.fill"
    };

    static NSColor Tint(DictationOverlayMode mode) => mode switch
    {
        DictationOverlayMode.Listening => NSColor.SystemRed,
        DictationOverlayMode.Working => NSColor.SystemTeal,
        DictationOverlayMode.Done => NSColor.SystemGreen,
        _ => NSColor.SystemOrange
    };

    static NSImage? Symbol(string name, NSColor tint)
    {
        using var symbol = NSImage.GetSystemSymbol(name, null);
        if (symbol == null)
            return null;
        using var shape = NSImageSymbolConfiguration.Create((NFloat)SymbolSize, NSFontWeight.Semibold);
        using var colour = NSImageSymbolConfiguration.Create(tint);
        using var config = shape.Create(colour);
        return symbol.GetImage(config);
    }

    static void OnMain(Action action)
    {
        if (NSThread.IsMain)
            action();
        else
            NSApplication.SharedApplication.BeginInvokeOnMainThread(action);
    }

    /// <summary>Bars for the last few levels, newest on the right, so the meter moves with your voice.</summary>
    sealed class LevelMeter : NSView
    {
        const int Bars = 7;
        const double BarWidth = 3;
        readonly double[] levels = new double[Bars];

        public LevelMeter(CGRect frame) : base(frame)
        {
        }

        public void Push(double level)
        {
            Array.Copy(this.levels, 1, this.levels, 0, Bars - 1);
            // Speech rarely gets near full scale: lifted so a normal voice fills most of the bar.
            this.levels[Bars - 1] = Math.Clamp(Math.Sqrt(Math.Max(level, 0)) * 1.3, 0, 1);
            this.NeedsDisplay = true;
        }

        public void Clear()
        {
            Array.Clear(this.levels);
            this.NeedsDisplay = true;
        }

        public override void DrawRect(CGRect dirtyRect)
        {
            var bounds = this.Bounds;
            var gap = (bounds.Width - Bars * BarWidth) / (Bars - 1);
            NSColor.SystemRed.SetFill();
            for (var i = 0; i < Bars; i++)
            {
                var height = BarWidth + this.levels[i] * (bounds.Height - BarWidth);
                var rect = new CGRect(i * (BarWidth + gap), (bounds.Height - height) / 2, BarWidth, height);
                NSBezierPath.FromRoundedRect(rect, (NFloat)(BarWidth / 2), (NFloat)(BarWidth / 2)).Fill();
            }
        }
    }
}

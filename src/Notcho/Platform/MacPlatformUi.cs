using System.Runtime.InteropServices;
using AppKit;
using AVFoundation;
using CoreGraphics;
using Foundation;
using Shiny;
using Notcho.Platform;
using Notcho.Views;

namespace Notcho.MacOS;

/// <summary>SF Symbols, AppKit's text metrics, tracking-area hover and Core Graphics pixels.</summary>
[Singleton]
sealed class MacPlatformUi : IPlatformUi
{
    /// <summary>An NSVisualEffectView behind the Border's content: see <see cref="NotchSurfaceHandler"/>.</summary>
    public bool CanFrost => true;

    /// <summary>An NSGlassEffectView behind the Border's content, from macOS 26: see <see cref="NotchSurfaceHandler"/>.</summary>
    public bool CanLiquidGlass => OperatingSystem.IsMacOSVersionAtLeast(26);

    /// <summary>System Settings ▸ Accessibility ▸ Display ▸ Reduce motion.</summary>
    public bool PrefersReducedMotion => AppKit.NSWorkspace.SharedWorkspace.AccessibilityDisplayShouldReduceMotion;

    /// <summary>An SF Symbol drawn into a PNG: no icon assets ship with the app.</summary>
    public ImageSource? Symbol(string name, double size, Color ink, bool multicolor, bool bold)
        => RenderSymbol(name, size, ink, multicolor, bold) is { } png ? ImageSource.FromStream(() => new MemoryStream(png)) : null;

    /// <summary>An SF Symbol drawn with a palette, every layer at full strength: the first in ink, the rest in fill.</summary>
    public ImageSource? PaletteSymbol(string name, double size, Color ink, Color fill, bool bold)
        => RenderSymbol(name, size, ink, false, bold, fill) is { } png ? ImageSource.FromStream(() => new MemoryStream(png)) : null;

    public double TextWidth(string text, double fontSize, bool bold)
    {
        var font = bold ? NSFont.BoldSystemFontOfSize((nfloat)fontSize) : NSFont.SystemFontOfSize((nfloat)fontSize);
        using var measured = new NSAttributedString(text, new NSStringAttributes { Font = font });
        return measured.Size.Width;
    }

    /// <summary>
    /// A tracking area of our own on the native view, not a PointerGestureRecognizer: the AppKit head only
    /// forwards pointer events from its container views (a Border's view isn't one), and only in the key
    /// window, which the notch never is (dotnet/maui-labs#744).
    /// </summary>
    // ---------------------------------------------------------------------------------------------
    // Typing in the panel
    // ---------------------------------------------------------------------------------------------

    [DllImport("/usr/lib/libobjc.dylib")]
    static extern IntPtr class_getMethodImplementation(IntPtr cls, IntPtr name);

    [DllImport("/usr/lib/libobjc.dylib")]
    static extern IntPtr class_replaceMethod(IntPtr cls, IntPtr name, IntPtr imp, string types);

    /// <summary>The notch windows allowed the keyboard now, by handle.</summary>
    static readonly HashSet<IntPtr> typingWindows = [];
    /// <summary>What each window class answered before, by class, for every window not in <see cref="typingWindows"/>.</summary>
    static readonly Dictionary<IntPtr, IntPtr> canBecomeKey = [];
    /// <summary>
    /// The window each view allowed typing in, and its resign observer, by view: a view switching typing off from
    /// Unloaded or Dispose may no longer have a window to find it by.
    /// </summary>
    static readonly Dictionary<View, (NSWindow Window, NSObject Observer)> typingViews = [];
    /// <summary>Notcho was in front before typing began: when it ends, it doesn't step back for anyone.</summary>
    static bool wasActive;

    public bool CanTypeInPanel => true;

    [DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
    static extern IntPtr CFPreferencesCopyAppValue(IntPtr key, IntPtr applicationId);

    [DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
    [return: MarshalAs(UnmanagedType.I1)]
    static extern bool CFPreferencesAppSynchronize(IntPtr applicationId);

    /// <summary>
    /// The Keyboard pane's Dictation switch, which macOS keeps as "Dictation Enabled" in the assistant's settings:
    /// written when it's turned on, so missing means it never has been.
    /// </summary>
    public bool? IsDictationOff
    {
        get
        {
            using var domain = new NSString("com.apple.assistant.support");
            using var key = new NSString("Dictation Enabled");
            CFPreferencesAppSynchronize(domain.Handle);
            var value = CFPreferencesCopyAppValue(key.Handle, domain.Handle);
            if (value == IntPtr.Zero)
                return true;
            using var number = ObjCRuntime.Runtime.GetNSObject<NSNumber>(value, owns: true);
            return number == null ? null : !number.BoolValue;
        }
    }

    public bool CanOpenDictationSettings => true;

    public void OpenDictationSettings()
    {
        var url = NSUrl.FromString("x-apple.systempreferences:com.apple.Keyboard-Settings.extension");
        if (url != null)
            NSWorkspace.SharedWorkspace.OpenUrl(url);
    }

    /// <summary>
    /// A borderless window never becomes the key window, which is what keeps the notch from taking focus. For
    /// the window holding a text box, and only while it's allowed, the class's answer is overridden to yes; every
    /// other window of the class (and this one, otherwise) keeps the answer it had.
    /// </summary>
    public void AllowTyping(View view, bool allow, Action? lost = null)
    {
        if (allow)
        {
            if (view.Window?.Handler?.PlatformView is not NSWindow window)
                return;
            var handle = window.Handle.Handle;
            OverrideCanBecomeKey(window.Class.Handle);
            if (typingWindows.Add(handle))
                wasActive = NSApplication.SharedApplication.Active;
            if (typingViews.Remove(view, out var old))
                old.Observer.Dispose();
            typingViews[view] = (window, NSWindow.Notifications.ObserveDidResignKey(window, (_, _) => lost?.Invoke()));
            // Moved to another window: the one before keeps the keyboard only for views still in it.
            if (old.Window is { } before && before.Handle.Handle != handle)
                EndTyping(before);
            return;
        }

        if (!typingViews.Remove(view, out var entry))
            return;
        entry.Observer.Dispose();
        EndTyping(entry.Window);
    }

    /// <summary>Focus alone only picks the box within its window: the window has to be made the key one, and Notcho brought forward to be sent keys.</summary>
    public void TakeKeyboard(View textBox)
    {
        if (textBox.Window?.Handler?.PlatformView is not NSWindow window)
            return;
        NSApplication.SharedApplication.ActivateIgnoringOtherApps(true);
        window.MakeKeyAndOrderFront(null);
        textBox.Focus();
    }

    /// <summary>The window goes back to never being key, once no view in it is still allowed typing.</summary>
    static void EndTyping(NSWindow window)
    {
        var handle = window.Handle.Handle;
        var stillTyping = typingViews.Values.Any(v => v.Window.Handle.Handle == handle);
        if (stillTyping || !typingWindows.Remove(handle))
            return;
        if (window.IsKeyWindow)
            window.ResignKeyWindow();
        // Typing over: the app that was in front gets the keyboard back, unless Notcho was in front itself.
        if (!wasActive && NSApplication.SharedApplication.Active && NSApplication.SharedApplication.KeyWindow is not { IsVisible: true })
            NSApplication.SharedApplication.Deactivate();
    }

    static void OverrideCanBecomeKey(IntPtr cls)
    {
        if (canBecomeKey.ContainsKey(cls))
            return;
        var selector = ObjCRuntime.Selector.GetHandle("canBecomeKeyWindow");
        canBecomeKey[cls] = class_getMethodImplementation(cls, selector);
        unsafe
        {
            delegate* unmanaged<IntPtr, IntPtr, byte> answer = &CanBecomeKeyWindow;
            class_replaceMethod(cls, selector, (IntPtr)answer, "B@:");
        }
    }

    [UnmanagedCallersOnly]
    static unsafe byte CanBecomeKeyWindow(IntPtr self, IntPtr selector)
    {
        if (typingWindows.Contains(self))
            return 1;
        // The class's own answer from before, found by walking up from this window's class.
        var original = canBecomeKey.FirstOrDefault(c => IsKindOf(self, c.Key)).Value;
        return original == IntPtr.Zero ? (byte)0 : ((delegate* unmanaged<IntPtr, IntPtr, byte>)original)(self, selector);
    }

    [DllImport("/usr/lib/libobjc.dylib")]
    static extern IntPtr object_getClass(IntPtr obj);

    [DllImport("/usr/lib/libobjc.dylib")]
    static extern IntPtr class_getSuperclass(IntPtr cls);

    static bool IsKindOf(IntPtr obj, IntPtr cls)
    {
        for (var c = object_getClass(obj); c != IntPtr.Zero; c = class_getSuperclass(c))
        {
            if (c == cls)
                return true;
        }
        return false;
    }

    /// <summary>The views keys are reported for, held weakly so a tab that's gone isn't kept by its keys.</summary>
    readonly List<(WeakReference<View> View, Func<string, bool> Key)> keyViews = [];
    NSObject? keyMonitor;

    /// <summary>
    /// One local monitor for every view, as for scrolls: a key goes to the view in the key window that asked, while it's
    /// on screen. Named with its modifiers, as the teleprompter screen's keys are.
    /// </summary>
    public void TrackKeys(View view, Func<string, bool> key)
    {
        this.keyViews.Add((new WeakReference<View>(view), key));
        this.keyMonitor ??= NSEvent.AddLocalMonitorForEventsMatchingMask(NSEventMask.KeyDown, this.OnKey);
    }

    NSEvent OnKey(NSEvent e)
    {
        // Typed into a text box (the menu's search, over the Teleprompter): the box's, whoever else is listening.
        if (e.Window?.FirstResponder is NSTextView { Editable: true })
            return e;
        this.keyViews.RemoveAll(r => !r.View.TryGetTarget(out _));
        var to = this.keyViews.FirstOrDefault(r => IsIn(r.View, e.Window));
        if (to.Key == null)
            return e;
        return MacShowWindows.ModifiedKeyName(e) is { } name && to.Key(name) ? null! : e;
    }

    /// <summary>Whether the view is on screen in that window.</summary>
    static bool IsIn(WeakReference<View> reference, NSWindow? window)
        => window != null && reference.TryGetTarget(out var view) && view.Handler?.PlatformView is NSView { Hidden: false } native && native.Window == window;

    /// <summary>
    /// Turned over through the view's layer: a sublayer transform, scaled about the middle (an AppKit layer's anchor is
    /// its corner, which MAUI's scale turns it about, out of sight).
    /// </summary>
    public void Flip(View view, bool horizontal, bool vertical)
    {
        if (view.Handler?.PlatformView is not NSView native)
            return;
        native.WantsLayer = true;
        if (native.Layer is not { } layer)
            return;
        var bounds = native.Bounds;
        var turn = CoreAnimation.CATransform3D.MakeTranslation(bounds.Width / 2, bounds.Height / 2, 0)
            .Scale(horizontal ? -1 : 1, vertical ? -1 : 1, 1)
            .Translate(-bounds.Width / 2, -bounds.Height / 2, 0);
        layer.SublayerTransform = turn;
    }

    public bool CanHideFromCapture => true;

    /// <summary>
    /// The window's sharing type: none keeps it out of the window server's captures (screenshots, the older capture APIs).
    /// ScreenCaptureKit on recent macOS may capture it anyway, which is why Settings says "where the system allows".
    /// </summary>
    /// <remarks>The window is remembered when hidden: by the time the view unloads, it may have left it.</remarks>
    public void HideFromCapture(View view, bool hide)
    {
        var window = view.Handler?.PlatformView is NSView { Window: { } now } ? now : null;
        if (window == null && !hide && this.hiddenWindows.TryGetValue(view, out var was))
            window = was;
        if (window == null)
            return;
        if (hide)
            this.hiddenWindows.AddOrUpdate(view, window);
        else
            this.hiddenWindows.Remove(view);
        window.SharingType = hide ? NSWindowSharingType.None : NSWindowSharingType.ReadOnly;
    }

    readonly System.Runtime.CompilerServices.ConditionalWeakTable<View, NSWindow> hiddenWindows = new();

    /// <summary>AppKit's screen coordinates count up from the bottom; turned over so down is positive.</summary>
    public double? PointerY() => -AppKit.NSEvent.CurrentMouseLocation.Y;

    /// <summary>
    /// A legacy scroller takes its width out of the scroll view's, but MAUI lays the content out at the whole of it;
    /// an overlay one floats over the content and takes nothing.
    /// </summary>
    public double ScrollBarRoom => AppKit.NSScroller.PreferredScrollerStyle == AppKit.NSScrollerStyle.Legacy
        ? AppKit.NSScroller.GetScrollerWidth(AppKit.NSControlSize.Regular, AppKit.NSScrollerStyle.Legacy)
        : 0;

    public void TrackHover(View view, Action<bool> changed)
    {
        // Captured by the view's HandlerChanged handler, so it lives as long as the view: a tracking area
        // doesn't retain its owner.
        var tracker = new HoverTracker(changed);
        view.HandlerChanged += (_, _) =>
        {
            if (view.Handler?.PlatformView is NSView native)
                native.AddTrackingArea(new NSTrackingArea(
                    CGRect.Empty,
                    NSTrackingAreaOptions.MouseEnteredAndExited | NSTrackingAreaOptions.MouseMoved |
                    NSTrackingAreaOptions.ActiveAlways | NSTrackingAreaOptions.InVisibleRect,
                    tracker,
                    null));
        };
    }

    /// <summary>The views a scroll is reported for, held weakly so a deck grid that's gone isn't kept by its dials.</summary>
    readonly List<(WeakReference<View> View, Action<double> Scrolled)> scrollViews = [];
    NSObject? scrollMonitor;

    /// <summary>
    /// One local monitor for every view, rather than a view of our own: the notch's window is never key, and AppKit still
    /// sends it scrolls (to the window under the pointer), which the monitor sees first and takes for the view under it.
    /// </summary>
    public void TrackScroll(View view, Action<double> scrolled)
    {
        this.scrollViews.Add((new WeakReference<View>(view), scrolled));
        this.scrollMonitor ??= NSEvent.AddLocalMonitorForEventsMatchingMask(NSEventMask.ScrollWheel, this.OnScroll);
    }

    NSEvent OnScroll(NSEvent e)
    {
        this.scrollViews.RemoveAll(r => !r.View.TryGetTarget(out _));
        var over = this.scrollViews.FirstOrDefault(r => IsOver(r.View, e));
        if (over.Scrolled == null)
            return e;

        // The bigger of the two ways, forward being the page moving down or right: AppKit's deltas are the way the
        // content moves, already turned round for natural scrolling.
        var dy = e.HasPreciseScrollingDeltas ? e.ScrollingDeltaY / PointerTools.PointsPerNotch : e.ScrollingDeltaY;
        var dx = e.HasPreciseScrollingDeltas ? e.ScrollingDeltaX / PointerTools.PointsPerNotch : e.ScrollingDeltaX;
        var notches = Math.Abs(dx) > Math.Abs(dy) ? -dx : -dy;
        if (notches != 0)
            over.Scrolled(notches);
        // Null swallows it: the binding says otherwise, but AppKit takes nil to mean the event is handled.
        return null!;
    }

    /// <summary>Whether the event's pointer is inside the view, in the view's own window.</summary>
    static bool IsOver(WeakReference<View> reference, NSEvent e)
    {
        if (!reference.TryGetTarget(out var view) || view.Handler?.PlatformView is not NSView native || native.Window == null || native.Window != e.Window || native.Hidden)
            return false;
        var point = native.ConvertPointFromView(e.LocationInWindow, null);
        return native.Bounds.Contains(point);
    }

    public byte[]? Pixels(byte[] encoded, int size)
    {
        using var data = NSData.FromArray(encoded);
        using var image = new NSImage(data);
        var rect = new CGRect(0, 0, image.Size.Width, image.Size.Height);
        using var cg = image.AsCGImage(ref rect, null, null);
        if (cg == null)
            return null;

        var pixels = new byte[size * size * 4];
        using var space = CGColorSpace.CreateDeviceRGB();
        using var context = new CGBitmapContext(pixels, size, size, 8, size * 4, space, CGImageAlphaInfo.PremultipliedLast);
        context.InterpolationQuality = CGInterpolationQuality.Medium;
        context.DrawImage(new CGRect(0, 0, size, size), cg);
        return pixels;
    }

    /// <summary>
    /// Mirrors the camera's own preview layer, through its capture connection. Flipping the view instead
    /// moved the preview out of sight: an AppKit layer scales around its corner, not its centre. The
    /// session starts (and a camera switch rebuilds the connection) on the camera's queue, a moment
    /// later, so this keeps checking for a while and mirrors whatever connection is there.
    /// </summary>
    public void MirrorCamera(View camera)
    {
        var until = DateTime.UtcNow.AddSeconds(4);
        void Apply()
        {
            if (camera.Handler?.PlatformView is NSView native &&
                native.Layer?.Sublayers?.OfType<AVCaptureVideoPreviewLayer>().FirstOrDefault()?.Connection is { SupportsVideoMirroring: true } connection &&
                !(connection.VideoMirrored && !connection.AutomaticallyAdjustsVideoMirroring))
            {
                connection.AutomaticallyAdjustsVideoMirroring = false;
                connection.VideoMirrored = true;
            }

            if (DateTime.UtcNow < until && camera.Handler != null)
                camera.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(250), Apply);
        }
        camera.Dispatcher.Dispatch(Apply);
    }

    /// <summary>The Finder icon.</summary>
    public byte[]? FileIcon(string path, int size)
    {
        // Disposed rather than left to the GC: a tray rebuild renders a dozen of these, and the
        // managed wrappers are too small for the GC to hurry over the native images behind them.
        using var icon = NSWorkspace.SharedWorkspace.IconForFile(path);
        icon.Size = new CGSize(size, size);
        var rect = new CGRect(0, 0, size, size);
        using var cg = icon.AsCGImage(ref rect, null, null);
        if (cg == null)
            return null;

        using var rep = new NSBitmapImageRep(cg);
        return rep.RepresentationUsingTypeProperties(NSBitmapImageFileType.Png)?.ToArray();
    }

    /// <param name="fill">
    /// Draws with a palette instead, every layer at full strength: the first layer in <paramref name="ink"/> and the
    /// rest in this.
    /// </param>
    static byte[]? RenderSymbol(string name, double size, Color ink, bool multicolor, bool bold, Color? fill = null)
    {
        using var symbol = NSImage.GetSystemSymbol(name, null);
        if (symbol == null)
            return null;

        using var shape = NSImageSymbolConfiguration.Create((NFloat)size, bold ? NSFontWeight.Bold : NSFontWeight.Semibold);
        // Hierarchical rather than one flat colour: a two-layer symbol (an arrow in a circle) keeps its
        // inner shape, drawn at full strength over a fainter outer one.
        using var colour = fill != null
            ? NSImageSymbolConfiguration.Create([Srgb(ink), Srgb(fill)])
            : multicolor
                ? NSImageSymbolConfiguration.Create()
                : NSImageSymbolConfiguration.Create(Srgb(ink));
        using var config = shape.Create(colour);
        using var image = symbol.GetImage(config);
        if (image == null)
            return null;

        // Twice the points, for Retina; the Image view shows it at the box size.
        const int scale = 2;
        var box = Ui.SymbolBox(size);
        var pixels = (nint)(box * scale);
        using var rep = new NSBitmapImageRep(IntPtr.Zero, pixels, pixels, 8, 4, true, false, NSColorSpace.DeviceRGB, 0, 0);
        rep.Size = new CGSize(box, box);

        var fit = Math.Min(1, box / Math.Max(image.Size.Width, image.Size.Height));
        var w = image.Size.Width * fit;
        var h = image.Size.Height * fit;

        NSGraphicsContext.GlobalSaveGraphicsState();
        try
        {
            NSGraphicsContext.CurrentContext = NSGraphicsContext.FromBitmap(rep);
            image.Draw(new CGRect((box - w) / 2, (box - h) / 2, w, h));
            NSGraphicsContext.CurrentContext?.FlushGraphics();
        }
        finally
        {
            NSGraphicsContext.GlobalRestoreGraphicsState();
        }

        using var data = rep.RepresentationUsingTypeProperties(NSBitmapImageFileType.Png);
        return data?.ToArray();
    }

    static NSColor Srgb(Color c) => NSColor.FromSrgb((NFloat)c.Red, (NFloat)c.Green, (NFloat)c.Blue, (NFloat)c.Alpha);
}

/// <summary>
/// Receives a tracking area's enter and exit. Moves count as being over too: a view built under a pointer
/// that is already there gets no enter, which is every rebuild after a click.
/// </summary>
sealed class HoverTracker(Action<bool> changed) : NSResponder
{
    bool over;

    public override void MouseEntered(NSEvent theEvent) => this.Set(true);

    public override void MouseExited(NSEvent theEvent) => this.Set(false);

    public override void MouseMoved(NSEvent theEvent) => this.Set(true);

    void Set(bool value)
    {
        if (value == this.over)
            return;
        this.over = value;
        changed(value);
    }
}

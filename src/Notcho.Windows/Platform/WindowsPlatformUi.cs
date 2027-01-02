using System.Collections.Concurrent;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.Maui.Platform;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Runtime.InteropServices.WindowsRuntime;
using Shiny;
using Notcho.Platform;
using global::Windows.Graphics.Imaging;
using global::Windows.Storage;
using global::Windows.Storage.FileProperties;
using global::Windows.Storage.Streams;
using UISize = global::Windows.Foundation.Size;

namespace Notcho.Windows;

/// <summary>
/// Segoe Fluent Icons for the SF Symbol names, a WinUI TextBlock for measuring, the platform view's own
/// pointer events for hover, and Windows.Graphics.Imaging for pixels and file icons.
/// </summary>
[Singleton]
sealed class WindowsPlatformUi : IPlatformUi
{
    const uint WDA_NONE = 0x00;
    const uint WDA_EXCLUDEFROMCAPTURE = 0x11;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool SetWindowDisplayAffinity(IntPtr window, uint affinity);

    /// <summary>SPI_GETCLIENTAREAANIMATION: Settings ▸ Accessibility ▸ Visual effects ▸ Animation effects.</summary>
    const uint SpiGetClientAreaAnimation = 0x1042;

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    static extern bool SystemParametersInfo(uint action, uint param, out int value, uint winIni);

    public bool PrefersReducedMotion => SystemParametersInfo(SpiGetClientAreaAnimation, 0, out var on, 0) && on == 0;

    /// <summary>The notch's window takes the keyboard while a box in it may be typed in, and gives it back after: see <see cref="PanelKeyboard"/>.</summary>
    public bool CanTypeInPanel => true;

    public void AllowTyping(View view, bool allow, Action? lost = null) => PanelKeyboard.Allow(view, allow, lost);

    /// <summary>Focus alone only picks the box within its window: the window is brought forward too, where Windows allows it.</summary>
    public void TakeKeyboard(View textBox) => PanelKeyboard.Take(textBox);

    /// <summary>Keys in the view's window while it's in front, through a keyboard hook on the UI thread: see <see cref="TrackedKeys"/>.</summary>
    public void TrackKeys(View view, Func<string, bool> key) => TrackedKeys.Track(view, key);

    public bool CanHideFromCapture => true;

    /// <summary>
    /// Left out of captures the way the edge light is (<c>WDA_EXCLUDEFROMCAPTURE</c>): the teleprompter's window shows
    /// black, or not at all, in a share or a recording. The window is remembered when hidden: by the time the view
    /// unloads, it may have left it.
    /// </summary>
    public void HideFromCapture(View view, bool hide)
    {
        var window = view.Window?.Handler?.PlatformView is Microsoft.UI.Xaml.Window native ? WinRT.Interop.WindowNative.GetWindowHandle(native) : IntPtr.Zero;
        if (window == IntPtr.Zero && !hide && this.hiddenWindows.TryGetValue(view, out var was))
            window = was.Handle;
        if (window == IntPtr.Zero)
            return;
        if (hide)
            this.hiddenWindows.AddOrUpdate(view, new HiddenWindow(window));
        else
            this.hiddenWindows.Remove(view);
        SetWindowDisplayAffinity(window, hide ? WDA_EXCLUDEFROMCAPTURE : WDA_NONE);
    }

    /// <summary>A window handle kept against the view that hid it.</summary>
    sealed record HiddenWindow(IntPtr Handle);

    readonly System.Runtime.CompilerServices.ConditionalWeakTable<View, HiddenWindow> hiddenWindows = new();

    /// <summary>Segoe Fluent Icons ships with Windows 11; Windows 10 has MDL2, which shares the code points used here.</summary>
    static readonly string IconFont = Environment.OSVersion.Version.Build >= 22000 ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";

    static readonly Color Sun = Color.FromArgb("#FFD60A");
    static readonly Color Moon = Color.FromArgb("#E5E5EA");
    static readonly Color Rain = Color.FromArgb("#64D2FF");
    static readonly Color Cloud = Color.FromArgb("#D1D1D6");

    /// <summary>
    /// The icons drawn so far, as PNGs. Drawing one makes the window wait, and Settings asks for every icon on a page (and in
    /// its sidebar) again each time it changes page.
    /// </summary>
    static readonly ConcurrentDictionary<(string Glyph, double Size, global::Windows.UI.Color Color, bool Bold, double Scale), byte[]> Drawn = new();

    /// <summary>Started over at this many, far more than Notcho shows, so colours that keep changing can't fill the memory.</summary>
    const int MaxDrawn = 1000;

    /// <summary>
    /// The glyph drawn here with Win2D into a PNG the size of the symbol's box, at the screen's scale, ink centred -
    /// as the Linux head does with its icons. Not a FontImageSource: in an unpackaged app MAUI's Windows
    /// FontImageSourceService takes a system font's name for a file path (new Uri("Segoe Fluent Icons").LocalPath,
    /// which throws), so every one fails and draws nothing; it also renders at 1x, blurry on a HiDPI screen.
    /// </summary>
    public ImageSource? Symbol(string name, double size, Color ink, bool multicolor, bool bold)
    {
        if (!SymbolGlyphs.Map.TryGetValue(name, out var glyph))
            return null;

        var scale = Math.Max(1, PointerInterop.GetDpiForSystem() / 96.0);
        var box = (float)Math.Ceiling(Notcho.Views.Ui.SymbolBox(size) * scale);
        var color = (multicolor ? Tint(name) : ink).ToWindowsColor();

        var key = (glyph, size, color, bold, scale);
        if (Drawn.TryGetValue(key, out var drawn))
            return ImageSource.FromStream(() => new MemoryStream(drawn));

        var png = Run(async () =>
        {
            var device = CanvasDevice.GetSharedDevice();
            using var format = new CanvasTextFormat
            {
                FontFamily = IconFont,
                FontSize = (float)(size * scale),
                FontWeight = bold ? Microsoft.UI.Text.FontWeights.Bold : Microsoft.UI.Text.FontWeights.Normal,
                WordWrapping = CanvasWordWrapping.NoWrap
            };
            using var layout = new CanvasTextLayout(device, glyph, format, 0, 0);
            var bounds = layout.DrawBounds;

            using var target = new CanvasRenderTarget(device, box, box, 96);
            using (var session = target.CreateDrawingSession())
            {
                session.Clear(Microsoft.UI.Colors.Transparent);
                session.DrawTextLayout(layout, (float)((box - bounds.Width) / 2 - bounds.X), (float)((box - bounds.Height) / 2 - bounds.Y), color);
            }

            using var stream = new InMemoryRandomAccessStream();
            await target.SaveAsync(stream, CanvasBitmapFileFormat.Png);
            var bytes = new byte[stream.Size];
            stream.Seek(0);
            await stream.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None);
            return bytes;
        });

        if (png == null)
            return null;
        if (Drawn.Count >= MaxDrawn)
            Drawn.Clear();
        Drawn[key] = png;
        return ImageSource.FromStream(() => new MemoryStream(png));
    }

    /// <summary>
    /// The font has no colour layers, so a multicolour (weather) symbol gets the colour of what it mostly shows.
    /// </summary>
    static Color Tint(string name) =>
        name.Contains("rain") || name.Contains("drizzle") || name.Contains("snow") || name.Contains("sleet") || name.Contains("hail") ? Rain
        : name.Contains("sun") || name.Contains("bolt") ? Sun
        : name.Contains("moon") ? Moon
        : Cloud;

    public double TextWidth(string text, double fontSize, bool bold)
    {
        var block = new TextBlock
        {
            Text = text,
            FontSize = fontSize,
            FontWeight = bold ? Microsoft.UI.Text.FontWeights.Bold : Microsoft.UI.Text.FontWeights.Normal
        };
        block.Measure(new UISize(double.PositiveInfinity, double.PositiveInfinity));
        return block.DesiredSize.Width;
    }

    /// <summary>The native element's own pointer events: they fire whether or not the notch window has focus.</summary>
    /// <summary>The cursor in physical pixels, scaled to points by the system's DPI.</summary>
    public double? PointerY() => PointerInterop.GetCursorPos(out var point) ? point.Y * 96.0 / Math.Max(96, PointerInterop.GetDpiForSystem()) : null;

    public void TrackHover(View view, Action<bool> changed)
    {
        UIElement? attached = null;
        void Entered(object _, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e) => changed(true);
        void Exited(object _, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e) => changed(false);

        view.HandlerChanged += (_, _) =>
        {
            if (attached != null)
            {
                attached.PointerEntered -= Entered;
                attached.PointerExited -= Exited;
                attached = null;
            }
            if (view.Handler?.PlatformView is UIElement element)
            {
                element.PointerEntered += Entered;
                element.PointerExited += Exited;
                attached = element;
            }
        };
    }

    /// <summary>
    /// The native element's own wheel events, as for hover: a notch of a wheel is 120, and a precision touchpad sends
    /// smaller amounts as it goes. Marked handled, so nothing behind the view scrolls too.
    /// </summary>
    public void TrackScroll(View view, Action<double> scrolled)
    {
        UIElement? attached = null;
        void Wheel(object _, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
        {
            if (attached == null)
                return;
            var properties = e.GetCurrentPoint(attached).Properties;
            var notches = properties.MouseWheelDelta / 120.0;
            // A wheel turned away from you scrolls up (back); a tilt or a sideways swipe right scrolls right (forward).
            scrolled(properties.IsHorizontalMouseWheel ? notches : -notches);
            e.Handled = true;
        }

        view.HandlerChanged += (_, _) =>
        {
            if (attached != null)
            {
                attached.PointerWheelChanged -= Wheel;
                attached = null;
            }
            if (view.Handler?.PlatformView is UIElement element)
            {
                element.PointerWheelChanged += Wheel;
                attached = element;
            }
        };
    }

    public byte[]? Pixels(byte[] encoded, int size) => Run(async () =>
    {
        using var stream = new InMemoryRandomAccessStream();
        await stream.WriteAsync(encoded.AsBuffer());
        stream.Seek(0);

        var decoder = await BitmapDecoder.CreateAsync(stream);
        var data = await decoder.GetPixelDataAsync(
            BitmapPixelFormat.Rgba8,
            BitmapAlphaMode.Premultiplied,
            new BitmapTransform { ScaledWidth = (uint)size, ScaledHeight = (uint)size, InterpolationMode = BitmapInterpolationMode.Linear },
            ExifOrientationMode.IgnoreExifOrientation,
            ColorManagementMode.DoNotColorManage
        );
        return data.DetachPixelData();
    });

    /// <summary>The shell's icon for the file - what File Explorer shows for it - re-encoded as PNG.</summary>
    public byte[]? FileIcon(string path, int size) => Run(async () =>
    {
        IStorageItemProperties item = Directory.Exists(path)
            ? await StorageFolder.GetFolderFromPathAsync(path)
            : await StorageFile.GetFileFromPathAsync(path);
        using var thumbnail = await item.GetThumbnailAsync(ThumbnailMode.SingleItem, (uint)size, ThumbnailOptions.UseCurrentScale);
        if (thumbnail == null)
            return null;

        var decoder = await BitmapDecoder.CreateAsync(thumbnail);
        using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
        using var png = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, png);
        encoder.SetSoftwareBitmap(bitmap);
        await encoder.FlushAsync();

        var bytes = new byte[png.Size];
        png.Seek(0);
        await png.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None);
        return bytes;
    });

    /// <summary>
    /// The interface is synchronous and its callers are on the UI thread, so the WinRT work runs on the
    /// pool and is waited for there - awaiting it on the UI thread and blocking would deadlock.
    /// </summary>
    static byte[]? Run(Func<Task<byte[]?>> work)
    {
        try
        {
            return Task.Run(work).GetAwaiter().GetResult();
        }
        catch
        {
            return null;
        }
    }
}

/// <summary>The cursor's place on screen, for dragging the panel's height.</summary>
static partial class PointerInterop
{
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    public struct CursorPoint
    {
        public int X;
        public int Y;
    }

    [System.Runtime.InteropServices.LibraryImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    public static partial bool GetCursorPos(out CursorPoint point);

    [System.Runtime.InteropServices.LibraryImport("user32.dll")]
    public static partial uint GetDpiForSystem();
}

using System.Runtime.InteropServices;
using Notcho.Platform;
using SkiaSharp;

namespace Notcho.Linux;

/// <summary>
/// The side notches' windows with GTK on X11 (XWayland included): each lip a plain GTK window the size of its area, a pill
/// drawn in it with SkiaSharp as the edge light's glow is, every click going through it, never given the focus and kept
/// above everything on every workspace; the shelf's MAUI window made frameless, kept above app windows on every workspace,
/// placed with the X server's own move and kept from the keyboard as the notch's window is (<see cref="PanelKeyboard"/>).
/// The pointer, its buttons and a full-screen window in front are asked of the X server on a connection of its own.
/// </summary>
/// <remarks>
/// Registered only on X11 (see MauiProgram): Wayland lets no app place a window or keep one over the others. Points are
/// GTK's, the desktop's logical pixels; the X server's are those times GDK's one scale (whole numbers on X11).
/// </remarks>
sealed partial class LinuxSideWindows : ISideWindows
{
    const string CssClass = "notcho-side";
    const string Css = "window.notcho-side, window.notcho-side > * { background: transparent; box-shadow: none; }";
    const int IdlePriority = 200;
    /// <summary>How long after a map the window manager may still have moved it, when it's put back.</summary>
    const uint ReplaceAfterMs = 120;

    readonly Dictionary<string, Lip> lips = [];
    readonly Dictionary<Gtk.Window, Rect> frames = [];
    bool cssAdded;

    public IReadOnlyList<SideDisplay> Displays() => X11Desktop.Monitors().Select(m => Describe(m.Monitor, m.Primary)).ToList();

    /// <summary>A monitor as a side knows it: its work area, and the edge a dock holds, the left or right one the work area leaves a strip of.</summary>
    static SideDisplay Describe(Gdk.Monitor monitor, bool primary)
    {
        var (frame, usable) = X11Desktop.Areas(monitor);
        NotchSide? dock = usable.Left > frame.Left + 1 ? NotchSide.Left : usable.Right < frame.Right - 1 ? NotchSide.Right : null;
        var id = X11Desktop.IdOf(monitor);
        return new SideDisplay(id, monitor.GetModel() ?? id, frame, usable, primary, dock);
    }

    public Point PointerPosition => X11Desktop.Pointer();

    public bool IsButtonDown => X11Desktop.IsButtonDown();

    public bool IsFullScreen(SideDisplay display) => X11Desktop.IsFullScreen(display.Frame);

    public void ShowLips(IReadOnlyList<SideLip> shown)
    {
        var keys = shown.Select(l => l.Key).ToHashSet();
        foreach (var gone in this.lips.Keys.Where(k => !keys.Contains(k)).ToList())
        {
            this.lips[gone].Dispose();
            this.lips.Remove(gone);
        }
        if (shown.Count > 0 && Gdk.Display.GetDefault() is { } display)
            this.AddCss(display);
        foreach (var lip in shown)
        {
            if (!this.lips.TryGetValue(lip.Key, out var window))
            {
                window = new Lip();
                this.lips[lip.Key] = window;
            }
            window.Show(lip);
        }
    }

    public void Configure(Window window)
    {
        if (window.Handler?.PlatformView is not Gtk.Window native)
            return;
        native.SetDecorated(false);
        native.SetResizable(false);
        native.AddCssClass(CssClass);
        if (Gdk.Display.GetDefault() is { } display)
            this.AddCss(display);
        PanelKeyboard.KeepFromKeyboard(native);
        native.OnRealize += (_, _) => X11.NoFocusOnMap(native);
        native.OnMap += (_, _) =>
        {
            X11.Layer(native, true);
            this.PutBack(native);
        };
        if (native.GetRealized())
            X11.NoFocusOnMap(native);
        if (native.GetMapped())
        {
            X11.Layer(native, true);
            this.PutBack(native);
        }
    }

    /// <summary>Where the window was put, again once it's mapped and a moment later, as the window manager places a new window itself.</summary>
    void PutBack(Gtk.Window native)
    {
        if (!this.frames.TryGetValue(native, out var frame))
            return;
        X11Desktop.MoveResize(native, frame);
        GLib.Functions.TimeoutAdd(IdlePriority, ReplaceAfterMs, () =>
        {
            if (native.GetMapped() && this.frames.TryGetValue(native, out var still))
                X11Desktop.MoveResize(native, still);
            return false;
        });
    }

    public void SetFrame(Window window, Rect frame)
    {
        if (window.Handler?.PlatformView is not Gtk.Window native)
            return;
        this.frames[native] = frame;
        native.SetDefaultSize((int)Math.Ceiling(frame.Width), (int)Math.Ceiling(frame.Height));
        if (native.GetMapped())
            X11Desktop.MoveResize(native, frame);
    }

    public void SetVisible(Window window, bool visible)
    {
        if (window.Handler?.PlatformView is not Gtk.Window native || native.GetVisible() == visible)
            return;
        // Shown rather than presented: presenting asks for the focus.
        native.SetVisible(visible);
    }

    void AddCss(Gdk.Display display)
    {
        if (this.cssAdded)
            return;
        this.cssAdded = true;
        var provider = Gtk.CssProvider.New();
        provider.LoadFromString(Css);
        Gtk.StyleContext.AddProviderForDisplay(display, provider, 800);
    }

    /// <summary>One lip's window and the picture its pill is drawn in, drawn again only when the lip changes.</summary>
    sealed class Lip : IDisposable
    {
        readonly Gtk.Window window;
        readonly Gtk.Picture picture;
        Gdk.MemoryTexture? texture;
        SideLip? drawn;

        public Lip()
        {
            this.picture = Gtk.Picture.New();
            this.picture.SetContentFit(Gtk.ContentFit.Fill);
            this.picture.SetCanShrink(true);
            this.picture.SetCanTarget(false);

            this.window = Gtk.Window.New();
            this.window.SetTitle("Notcho side");
            this.window.SetDecorated(false);
            this.window.SetResizable(false);
            this.window.SetFocusable(false);
            this.window.SetCanTarget(false);
            this.window.AddCssClass(CssClass);
            this.window.SetChild(this.picture);
            this.window.Realize();
            X11.NoFocusOnMap(this.window);
            ClickThrough(this.window);
            this.window.OnMap += (_, _) =>
            {
                ClickThrough(this.window);
                X11.KeepAbove(this.window);
                if (this.drawn is { } lip)
                    Place(lip);
            };
        }

        public void Show(SideLip lip)
        {
            if (lip == this.drawn && this.window.GetVisible())
                return;
            var moved = this.drawn?.Area != lip.Area;
            this.drawn = lip;
            this.Render(lip);
            if (moved)
            {
                this.window.SetDefaultSize((int)Math.Ceiling(lip.Area.Width), (int)Math.Ceiling(lip.Area.Height));
                this.Place(lip);
            }
            if (!this.window.GetVisible())
                this.window.SetVisible(true);
        }

        void Place(SideLip lip)
        {
            if (this.window.GetMapped() || this.window.GetRealized())
                X11Desktop.MoveResize(this.window, lip.Area);
        }

        /// <summary>The pill in its colour, rounded at its ends, in the window's pixels; the rest of the window clear.</summary>
        unsafe void Render(SideLip lip)
        {
            var scale = X11Desktop.Scale();
            var width = Math.Max(1, (int)Math.Ceiling(lip.Area.Width * scale));
            var height = Math.Max(1, (int)Math.Ceiling(lip.Area.Height * scale));
            var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
            var pixels = new byte[info.BytesSize];
            fixed (byte* bits = pixels)
            {
                using var surface = SKSurface.Create(info, (IntPtr)bits, info.RowBytes)
                    ?? throw new InvalidOperationException("No surface for a side's lip");
                var canvas = surface.Canvas;
                canvas.Clear(SKColors.Transparent);
                var pill = new SKRect(
                    (float)((lip.Pill.X - lip.Area.X) * scale), (float)((lip.Pill.Y - lip.Area.Y) * scale),
                    (float)((lip.Pill.Right - lip.Area.X) * scale), (float)((lip.Pill.Bottom - lip.Area.Y) * scale));
                var radius = Math.Min(pill.Width, pill.Height) / 2;
                using var paint = new SKPaint
                {
                    Color = new SKColor((byte)(lip.Red * 255), (byte)(lip.Green * 255), (byte)(lip.Blue * 255), (byte)(Math.Clamp(lip.Opacity, 0, 1) * 255)),
                    IsAntialias = true
                };
                canvas.DrawRoundRect(pill, radius, radius, paint);
                canvas.Flush();
            }
            using var bytes = GLib.Bytes.New(pixels);
            var texture = Gdk.MemoryTexture.New(width, height, Gdk.MemoryFormat.B8g8r8a8Premultiplied, bytes, (nuint)info.RowBytes);
            this.picture.SetPaintable(texture);
            this.texture?.Dispose();
            this.texture = texture;
        }

        public void Dispose()
        {
            this.window.Destroy();
            this.texture?.Dispose();
            this.texture = null;
        }

        /// <summary>An empty input region: every click goes to whatever is underneath.</summary>
        static void ClickThrough(Gtk.Window window)
        {
            var surface = window.GetSurface()?.Handle.DangerousGetHandle() ?? IntPtr.Zero;
            if (surface == IntPtr.Zero)
                return;
            var region = cairo_region_create();
            if (region == IntPtr.Zero)
                return;
            gdk_surface_set_input_region(surface, region);
            cairo_region_destroy(region);
        }
    }

    [LibraryImport("libgtk-4.so.1")]
    private static partial void gdk_surface_set_input_region(IntPtr surface, IntPtr region);

    [LibraryImport("libcairo.so.2")]
    private static partial IntPtr cairo_region_create();

    [LibraryImport("libcairo.so.2")]
    private static partial void cairo_region_destroy(IntPtr region);
}

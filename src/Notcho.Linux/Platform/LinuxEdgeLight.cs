using System.Runtime.InteropServices;
using Notcho.Platform;
using SkiaSharp;

namespace Notcho.Linux;

/// <summary>
/// The edge light on X11: an undecorated, full screen window over each monitor it's on, transparent but for a band
/// round the edges in the light's colour, blurred so it falls off softly towards the middle (drawn as the Windows head
/// draws it). Every click goes through it, it isn't given the focus, and the window manager is asked to keep it above
/// everything, on every workspace and out of the taskbar and pager.
/// </summary>
/// <remarks>
/// Registered only off Wayland (see MauiProgram): Wayland lets no app keep a click-through window over the others, so
/// there the head has no light and the chip hides it. Plain GTK windows rather than MAUI ones: there's nothing in them
/// but a picture, and a MAUI window would be one of the app's windows, with its lifecycle and its place in
/// Application.Windows. A monitor plugged in or taken away lays the windows out again.
/// </remarks>
sealed class LinuxEdgeLight : IEdgeLight
{
    const string CssClass = "notcho-edge-light";
    const string Css = "window.notcho-edge-light, window.notcho-edge-light > * { background: transparent; box-shadow: none; }";
    const int IdlePriority = 200;

    readonly List<Glow> glows = [];
    EdgeLightLook? look;
    Gio.ListModel? monitors;
    bool cssAdded;

    public void Show(EdgeLightLook look) => Post(() =>
    {
        this.look = look.Clamped();
        this.Layout(false);
    });

    public void Hide() => Post(() =>
    {
        this.look = null;
        this.Layout(false);
    });

    /// <summary>On GTK's main thread, which is the only one GTK can be used from.</summary>
    static void Post(Action action) => GLib.Functions.IdleAdd(IdlePriority, () =>
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            // Thrown in a GLib callback it would take the app down: the light just doesn't change.
            System.Diagnostics.Debug.WriteLine($"Edge light: {ex}");
        }
        return false;
    });

    /// <summary>
    /// A window for each monitor the light is on, drawn to the look; hidden while it's off. The same monitors as before
    /// keep their windows (and their drawn glow) and are only drawn again when the look changes, so a look change doesn't
    /// flicker and turning the light on again draws nothing new.
    /// </summary>
    void Layout(bool monitorsChanged)
    {
        var display = Gdk.Display.GetDefault();
        if (this.look is not { } look || display == null)
        {
            // Off: the windows are only hidden, to be shown again as they are; a monitor change while off lets them go,
            // as they may cover monitors that are no longer there.
            if (monitorsChanged || display == null)
                this.Clear();
            else
                this.glows.ForEach(g => g.Hide());
            return;
        }

        this.WatchMonitors(display);
        var on = Monitors(display, look.AllDisplays);
        var same = !monitorsChanged && on.Count == this.glows.Count && on.Zip(this.glows).All(p => p.First.Handle.DangerousGetHandle() == p.Second.Monitor);
        if (!same)
        {
            this.Clear();
            this.AddCss(display);
            this.glows.AddRange(on.Select(m => new Glow(m, () => Post(() => this.Layout(true)))));
        }
        foreach (var glow in this.glows)
            glow.Show(look);
    }

    void Clear()
    {
        foreach (var glow in this.glows)
            glow.Dispose();
        this.glows.Clear();
    }

    void WatchMonitors(Gdk.Display display)
    {
        if (this.monitors != null)
            return;
        // Kept so the handler stays connected for as long as the light is around.
        this.monitors = display.GetMonitors();
        this.monitors.OnItemsChanged += (_, _) => Post(() => this.Layout(true));
    }

    /// <summary>Every monitor, or only the main one: xrandr's primary, or the first where there's none.</summary>
    static List<Gdk.Monitor> Monitors(Gdk.Display display, bool all)
    {
        var list = display.GetMonitors();
        var monitors = Enumerable.Range(0, (int)list.GetNItems())
            .Select(i => list.GetObject((uint)i))
            .OfType<Gdk.Monitor>()
            .ToList();
        if (all)
            return monitors;
        var primary = X11.PrimaryMonitor(display);
        var main = monitors.FirstOrDefault(m => m.Handle.DangerousGetHandle() == primary) ?? monitors.FirstOrDefault();
        return main == null ? [] : [main];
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

    /// <summary>A window covering one monitor, and the picture its glow is drawn in.</summary>
    sealed class Glow : IDisposable
    {
        readonly Gdk.Monitor monitor;
        readonly GObject.SignalHandler<GObject.Object, GObject.Object.NotifySignalArgs> resized;
        readonly Gtk.Window window;
        readonly Gtk.Picture picture;
        readonly int width;
        readonly int height;
        readonly int scale;
        Gdk.MemoryTexture? texture;
        // The monitor's pixels, kept for the next look: a full screen at 4K is ~33MB, which would otherwise be a new
        // large object heap array every time the look changed.
        byte[]? pixels;
        EdgeLightLook? drawn;

        /// <param name="moved">Called when the monitor changes size or scale: the light is laid out again.</param>
        public Glow(Gdk.Monitor monitor, Action moved)
        {
            this.monitor = monitor;
            this.Monitor = monitor.Handle.DangerousGetHandle();
            this.resized = (_, args) =>
            {
                var name = args.Pspec.GetName();
                if (name is "geometry" or "scale-factor")
                    moved();
            };
            monitor.OnNotify += this.resized;
            monitor.GetGeometry(out var bounds);
            this.width = Math.Max(1, bounds.Width);
            this.height = Math.Max(1, bounds.Height);
            // GDK on X11 scales by whole numbers only.
            this.scale = Math.Max(1, monitor.GetScaleFactor());

            this.picture = Gtk.Picture.New();
            this.picture.SetContentFit(Gtk.ContentFit.Fill);
            this.picture.SetCanShrink(true);
            this.picture.SetCanTarget(false);

            this.window = Gtk.Window.New();
            this.window.SetTitle("Notcho edge light");
            this.window.SetDecorated(false);
            this.window.SetResizable(false);
            this.window.SetFocusable(false);
            this.window.SetCanTarget(false);
            this.window.AddCssClass(CssClass);
            this.window.SetDefaultSize(this.width, this.height);
            this.window.SetChild(this.picture);
            this.window.FullscreenOnMonitor(monitor);

            // Realized first so the surface exists to be told it's click-through and not to take the focus before the
            // window manager sees it. The window manager's states are asked for once it's mapped, as it only takes
            // them for a mapped window.
            this.window.Realize();
            X11.NoFocusOnMap(this.window);
            ClickThrough(this.window);
            this.window.OnMap += (_, _) =>
            {
                ClickThrough(this.window);
                X11.KeepAbove(this.window);
            };
        }

        /// <summary>The GdkMonitor it covers, to tell whether a new layout still has it.</summary>
        public IntPtr Monitor { get; }

        /// <summary>Drawn to the look when it's changed since last time, and shown.</summary>
        public void Show(EdgeLightLook look)
        {
            if (look != this.drawn)
                this.Render(look);
            this.drawn = look;
            // Shown rather than presented: presenting asks for the focus.
            if (!this.window.GetVisible())
                this.window.SetVisible(true);
        }

        public void Hide() => this.window.SetVisible(false);

        /// <summary>
        /// The band round the edges, blurred: a solid band a little under half the width, its outer edge past the monitor's
        /// so only the inner edge goes soft, and its inner corners rounded as a ring light's are. Drawn at the monitor's
        /// pixels and handed to the picture, which shows it at the window's size.
        /// </summary>
        unsafe void Render(EdgeLightLook look)
        {
            var pixelWidth = this.width * this.scale;
            var pixelHeight = this.height * this.scale;
            var info = new SKImageInfo(pixelWidth, pixelHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
            // The size is the monitor's, fixed for this glow, so one buffer does for every look.
            var pixels = this.pixels ??= new byte[info.BytesSize];
            fixed (byte* bits = pixels)
            {
                using var surface = SKSurface.Create(info, (IntPtr)bits, info.RowBytes)
                    ?? throw new InvalidOperationException("No surface for the edge light");
                var canvas = surface.Canvas;
                canvas.Clear(SKColors.Transparent);

                var reach = (float)(look.Width * this.scale);
                var solid = reach * 0.45f;
                var inner = new SKRect(solid, solid, pixelWidth - solid, pixelHeight - solid);
                var radius = Math.Min(reach, Math.Min(inner.Width, inner.Height) / 2);
                using var builder = new SKPathBuilder { FillType = SKPathFillType.EvenOdd };
                builder.AddRect(new SKRect(-reach * 2, -reach * 2, pixelWidth + reach * 2, pixelHeight + reach * 2));
                builder.AddRoundRect(new SKRoundRect(inner, radius, radius));
                using var path = builder.Detach();

                var (red, green, blue) = look.Colour;
                using var paint = new SKPaint
                {
                    Color = new SKColor((byte)(red * 255), (byte)(green * 255), (byte)(blue * 255), (byte)(look.Brightness * 255)),
                    IsAntialias = true,
                    MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, reach * 0.3f)
                };
                canvas.DrawPath(path, paint);
                canvas.Flush();
            }

            // GLib takes its own copy, so the array is free to be drawn in again once the texture's made.
            using var bytes = GLib.Bytes.New(pixels);
            var texture = Gdk.MemoryTexture.New(pixelWidth, pixelHeight, Gdk.MemoryFormat.B8g8r8a8Premultiplied, bytes, (nuint)info.RowBytes);
            this.picture.SetPaintable(texture);
            // The picture holds its own reference now; the old texture is let go of.
            this.texture?.Dispose();
            this.texture = texture;
        }

        public void Dispose()
        {
            this.monitor.OnNotify -= this.resized;
            this.window.Destroy();
            this.texture?.Dispose();
            this.texture = null;
            this.pixels = null;
        }

        /// <summary>
        /// An empty input region: the pointer goes to whatever is underneath. Not targeting the widgets only stops GTK
        /// handing events round inside the window; the X server would still give it the clicks.
        /// </summary>
        static void ClickThrough(Gtk.Window window)
        {
            var surface = window.GetSurface()?.Handle.DangerousGetHandle() ?? IntPtr.Zero;
            if (surface == IntPtr.Zero)
                return;
            var region = Native.cairo_region_create();
            if (region == IntPtr.Zero)
                return;
            Native.gdk_surface_set_input_region(surface, region);
            Native.cairo_region_destroy(region);
        }
    }

    static class Native
    {
        [DllImport("libgtk-4.so.1")]
        public static extern void gdk_surface_set_input_region(IntPtr surface, IntPtr region);

        [DllImport("libcairo.so.2")]
        public static extern IntPtr cairo_region_create();

        [DllImport("libcairo.so.2")]
        public static extern void cairo_region_destroy(IntPtr region);
    }
}

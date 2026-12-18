using System.Runtime.InteropServices;
using Notcho.Platform;
using SkiaSharp;

namespace Notcho.Linux;

/// <summary>
/// The screen's decorations on X11: an undecorated, click-through window for each decorated edge of each monitor, only
/// as deep as its pieces, drawn with SkiaSharp from pictures made once and handed to a picture as a texture; drawn again
/// only as often as its pieces change (a chase at each step, a twinkle eight times a second, a steady string never).
/// Kept above other windows, or below them on the desktop, on every workspace and out of the taskbar and pager.
/// </summary>
/// <remarks>
/// Nothing falls here (<see cref="CanFall"/> is false) and there are no celebrations (<see cref="IScreenDecor.CanCelebrate"/>
/// is left false): with no compositor to move pieces for us, falling snow or confetti would mean drawing the whole screen
/// over and over, which is just what the decorations mustn't cost. Registered only off Wayland,
/// as the edge light is. Plain GTK windows, placed by X; a monitor plugged in or taken away lays them out again.
/// </remarks>
sealed class LinuxScreenDecor : IScreenDecor
{
    const string CssClass = "notcho-decor";
    const string Css = "window.notcho-decor, window.notcho-decor > * { background: transparent; box-shadow: none; }";
    const int IdlePriority = 200;

    readonly List<Strip> strips = [];
    readonly Dictionary<DecorImage, SKImage> pictures = new(ReferenceEqualityComparer.Instance);
    readonly long started = Environment.TickCount64;
    DecorScene? scene;
    Gio.ListModel? monitors;
    uint timer;
    bool cssAdded;

    public bool CanFall => false;

    /// <summary>
    /// Every monitor, the main one first, by connector (<c>HDMI-1</c>) as the notch gives them. Read where Settings
    /// asks, on GTK's thread.
    /// </summary>
    public IReadOnlyList<DecorDisplay> Displays
    {
        get
        {
            if (Gdk.Display.GetDefault() is not { } display)
                return [];
            var primary = Primary(display, AllMonitors(display));
            return AllMonitors(display)
                .Select(m => new DecorDisplay(Id(m), Name(m), m == primary))
                .OrderByDescending(d => d.IsPrimary)
                .ToList();
        }
    }

    static string Id(Gdk.Monitor monitor) => monitor.GetConnector() ?? "";

    static string Name(Gdk.Monitor monitor)
        => monitor.GetDescription() is { Length: > 0 } description ? description
            : monitor.GetModel() is { Length: > 0 } model ? model
            : Id(monitor);

    public void Show(DecorScene scene) => Post(() =>
    {
        this.scene = scene;
        this.Layout();
    });

    public void Hide() => Post(() =>
    {
        this.scene = null;
        this.Layout();
    });

    static void Post(Action action) => GLib.Functions.IdleAdd(IdlePriority, () =>
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            // Thrown in a GLib callback it would take the app down: the decorations just don't change.
            System.Diagnostics.Debug.WriteLine($"Decorations: {ex}");
        }
        return false;
    });

    void Layout()
    {
        this.Clear();
        var display = Gdk.Display.GetDefault();
        if (this.scene is not { } scene || display == null)
            return;

        this.WatchMonitors(display);
        this.AddCss(display);
        foreach (var monitor in Monitors(display, scene))
        {
            monitor.GetGeometry(out var area);
            var scale = Math.Max(1, monitor.GetScaleFactor());
            foreach (var strip in DecorLayout.Strips(scene, area.Width, area.Height))
                this.strips.Add(new Strip(this, strip, area.X, area.Y, scale, scene.OverWindows));
        }
        var used = this.strips.SelectMany(s => s.Images).ToHashSet(ReferenceEqualityComparer.Instance);
        foreach (var gone in this.pictures.Keys.Where(k => !used.Contains(k)).ToList())
        {
            this.pictures[gone].Dispose();
            this.pictures.Remove(gone);
        }

        var seconds = this.Seconds;
        foreach (var strip in this.strips)
            strip.Render(seconds);
        if (scene.StripInterval(64) is { } every && this.strips.Any(s => s.Moves))
        {
            this.timer = GLib.Functions.TimeoutAdd(IdlePriority, (uint)Math.Max(40, every.TotalMilliseconds), () =>
            {
                var now = this.Seconds;
                foreach (var strip in this.strips.Where(s => s.Moves))
                    strip.Render(now);
                return true;
            });
        }
    }

    double Seconds => (Environment.TickCount64 - this.started) / 1000.0;

    void Clear()
    {
        if (this.timer != 0)
            GLib.Functions.SourceRemove(this.timer);
        this.timer = 0;
        foreach (var strip in this.strips)
            strip.Dispose();
        this.strips.Clear();
    }

    SKImage Picture(DecorImage image)
    {
        if (this.pictures.TryGetValue(image, out var made))
            return made;
        var info = new SKImageInfo(image.Width, image.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        made = SKImage.FromPixelCopy(info, MemoryMarshal.AsBytes(image.Pixels.AsSpan()));
        this.pictures[image] = made;
        return made;
    }

    void WatchMonitors(Gdk.Display display)
    {
        if (this.monitors != null)
            return;
        this.monitors = display.GetMonitors();
        this.monitors.OnItemsChanged += (_, _) => Post(this.Layout);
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

    /// <summary>The monitors a scene goes on: those it picked that are connected, or the main one.</summary>
    static IReadOnlyList<Gdk.Monitor> Monitors(Gdk.Display display, DecorScene scene)
    {
        var monitors = AllMonitors(display);
        var primary = Primary(display, monitors);
        return scene.On(monitors, Id, m => m == primary);
    }

    static List<Gdk.Monitor> AllMonitors(Gdk.Display display)
    {
        var list = display.GetMonitors();
        return Enumerable.Range(0, (int)list.GetNItems())
            .Select(i => list.GetObject((uint)i))
            .OfType<Gdk.Monitor>()
            .ToList();
    }

    /// <summary>The main monitor: xrandr's primary, or the first where there's none.</summary>
    static Gdk.Monitor? Primary(Gdk.Display display, List<Gdk.Monitor> monitors)
    {
        var primary = X11.PrimaryMonitor(display);
        return monitors.FirstOrDefault(m => m.Handle.DangerousGetHandle() == primary) ?? monitors.FirstOrDefault();
    }

    /// <summary>One edge of one monitor: a window its size, and the picture its pieces are drawn in.</summary>
    sealed class Strip : IDisposable
    {
        readonly LinuxScreenDecor owner;
        readonly DecorStrip strip;
        readonly int scale;
        readonly Gtk.Window window;
        readonly Gtk.Picture picture;
        readonly byte[] pixels;
        readonly SKImageInfo info;
        Gdk.MemoryTexture? texture;

        public Strip(LinuxScreenDecor owner, DecorStrip strip, int left, int top, int scale, bool above)
        {
            this.owner = owner;
            this.strip = strip;
            this.scale = scale;
            this.Images = strip.Pieces.Select(p => p.Image(scale)).ToList();
            this.Moves = strip.Pieces.Any(p => p.Blink.Kind != DecorBlinkKind.Steady);
            var width = (int)Math.Ceiling(strip.Frame.Width);
            var height = (int)Math.Ceiling(strip.Frame.Height);
            this.info = new SKImageInfo(width * scale, height * scale, SKColorType.Bgra8888, SKAlphaType.Premul);
            this.pixels = new byte[this.info.BytesSize];

            this.picture = Gtk.Picture.New();
            this.picture.SetContentFit(Gtk.ContentFit.Fill);
            this.picture.SetCanShrink(true);
            this.picture.SetCanTarget(false);

            this.window = Gtk.Window.New();
            this.window.SetTitle("Notcho decorations");
            this.window.SetDecorated(false);
            this.window.SetResizable(false);
            this.window.SetFocusable(false);
            this.window.SetCanTarget(false);
            this.window.AddCssClass(CssClass);
            this.window.SetDefaultSize(width, height);
            this.window.SetChild(this.picture);
            this.window.Realize();
            X11.NoFocusOnMap(this.window);
            ClickThrough(this.window);
            var at = new Point(left + strip.Frame.X, top + strip.Frame.Y);
            this.window.OnMap += (_, _) =>
            {
                ClickThrough(this.window);
                if (above)
                {
                    // In the notch's layer, and mapped after it, so on top of it: put back under it.
                    X11.KeepAbove(this.window);
                    if (NotchWindowCorners.Find() is { } notch)
                        X11.StackUnder(this.window, notch);
                }
                else
                    X11.KeepBelow(this.window);
                X11.Move(this.window, at);
            };
            this.window.SetVisible(true);
        }

        public IReadOnlyList<DecorImage> Images { get; }

        public bool Moves { get; }

        public unsafe void Render(double seconds)
        {
            fixed (byte* bits = this.pixels)
            {
                using var surface = SKSurface.Create(this.info, (IntPtr)bits, this.info.RowBytes)
                    ?? throw new InvalidOperationException("No surface for the decorations");
                var canvas = surface.Canvas;
                canvas.Clear(SKColors.Transparent);
                using var paint = new SKPaint();
                for (var i = 0; i < this.strip.Pieces.Count; i++)
                {
                    var piece = this.strip.Pieces[i];
                    paint.Color = SKColors.White.WithAlpha((byte)Math.Round(piece.Blink.OpacityAt(seconds) * 255));
                    canvas.DrawImage(this.owner.Picture(this.Images[i]), (float)Math.Round(piece.X * this.scale), (float)Math.Round(piece.Y * this.scale), paint);
                }
                canvas.Flush();
            }
            // GLib takes its own copy, so the array is drawn in again next time.
            using var bytes = GLib.Bytes.New(this.pixels);
            var texture = Gdk.MemoryTexture.New(this.info.Width, this.info.Height, Gdk.MemoryFormat.B8g8r8a8Premultiplied, bytes, (nuint)this.info.RowBytes);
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

        /// <summary>An empty input region: the pointer goes to whatever is underneath.</summary>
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

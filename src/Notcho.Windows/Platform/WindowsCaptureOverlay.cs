using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Notcho.Platform;
using Notcho.Services;
using SkiaSharp;

namespace Notcho.Windows;

/// <summary>
/// Picking an area to capture, on screen: a borderless, topmost window over each monitor that dims it and turns the
/// pointer into a crosshair. A rectangle is dragged out, its size beside it; Esc or a right click calls it off. For a
/// screenshot the pick is then held, lit through the dimming, until it's clicked to take it (or outside to pick again).
/// The same windows are the colour picker: undimmed, with a loupe of the pixels round the pointer, and a click picks
/// the colour under it.
/// </summary>
/// <remarks>
/// Plain Win32 rather than WinUI: layered windows (<c>WS_EX_LAYERED</c>) drawn with SkiaSharp into a DIB and handed
/// to <c>UpdateLayeredWindow</c>, so the dimming is see-through, on a thread of their own with its own message loop.
/// The thread is per-monitor DPI aware: each window covers its monitor in physical pixels, and what's picked is
/// given back in points (pixels over the monitor's scale) from that monitor's top-left, as <see cref="CaptureRect"/>
/// is. The windows are left out of captures (<c>WDA_EXCLUDEFROMCAPTURE</c>), and nothing is fully transparent, so
/// the clicks on them never fall through to the app below. With the screen frozen (<see cref="WindowsFrozenScreen"/>),
/// each monitor's pixels as they were are drawn under the dimming, so the area is picked on the screen as it was when
/// the screenshot started, and the windows are opaque.
/// </remarks>
static class WindowsCaptureOverlay
{
    // The hints drawn on the overlay, from the capture's own table.
    static readonly WindowsScreenCaptureLocalized L = new(Strings.For<WindowsScreenCapture>());

    /// <summary>An area dragged out on a monitor, in points from its top-left corner.</summary>
    public readonly record struct AreaPick(IntPtr Monitor, CaptureRect Rect);

    /// <param name="frozen">The screen held still to pick on; null to pick on the live screen.</param>
    public static async Task<AreaPick?> PickAreaAsync(WindowsFrozenScreen? frozen, CancellationToken cancellationToken)
    {
        var session = new Session(held: null, frozen: frozen);
        await session.RunAsync(cancellationToken);
        return session.Area;
    }

    /// <summary>Holds a pick on screen, everything else dimmed, until it's clicked (on it to take it, outside to pick again) or Esc.</summary>
    /// <param name="frozen">The screen held still it was picked on, shown behind it; null for the live screen.</param>
    public static async Task<CaptureConfirm> ConfirmAsync(IntPtr monitor, CaptureRect rect, WindowsFrozenScreen? frozen, CancellationToken cancellationToken)
    {
        var session = new Session(held: new AreaPick(monitor, rect), frozen: frozen);
        await session.RunAsync(cancellationToken);
        return session.Confirmation;
    }

    /// <summary>
    /// The colour picker: each monitor's pixels are read as the windows open (before they're shown, so none of them is
    /// in another's), a loupe follows the pointer, and a click gives the colour under it; Esc or a right click, null.
    /// </summary>
    public static async Task<ScreenColour?> PickColourAsync(CancellationToken cancellationToken)
    {
        var session = new Session(held: null, colour: true);
        await session.RunAsync(cancellationToken);
        return session.Colour;
    }

    /// <summary>A monitor's scale: its effective DPI over 96 (1.5 at 150%).</summary>
    public static double Scale(IntPtr monitor)
        => GetDpiForMonitor(monitor, EffectiveDpi, out var dpi, out _) == 0 && dpi > 0 ? dpi / 96.0 : 1;

    /// <summary>One picking: the overlays on every monitor, on their own thread, and what's been picked.</summary>
    sealed class Session(AreaPick? held, bool colour = false, WindowsFrozenScreen? frozen = null)
    {
        /// <summary>The screen held still, drawn under the dimming; null to see the live screen through it.</summary>
        public WindowsFrozenScreen? Frozen { get; } = frozen;

        readonly List<Overlay> overlays = [];
        readonly TaskCompletionSource done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        volatile bool finished;
        IntPtr first;

        /// <summary>The pick held on screen to be clicked; null while picking.</summary>
        public AreaPick? Held { get; } = held;

        /// <summary>Picking a colour rather than an area.</summary>
        public bool PicksColour { get; } = colour;

        public AreaPick? Area { get; private set; }

        /// <summary>The colour clicked, while picking one.</summary>
        public ScreenColour? Colour { get; private set; }

        public void PickColour(ScreenColour picked)
        {
            this.Colour = picked;
            this.Finish();
        }

        /// <summary>What was done with the held pick; Esc leaves it at Cancel.</summary>
        public CaptureConfirm Confirmation { get; private set; } = CaptureConfirm.Cancel;

        /// <summary>The overlay the pointer was last over, which draws the hint beside it.</summary>
        public Overlay? Pointed { get; set; }

        public async Task RunAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var thread = new Thread(this.Loop) { IsBackground = true, Name = "Capture overlay" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            using (cancellationToken.Register(this.Cancel))
                await this.done.Task;
            cancellationToken.ThrowIfCancellationRequested();
        }

        void Loop()
        {
            try
            {
                SetThreadDpiAwarenessContext(PerMonitorAwareV2);
                foreach (var (monitor, bounds) in Monitors())
                    this.overlays.Add(new Overlay(this, monitor, bounds));
                if (this.overlays.Count == 0)
                    return;
                this.first = this.overlays[0].Window;
                foreach (var overlay in this.overlays)
                    overlay.Show();

                // The overlay under the pointer takes the keyboard for Esc; Windows may not let it come to the front,
                // so Esc is also read off the keyboard on a timer.
                GetCursorPos(out var pointer);
                var keyed = this.overlays.FirstOrDefault(o => o.Contains(pointer)) ?? this.overlays[0];
                SetForegroundWindow(keyed.Window);
                SetFocus(keyed.Window);
                SetTimer(this.first, EscapeTimer, 40, IntPtr.Zero);
                keyed.Pointer(pointer.X - keyed.Bounds.Left, pointer.Y - keyed.Bounds.Top);

                while (!this.finished && GetMessage(out var message, IntPtr.Zero, 0, 0) > 0)
                {
                    TranslateMessage(ref message);
                    DispatchMessage(ref message);
                }
            }
            catch (Exception ex)
            {
                // Thrown on this thread it would take the app down: it's the picking that fails instead.
                this.done.TrySetException(ex);
            }
            finally
            {
                if (this.first != IntPtr.Zero)
                    KillTimer(this.first, EscapeTimer);
                foreach (var overlay in this.overlays)
                    overlay.Dispose();
                this.overlays.Clear();
                // Gone from the screen before whatever is captured next.
                DwmFlush();
                this.done.TrySetResult();
            }
        }

        /// <summary>From any thread: ends the picking as if Esc were pressed.</summary>
        void Cancel()
        {
            this.finished = true;
            if (this.first != IntPtr.Zero)
                PostMessage(this.first, WmNull, IntPtr.Zero, IntPtr.Zero);
        }

        /// <summary>On the overlay thread: the loop stops after this message.</summary>
        public void Finish() => this.finished = true;

        public void PickArea(IntPtr monitor, CaptureRect rect)
        {
            this.Area = new AreaPick(monitor, rect);
            this.Finish();
        }

        public void Confirm(bool onIt)
        {
            this.Confirmation = onIt ? CaptureConfirm.Take : CaptureConfirm.Again;
            this.Finish();
        }

        public void Redraw()
        {
            foreach (var overlay in this.overlays)
                overlay.Render();
        }

        public void EscapePolled()
        {
            if ((GetAsyncKeyState(VkEscape) & 0x8000) != 0)
                this.Finish();
        }
    }

    /// <summary>A layered window covering one monitor, and the bitmap it's drawn in.</summary>
    sealed class Overlay : IDisposable
    {
        static readonly ConcurrentDictionary<IntPtr, Overlay> Live = new();
        static readonly WindowProc Procedure = Dispatch;
        static readonly Lazy<string> ClassName = new(Register);
        /// <summary>Made once: the hint is drawn on every redraw.</summary>
        static readonly Lazy<SKTypeface> HintTypeface = new(() => SKTypeface.FromFamilyName("Segoe UI", SKFontStyleWeight.Medium, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright));

        readonly Session session;
        readonly IntPtr monitor;
        readonly double scale;
        readonly int width;
        readonly int height;
        readonly IntPtr memory;
        readonly IntPtr bitmap;
        readonly IntPtr old;
        readonly SKSurface surface;
        /// <summary>The monitor's pixels as the colour picker opened, which it reads and magnifies; null for an area.</summary>
        readonly SKBitmap? frozen;
        readonly SKImage? frozenImage;
        /// <summary>
        /// The monitor as it was when the screen was frozen, drawn under an area's dimming; null over the live screen. An
        /// image over the frozen screen's own pixels, not a copy of them: they're its to let go of, after these windows.
        /// </summary>
        readonly SKImage? backdrop;
        (int X, int Y)? anchor;
        CaptureRect? dragged;
        (int X, int Y)? pointer;
        /// <summary>A redraw is waiting on its timer: pointer moves come far faster than the screen shows them.</summary>
        bool renderPending;

        public Overlay(Session session, IntPtr monitor, Rect bounds)
        {
            this.session = session;
            this.monitor = monitor;
            this.Bounds = bounds;
            this.scale = Scale(monitor);
            this.width = Math.Max(1, bounds.Right - bounds.Left);
            this.height = Math.Max(1, bounds.Bottom - bounds.Top);

            var header = new BitmapInfoHeader
            {
                Size = Marshal.SizeOf<BitmapInfoHeader>(),
                Width = this.width,
                // Negative: rows top to bottom, as Skia draws them.
                Height = -this.height,
                Planes = 1,
                BitCount = 32
            };
            var screen = GetDC(IntPtr.Zero);
            this.memory = CreateCompatibleDC(screen);
            this.bitmap = CreateDIBSection(screen, ref header, 0, out var bits, IntPtr.Zero, 0);
            ReleaseDC(IntPtr.Zero, screen);
            this.old = SelectObject(this.memory, this.bitmap);
            try
            {
                this.surface = SKSurface.Create(new SKImageInfo(this.width, this.height, SKColorType.Bgra8888, SKAlphaType.Premul), bits, this.width * 4)
                    ?? throw new InvalidOperationException("No surface for the capture overlay");
            }
            catch
            {
                // No surface, no overlay: the DC and its monitor-sized bitmap are let go of rather than leaked.
                SelectObject(this.memory, this.old);
                DeleteObject(this.bitmap);
                DeleteDC(this.memory);
                throw;
            }

            if (session.PicksColour)
            {
                // Read now, into the window's own bitmap, before any picker window is on screen.
                var source = GetDC(IntPtr.Zero);
                BitBlt(this.memory, 0, 0, this.width, this.height, source, bounds.Left, bounds.Top, SourceCopy | CaptureBlt);
                ReleaseDC(IntPtr.Zero, source);
                this.frozen = new SKBitmap(new SKImageInfo(this.width, this.height, SKColorType.Bgra8888, SKAlphaType.Opaque));
                unsafe
                {
                    Buffer.MemoryCopy((void*)bits, (void*)this.frozen.GetPixels(), (long)this.width * this.height * 4, (long)this.width * this.height * 4);
                }
                this.frozenImage = SKImage.FromBitmap(this.frozen);
            }

            var still = session.PicksColour ? null : session.Frozen?.Picture(monitor);
            this.backdrop = still?.PeekPixels() is { } pixels ? SKImage.FromPixels(pixels) : null;

            this.Window = CreateWindowEx(ExLayered | ExTopmost | ExToolWindow, ClassName.Value, "Notcho", Popup,
                bounds.Left, bounds.Top, this.width, this.height, IntPtr.Zero, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
            Live[this.Window] = this;
            SetWindowDisplayAffinity(this.Window, ExcludeFromCapture);
            this.Render();
        }

        public IntPtr Window { get; }

        public Rect Bounds { get; }

        public bool Contains(Point p) => p.X >= this.Bounds.Left && p.X < this.Bounds.Right && p.Y >= this.Bounds.Top && p.Y < this.Bounds.Bottom;

        public void Show() => ShowWindow(this.Window, ShowNormal);

        /// <summary>The pointer moved over this overlay, in its pixels: the hint follows it here, and leaves the one it was on.</summary>
        public void Pointer(int x, int y)
        {
            this.pointer = (x, y);
            if (this.session.Pointed is { } last && last != this)
            {
                last.pointer = null;
                last.RenderSoon();
            }
            this.session.Pointed = this;
            this.RenderSoon();
        }

        /// <summary>Redraws within a frame, once however many moves come in the meantime.</summary>
        void RenderSoon()
        {
            if (this.renderPending)
                return;
            this.renderPending = true;
            SetTimer(this.Window, RenderTimer, 16, IntPtr.Zero);
        }

        public void Dispose()
        {
            Live.TryRemove(this.Window, out _);
            DestroyWindow(this.Window);
            this.surface.Dispose();
            this.frozenImage?.Dispose();
            this.backdrop?.Dispose();
            this.frozen?.Dispose();
            SelectObject(this.memory, this.old);
            DeleteObject(this.bitmap);
            DeleteDC(this.memory);
        }

        static string Register()
        {
            const string name = "NotchoCaptureOverlay";
            var info = new WindowClass
            {
                Size = Marshal.SizeOf<WindowClass>(),
                Procedure = Marshal.GetFunctionPointerForDelegate(Procedure),
                Instance = GetModuleHandle(null),
                Cursor = LoadCursor(IntPtr.Zero, CrossCursor),
                ClassName = name
            };
            RegisterClassEx(ref info);
            return name;
        }

        static IntPtr Dispatch(IntPtr window, uint message, IntPtr wParam, IntPtr lParam)
            => Live.TryGetValue(window, out var overlay) && overlay.Handle(message, wParam, lParam) is { } handled
                ? handled
                : DefWindowProc(window, message, wParam, lParam);

        IntPtr? Handle(uint message, IntPtr wParam, IntPtr lParam)
        {
            var x = (short)(lParam.ToInt64() & 0xFFFF);
            var y = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
            switch (message)
            {
                case WmTimer when wParam == EscapeTimer:
                    this.session.EscapePolled();
                    return IntPtr.Zero;

                case WmTimer when wParam == RenderTimer:
                    KillTimer(this.Window, RenderTimer);
                    this.renderPending = false;
                    this.Render();
                    return IntPtr.Zero;

                case WmKeyDown when wParam == VkEscape:
                case WmRButtonDown:
                    this.session.Finish();
                    return IntPtr.Zero;

                case WmMouseMove:
                    if (this.anchor is { } from)
                    {
                        // Captured: the drag stays on the monitor it started on, kept to its edges.
                        var rect = CaptureGeometry.FromDrag(from.X, from.Y, x, y);
                        this.dragged = CaptureGeometry.Clamp(rect, new CaptureRect(0, 0, this.width, this.height));
                    }
                    this.Pointer(x, y);
                    return IntPtr.Zero;

                case WmLButtonDown when this.session.PicksColour:
                    if (this.ColourAt(x, y) is { } colour)
                        this.session.PickColour(colour);
                    return IntPtr.Zero;

                case WmLButtonDown:
                    if (this.session.Held is { } held)
                    {
                        var frame = this.Pixels(held.Rect);
                        this.session.Confirm(held.Monitor == this.monitor && frame.Contains(x, y));
                        return IntPtr.Zero;
                    }
                    SetCapture(this.Window);
                    this.anchor = (x, y);
                    this.dragged = null;
                    return IntPtr.Zero;

                case WmLButtonUp:
                    if (this.anchor == null)
                        return IntPtr.Zero;
                    ReleaseCapture();
                    var picked = this.dragged;
                    this.anchor = null;
                    this.dragged = null;
                    this.Render();
                    // A click without a drag picks nothing; picking goes on.
                    if (picked is { } pixels)
                    {
                        var points = new CaptureRect(pixels.X / this.scale, pixels.Y / this.scale, pixels.Width / this.scale, pixels.Height / this.scale);
                        if (CaptureGeometry.IsArea(points))
                            this.session.PickArea(this.monitor, points);
                    }
                    return IntPtr.Zero;

                case WmMouseActivate:
                    return new IntPtr(MaActivate);

                case WmDpiChanged:
                    // Stays the size of its monitor, in pixels, whatever Windows suggests.
                    return IntPtr.Zero;

                case WmClose:
                    this.session.Finish();
                    return IntPtr.Zero;
            }
            return null;
        }

        /// <summary>A rectangle in points on this monitor, in its pixels.</summary>
        SKRect Pixels(CaptureRect rect)
            => new((float)(rect.X * this.scale), (float)(rect.Y * this.scale), (float)(rect.Right * this.scale), (float)(rect.Bottom * this.scale));

        public void Render()
        {
            var canvas = this.surface.Canvas;
            canvas.Clear(SKColors.Transparent);
            if (this.backdrop is { } still)
                canvas.DrawImage(still, SKRect.Create(still.Width, still.Height), SKRect.Create(this.width, this.height), new SKSamplingOptions(SKFilterMode.Linear));
            if (this.session.PicksColour)
                this.DrawColour(canvas);
            else if (this.session.Held is { } held)
                this.DrawHeld(canvas, held);
            else
                this.DrawArea(canvas);
            canvas.Flush();

            var screen = GetDC(IntPtr.Zero);
            var position = new Point { X = this.Bounds.Left, Y = this.Bounds.Top };
            var size = new Size { Width = this.width, Height = this.height };
            var origin = new Point();
            var blend = new BlendFunction { Operation = AcSrcOver, Alpha = 255, Format = AcSrcAlpha };
            UpdateLayeredWindow(this.Window, screen, ref position, ref size, this.memory, ref origin, 0, ref blend, UlwAlpha);
            ReleaseDC(IntPtr.Zero, screen);
        }

        /// <summary>A pick waiting for its click: lit through the dimming, with what to do beside it.</summary>
        void DrawHeld(SKCanvas canvas, AreaPick held)
        {
            if (held.Monitor != this.monitor)
            {
                Fill(canvas, SKRect.Create(this.width, this.height), new SKColor(0, 0, 0, 89));
                return;
            }
            var frame = this.Pixels(held.Rect);
            Dim(canvas, frame, new SKColor(0, 0, 0, 89));
            Fill(canvas, frame, new SKColor(10, 133, 255, 20));
            var line = (float)(3 * this.scale);
            using var stroke = new SKPaint { Color = new SKColor(10, 133, 255, 242), Style = SKPaintStyle.Stroke, StrokeWidth = line, IsAntialias = true };
            canvas.DrawRect(SKRect.Inflate(frame, -line / 2, -line / 2), stroke);
            this.Pill(canvas, L.ConfirmHintFormat(CaptureGeometry.SizeLabel(held.Rect)), frame.Left + this.Points(10), frame.Top + this.Points(10));
        }

        void DrawArea(SKCanvas canvas)
        {
            var dim = new SKColor(0, 0, 0, 71);
            if (this.dragged is not { } rect)
            {
                Fill(canvas, SKRect.Create(this.width, this.height), dim);
                // Before the drag, a hint beside the pointer of what to do.
                if (this.pointer is { } at)
                    this.Pill(canvas, L.DragHint, at.X + this.Points(14), at.Y + this.Points(18));
                return;
            }

            var cut = SKRect.Create((float)rect.X, (float)rect.Y, (float)rect.Width, (float)rect.Height);
            Dim(canvas, cut, dim);
            Fill(canvas, cut, new SKColor(255, 255, 255, 5));
            var line = (float)Math.Max(1, Math.Round(this.scale));
            using var stroke = new SKPaint { Color = new SKColor(255, 255, 255, 230), Style = SKPaintStyle.Stroke, StrokeWidth = line };
            canvas.DrawRect(SKRect.Inflate(cut, -line / 2, -line / 2), stroke);
            var points = new CaptureRect(rect.X / this.scale, rect.Y / this.scale, rect.Width / this.scale, rect.Height / this.scale);
            this.Pill(canvas, CaptureGeometry.SizeLabel(points), cut.Right + this.Points(8), cut.Bottom + this.Points(8));
        }

        /// <summary>The colour of a pixel of this monitor as the picker opened; null off it.</summary>
        ScreenColour? ColourAt(int x, int y)
        {
            if (this.frozen is not { } pixels)
                return null;
            var (px, py) = ColourLoupe.Pixel(x, y, 1, pixels.Width, pixels.Height);
            var colour = pixels.GetPixel(px, py);
            return new ScreenColour(colour.Red, colour.Green, colour.Blue);
        }

        /// <summary>
        /// The colour picker: a near-invisible wash (clear pixels would let the clicks through), and beside the pointer
        /// the loupe, its pixels magnified with the one under the pointer outlined, and the colour's hex under it.
        /// </summary>
        void DrawColour(SKCanvas canvas)
        {
            Fill(canvas, SKRect.Create(this.width, this.height), new SKColor(0, 0, 0, 3));
            if (this.pointer is not { } at || this.frozenImage is not { } image || this.ColourAt(at.X, at.Y) is not { } colour)
                return;

            var (px, py) = ColourLoupe.Pixel(at.X, at.Y, 1, this.width, this.height);
            var zoom = this.Points(ColourLoupe.Zoom);
            var side = this.Points(ColourLoupe.Side);
            var bounds = new CaptureRect(0, 0, this.width / this.scale, this.height / this.scale);
            var (lx, ly) = ColourLoupe.Place(at.X / this.scale, at.Y / this.scale, ColourLoupe.Side, ColourLoupe.Side + 56, bounds);
            var loupe = SKRect.Create(this.Points(lx), this.Points(ly), side, side);
            var radius = this.Points(12);

            canvas.Save();
            using (var round = new SKRoundRect(loupe, radius))
                canvas.ClipRoundRect(round, antialias: true);
            Fill(canvas, loupe, new SKColor(26, 26, 26));
            var (left, top, right, bottom) = ColourLoupe.Square(px, py, this.width, this.height);
            // Each pixel at its place from the one under the pointer, so that one stays in the middle at the edges too.
            var into = SKRect.Create(
                loupe.Left + (left - (px - ColourLoupe.Reach)) * zoom,
                loupe.Top + (top - (py - ColourLoupe.Reach)) * zoom,
                (right - left) * zoom,
                (bottom - top) * zoom);
            canvas.DrawImage(image, new SKRect(left, top, right, bottom), into, new SKSamplingOptions(SKFilterMode.Nearest));
            canvas.Restore();

            var centre = SKRect.Create(loupe.Left + ColourLoupe.Reach * zoom, loupe.Top + ColourLoupe.Reach * zoom, zoom, zoom);
            var line = (float)Math.Max(1, Math.Round(this.scale));
            using (var dark = new SKPaint { Color = new SKColor(0, 0, 0, 230), Style = SKPaintStyle.Stroke, StrokeWidth = line })
                canvas.DrawRect(SKRect.Inflate(centre, line * 1.5f, line * 1.5f), dark);
            using (var light = new SKPaint { Color = new SKColor(255, 255, 255, 242), Style = SKPaintStyle.Stroke, StrokeWidth = line })
                canvas.DrawRect(SKRect.Inflate(centre, line / 2, line / 2), light);
            using (var outline = new SKPaint { Color = new SKColor(255, 255, 255, 217), Style = SKPaintStyle.Stroke, StrokeWidth = line * 2, IsAntialias = true })
                canvas.DrawRoundRect(SKRect.Inflate(loupe, -line, -line), radius - line, radius - line, outline);

            var hex = this.Pill(canvas, colour.Hex, loupe.Left, loupe.Bottom + this.Points(8), new SKColor(colour.Red, colour.Green, colour.Blue));
            this.Pill(canvas, L.ColourHint, loupe.Left, hex.Bottom + this.Points(4));
        }

        float Points(double points) => (float)(points * this.scale);

        /// <summary>The dimming everywhere but <paramref name="hole"/>.</summary>
        void Dim(SKCanvas canvas, SKRect hole, SKColor color)
        {
            canvas.Save();
            canvas.ClipRect(hole, SKClipOperation.Difference);
            Fill(canvas, SKRect.Create(this.width, this.height), color);
            canvas.Restore();
        }

        static void Fill(SKCanvas canvas, SKRect rect, SKColor color)
        {
            using var paint = new SKPaint { Color = color, Style = SKPaintStyle.Fill };
            canvas.DrawRect(rect, paint);
        }

        /// <summary>White text on a dark pill, kept on the monitor, with a dot of <paramref name="dot"/> before it when given. Where it went.</summary>
        SKRect Pill(SKCanvas canvas, string text, float x, float y, SKColor? dot = null)
        {
            using var font = new SKFont(HintTypeface.Value, this.Points(12));
            var metrics = font.Metrics;
            var textWidth = font.MeasureText(text);
            var textHeight = metrics.Descent - metrics.Ascent;
            var dotWidth = dot != null ? textHeight + this.Points(6) : 0;
            var width = textWidth + dotWidth + this.Points(16);
            var height = textHeight + this.Points(8);
            var margin = this.Points(4);
            x = Math.Clamp(x, margin, Math.Max(margin, this.width - width - margin));
            y = Math.Clamp(y, margin, Math.Max(margin, this.height - height - margin));

            using var background = new SKPaint { Color = new SKColor(0, 0, 0, 191), IsAntialias = true };
            var pill = SKRect.Create(x, y, width, height);
            canvas.DrawRoundRect(pill, height / 2, height / 2, background);
            if (dot is { } colour)
            {
                var r = textHeight / 2;
                using var fill = new SKPaint { Color = colour, IsAntialias = true };
                canvas.DrawCircle(x + this.Points(8) + r, y + this.Points(4) + r, r, fill);
                using var ring = new SKPaint { Color = new SKColor(255, 255, 255, 153), Style = SKPaintStyle.Stroke, StrokeWidth = this.Points(1), IsAntialias = true };
                canvas.DrawCircle(x + this.Points(8) + r, y + this.Points(4) + r, r, ring);
            }
            using var ink = new SKPaint { Color = SKColors.White, IsAntialias = true };
            canvas.DrawText(text, x + this.Points(8) + dotWidth, y + this.Points(4) - metrics.Ascent, SKTextAlign.Left, font, ink);
            return pill;
        }
    }

    static List<(IntPtr Monitor, Rect Bounds)> Monitors()
    {
        var monitors = new List<(IntPtr, Rect)>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (monitor, _, _, _) =>
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfo(monitor, ref info))
                monitors.Add((monitor, info.Monitor));
            return true;
        }, IntPtr.Zero);
        return monitors;
    }

    // ---------------------------------------------------------------------------------------------
    // Win32
    // ---------------------------------------------------------------------------------------------

    const uint WmNull = 0x0000;
    const uint WmClose = 0x0010;
    const uint WmKeyDown = 0x0100;
    const uint WmTimer = 0x0113;
    const uint WmMouseMove = 0x0200;
    const uint WmLButtonDown = 0x0201;
    const uint WmLButtonUp = 0x0202;
    const uint WmRButtonDown = 0x0204;
    const uint WmMouseActivate = 0x0021;
    const uint WmDpiChanged = 0x02E0;
    const int MaActivate = 1;
    static readonly IntPtr VkEscape = 0x1B;
    static readonly IntPtr EscapeTimer = 1;
    static readonly IntPtr RenderTimer = 2;
    const uint Popup = 0x80000000;
    const uint ExLayered = 0x00080000;
    const uint ExTopmost = 0x00000008;
    const uint ExToolWindow = 0x00000080;
    const int ShowNormal = 1;
    const int CrossCursor = 32515;
    const uint ExcludeFromCapture = 0x11;
    const byte AcSrcOver = 0;
    const byte AcSrcAlpha = 1;
    const uint UlwAlpha = 2;
    const uint SourceCopy = 0x00CC0020;
    const uint CaptureBlt = 0x40000000;
    const int EffectiveDpi = 0;
    static readonly IntPtr PerMonitorAwareV2 = -4;

    [StructLayout(LayoutKind.Sequential)]
    public struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Point
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Size
    {
        public int Width;
        public int Height;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct BlendFunction
    {
        public byte Operation;
        public byte Flags;
        public byte Alpha;
        public byte Format;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MonitorInfo
    {
        public int Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct BitmapInfoHeader
    {
        public int Size;
        public int Width;
        public int Height;
        public short Planes;
        public short BitCount;
        public int Compression;
        public int SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public int ClrUsed;
        public int ClrImportant;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WindowClass
    {
        public int Size;
        public uint Style;
        public IntPtr Procedure;
        public int ClassExtra;
        public int WindowExtra;
        public IntPtr Instance;
        public IntPtr Icon;
        public IntPtr Cursor;
        public IntPtr Background;
        public string? MenuName;
        public string ClassName;
        public IntPtr SmallIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Message
    {
        public IntPtr Window;
        public uint Id;
        public IntPtr WParam;
        public IntPtr LParam;
        public uint Time;
        public Point Point;
        public uint Private;
    }

    delegate IntPtr WindowProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    delegate bool MonitorEnumProc(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr data);

    [DllImport("user32.dll", EntryPoint = "RegisterClassExW", CharSet = CharSet.Unicode)]
    static extern ushort RegisterClassEx(ref WindowClass info);

    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode)]
    static extern IntPtr CreateWindowEx(uint exStyle, string className, string title, uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll", EntryPoint = "DefWindowProcW")]
    static extern IntPtr DefWindowProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    static extern bool DestroyWindow(IntPtr window);

    [DllImport("user32.dll")]
    static extern bool ShowWindow(IntPtr window, int command);

    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(IntPtr window);

    [DllImport("user32.dll")]
    static extern IntPtr SetFocus(IntPtr window);

    [DllImport("user32.dll", EntryPoint = "GetMessageW")]
    static extern int GetMessage(out Message message, IntPtr window, uint min, uint max);

    [DllImport("user32.dll")]
    static extern bool TranslateMessage(ref Message message);

    [DllImport("user32.dll", EntryPoint = "DispatchMessageW")]
    static extern IntPtr DispatchMessage(ref Message message);

    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    static extern IntPtr SetCapture(IntPtr window);

    [DllImport("user32.dll")]
    static extern bool ReleaseCapture();

    [DllImport("user32.dll", EntryPoint = "LoadCursorW")]
    static extern IntPtr LoadCursor(IntPtr instance, int name);

    [DllImport("user32.dll")]
    static extern IntPtr SetTimer(IntPtr window, IntPtr id, uint milliseconds, IntPtr callback);

    [DllImport("user32.dll")]
    static extern bool KillTimer(IntPtr window, IntPtr id);

    [DllImport("user32.dll")]
    static extern short GetAsyncKeyState(IntPtr key);

    [DllImport("user32.dll")]
    static extern bool GetCursorPos(out Point point);

    [DllImport("user32.dll")]
    static extern bool UpdateLayeredWindow(IntPtr window, IntPtr screen, ref Point position, ref Size size, IntPtr source, ref Point sourcePosition, uint key, ref BlendFunction blend, uint flags);

    [DllImport("user32.dll")]
    static extern bool SetWindowDisplayAffinity(IntPtr window, uint affinity);

    [DllImport("user32.dll")]
    static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

    [DllImport("user32.dll")]
    static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorEnumProc callback, IntPtr data);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    static extern IntPtr GetDC(IntPtr window);

    [DllImport("user32.dll")]
    static extern int ReleaseDC(IntPtr window, IntPtr dc);

    [DllImport("gdi32.dll")]
    static extern IntPtr CreateCompatibleDC(IntPtr dc);

    [DllImport("gdi32.dll")]
    static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfoHeader info, uint usage, out IntPtr bits, IntPtr section, uint offset);

    [DllImport("gdi32.dll")]
    static extern IntPtr SelectObject(IntPtr dc, IntPtr gdiObject);

    [DllImport("gdi32.dll")]
    static extern bool DeleteObject(IntPtr gdiObject);

    [DllImport("gdi32.dll")]
    static extern bool DeleteDC(IntPtr dc);

    [DllImport("gdi32.dll")]
    static extern bool BitBlt(IntPtr destination, int x, int y, int width, int height, IntPtr source, int sourceX, int sourceY, uint operation);

    [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", CharSet = CharSet.Unicode)]
    static extern IntPtr GetModuleHandle(string? name);

    [DllImport("shcore.dll")]
    static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);

    [DllImport("dwmapi.dll")]
    static extern int DwmFlush();
}

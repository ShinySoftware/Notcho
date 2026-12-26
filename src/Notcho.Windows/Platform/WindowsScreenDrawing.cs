using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Notcho.Platform;
using SkiaSharp;

namespace Notcho.Windows;

/// <summary>
/// Drawing on the screen on Windows: a borderless, topmost window over each monitor that never activates, so the app in
/// front (a slide show) keeps the keyboard. While drawing it takes the mouse and a drag draws the tool's shape on the
/// monitor it started on; otherwise every click goes through it (<c>WS_EX_TRANSPARENT</c>) and what's drawn stays on top.
/// Unlike the edge light it's left in captures and shares, so the people watching see what's drawn. The ruler takes drags
/// the same way, but what it drags out is a measurement in the monitor's pixels (and effective pixels), shown until the
/// next drag or until it stops and never kept.
/// </summary>
/// <remarks>
/// Plain Win32, as the edge light and the capture overlay are: layered windows drawn with SkiaSharp into a DIB and handed to
/// <c>UpdateLayeredWindow</c>, on a thread of their own with its own message loop, per-monitor DPI aware so each covers
/// its monitor in pixels (shapes are kept in points and drawn at the monitor's scale). A layered window lets clicks on fully
/// clear pixels through, so while drawing it's washed with a colour too faint to see. The windows are made the first time
/// drawing starts (or keys and clicks are shown) and let go once nothing's drawn, drawing has stopped and nothing's
/// shown. A monitor plugged in or taken away (<c>WM_DISPLAYCHANGE</c>) lays them out again, and what was drawn goes.
/// <para>
/// The pointer tools, a click's ring and the keys' pill move, so while any is there a timer looks where the pointer is
/// about once a frame and draws the monitors again. Clicks are heard by a low-level mouse hook on the same thread. The
/// magnifier's loupe is a <c>BitBlt</c> of the screen without <c>CAPTUREBLT</c>, which leaves layered windows (these,
/// and so the loupe itself) out of the copy; Windows needs nothing allowed for it.
/// </para>
/// <para>
/// While the magnifier shows, the same mouse hook takes the wheel: scrolling zooms it, and with the left Ctrl held sizes
/// its lens (the right-hand modifiers are tool keys). A low-level hook can keep a scroll from the app below without
/// taking focus from anything, so it does: the slide doesn't scroll, and Ctrl and the wheel doesn't zoom the app. Pinned,
/// it lets every scroll through again.
/// </para>
/// </remarks>
[Singleton]
sealed class WindowsScreenDrawing : IScreenDrawing
{
    readonly ConcurrentQueue<Action> work = new();
    readonly List<Sheet> sheets = [];
    readonly Lock gate = new();
    Thread? thread;
    IntPtr waker;
    // Only touched on the drawing's thread.
    DrawTool? tool;
    DrawStyle style = DrawStyle.Default;
    bool relayoutQueued;
    /// <summary>Esc was down at the last look, so holding it asks to stop once.</summary>
    bool escapeDown;
    readonly LaserTrail trail = new();
    /// <summary>Clicks still rippling: where on the desktop, in pixels, and when.</summary>
    readonly List<(int X, int Y, DateTimeOffset When)> ripples = [];
    /// <summary>The keys' pill: its text and when it was last shown.</summary>
    (string Text, DateTimeOffset When)? pill;
    /// <summary>The window the laser's trail is on.</summary>
    Sheet? trailOn;
    /// <summary>A paired phone's pointer tool, on which monitor and where on it: shown in place of the mouse's.</summary>
    (DrawTool Tool, DrawStyle Style, Sheet On, DrawPoint At)? remotePointer;
    /// <summary>The window a paired phone's shape is being drawn on.</summary>
    Sheet? sketchOn;
    bool showInput;
    /// <summary>Where the magnifier was left, on the desktop in pixels, while it's pinned; null while it follows the pointer.</summary>
    Point? pinnedAt;
    /// <summary>When the magnifier last zoomed or changed size, for its readout to fade after.</summary>
    DateTimeOffset readoutAt = DateTimeOffset.MinValue;
    /// <summary>The frame timer is running: something moves or fades.</summary>
    bool ticking;
    /// <summary>Finding the pointer: when it was pressed and how it looks, while its rings play.</summary>
    (DateTimeOffset From, DrawStyle Style)? locating;
    /// <summary>The audience's reactions floating up: when each came, its emoji, its own number and its monitor's device name.</summary>
    readonly List<(DateTimeOffset From, string Glyph, int Seed, string? Display)> reactions = [];
    int reactionSeed;
    /// <summary>The blurs' timer is running: a blur is on a monitor or being dragged.</summary>
    bool blurring;
    IntPtr mouseHook;
    static readonly WindowProc Procedure = Dispatch;
    static readonly HookProc MouseProcedure = OnMouse;
    /// <summary>The drawing whose mouse hook is in, for the hook's static callback.</summary>
    static WindowsScreenDrawing? hooked;
    static readonly ConcurrentDictionary<IntPtr, WindowsScreenDrawing> Owners = new();
    static readonly ConcurrentDictionary<IntPtr, Sheet> Live = new();
    static readonly Lazy<string> ClassName = new(Register);

    public event EventHandler? Drawn;

    public event EventHandler? StopRequested;

    public event EventHandler<DrawStyle>? Restyled;

    public void Start(DrawTool tool, DrawStyle style) => this.Post(() =>
    {
        var starting = this.tool == null;
        var pointer = tool.FollowsPointer();
        if (tool != DrawTool.Magnifier)
            this.pinnedAt = null;
        this.tool = tool;
        this.style = style.Clamped(tool);
        this.FollowHook();
        if (this.sheets.Count == 0)
            this.Layout();
        foreach (var sheet in this.sheets)
        {
            // What's drawn from here on is this drawing's, to go when it stops if the tool says.
            if (starting)
                sheet.Mark();
            // A pointer tool lets every click through to the app below.
            sheet.Take(!pointer);
        }
        // The windows never take the keyboard to hear Esc: it's read off the keyboard while drawing instead.
        SetTimer(this.waker, EscapeTimer, 40, IntPtr.Zero);
        this.trail.Clear();
        this.Tick();
    });

    public void Stop(bool discard) => this.Post(() =>
    {
        this.tool = null;
        this.pinnedAt = null;
        this.readoutAt = DateTimeOffset.MinValue;
        this.FollowHook();
        this.trail.Clear();
        KillTimer(this.waker, EscapeTimer);
        this.escapeDown = false;
        foreach (var sheet in this.sheets)
        {
            if (discard)
                sheet.Discard();
            sheet.Take(false);
        }
        this.FollowBlur();
        this.Tick();
        this.DropIfIdle();
    });

    public void Clear() => this.Post(() =>
    {
        foreach (var sheet in this.sheets)
            sheet.Clear();
        this.FollowBlur();
        this.sketchOn = null;
        this.DropIfIdle();
    });

    public void Sketch(DrawShape? shape) => this.Post(() =>
    {
        if (shape is not { Points.Count: > 0 })
        {
            this.sketchOn?.SetSketch(null);
            this.sketchOn = null;
            this.DropIfIdle();
            return;
        }
        this.EnsureSheets();
        var sheet = this.SheetAt(shape.Points[0]);
        if (this.sketchOn != sheet)
            this.sketchOn?.SetSketch(null);
        this.sketchOn = sheet;
        sheet.SetSketch(shape with { Points = shape.Points.Select(sheet.FromDesktop).ToArray() });
    });

    public void EndSketch(bool untilCleared) => this.Post(() =>
    {
        if (this.sketchOn?.EndSketch(untilCleared) == true)
            this.Drawn?.Invoke(this, EventArgs.Empty);
        this.sketchOn = null;
        this.DropIfIdle();
    });

    public void LetGoSketches() => this.Post(() =>
    {
        foreach (var sheet in this.sheets)
            sheet.LetGo();
        this.DropIfIdle();
    });

    public void PointAt(DrawTool? tool, DrawStyle style, DrawPoint at) => this.Post(() =>
    {
        if (tool is not { } shown)
        {
            this.remotePointer = null;
            this.trail.Clear();
            this.Tick();
            this.DropIfIdle();
            return;
        }
        this.EnsureSheets();
        var sheet = this.SheetAt(at);
        this.remotePointer = (shown, style.Clamped(shown), sheet, sheet.FromDesktop(at));
        this.Tick();
    });

    public void React(string glyph, string? displayId) => this.Post(() =>
    {
        if (this.sheets.Count == 0)
        {
            this.Layout();
            foreach (var sheet in this.sheets)
                sheet.Take(false);
        }
        if (this.reactions.Count(x => x.Display == displayId) >= ReactionFloat.MaxShown)
            this.reactions.RemoveAt(this.reactions.FindIndex(x => x.Display == displayId));
        this.reactions.Add((DateTimeOffset.UtcNow, glyph, this.reactionSeed++, displayId));
        this.Tick();
    });

    /// <summary>The sheet over the monitor named (its device name, as the notch names displays), or over the primary one.</summary>
    Sheet? SheetFor(string? displayId)
        => this.sheets.FirstOrDefault(s => displayId != null && s.Device == displayId) ?? this.sheets.FirstOrDefault(s => s.Primary) ?? this.sheets.FirstOrDefault();

    public void Locate(DrawStyle style) => this.Post(() =>
    {
        if (this.sheets.Count == 0)
        {
            this.Layout();
            foreach (var sheet in this.sheets)
                sheet.Take(false);
        }
        this.locating = (DateTimeOffset.UtcNow, style.Clamped(DrawTool.Locate));
        this.Tick();
    });

    public void Pin(bool pinned) => this.Post(() =>
    {
        if (this.tool != DrawTool.Magnifier)
            return;
        GetCursorPos(out var cursor);
        this.pinnedAt = pinned ? cursor : null;
        this.FollowHook();
        this.Tick();
    });

    /// <summary>The magnifier shows and follows the pointer: the wheel is its, to zoom it and size its lens.</summary>
    bool Magnifying => this.tool == DrawTool.Magnifier && this.pinnedAt == null;

    /// <summary>
    /// A pointer tool shows and follows the pointer, so a right click puts it away: the windows let every click through,
    /// so only the hook hears it. A pinned magnifier leaves clicks, right ones too, to the app below.
    /// </summary>
    bool Pointing => this.tool is { } t && t.FollowsPointer() && this.pinnedAt == null;

    /// <summary>The right button went down to put a pointer tool away: its way up is swallowed too, so the app below sees neither.</summary>
    bool swallowRightUp;

    /// <summary>
    /// The mouse hook is in while clicks are shown or the magnifier takes the wheel, and out once neither is: a low-level
    /// hook sees every move the mouse makes, so it's never left in for nothing.
    /// </summary>
    void FollowHook()
    {
        // Kept in until a swallowed right button comes up, or the app below would get its way up alone (and open its menu).
        var wanted = this.showInput || this.Magnifying || this.Pointing || this.swallowRightUp;
        if (wanted && this.mouseHook == IntPtr.Zero)
        {
            hooked = this;
            this.mouseHook = SetWindowsHookEx(MouseLowLevel, MouseProcedure, GetModuleHandle(null), 0);
        }
        else if (!wanted && this.mouseHook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(this.mouseHook);
            this.mouseHook = IntPtr.Zero;
            if (hooked == this)
                hooked = null;
        }
    }

    /// <summary>The wheel turned while the magnifier follows the pointer: it zooms, or with the left Ctrl held, its lens grows or shrinks.</summary>
    void Scrolled(double notches, bool resize)
    {
        if (!this.Magnifying)
            return;
        var (zoom, lens) = PointerTools.Scrolled(this.style.Width, this.style.Lens, notches, resize);
        if (zoom == this.style.Width && lens == this.style.Lens)
            return;
        this.style = this.style with { Width = zoom, Lens = lens };
        this.readoutAt = DateTimeOffset.UtcNow;
        this.Tick();
        this.Restyled?.Invoke(this, this.style);
    }

    /// <summary>The windows over every monitor, made (letting the mouse through) when there are none yet.</summary>
    void EnsureSheets()
    {
        if (this.sheets.Count > 0)
            return;
        this.Layout();
        foreach (var sheet in this.sheets)
            sheet.Take(this.tool is { } t && !t.FollowsPointer());
    }

    /// <summary>The monitor a phone's point is on (measured as the show's displays are), or the first.</summary>
    Sheet SheetAt(DrawPoint at) => this.sheets.FirstOrDefault(s => s.HoldsDesktop(at)) ?? this.sheets[0];

    public void ShowInput(bool on) => this.Post(() =>
    {
        if (on == this.showInput)
            return;
        this.showInput = on;
        if (on)
        {
            if (this.sheets.Count == 0)
            {
                this.Layout();
                foreach (var sheet in this.sheets)
                    sheet.Take(false);
            }
            this.FollowHook();
            return;
        }
        this.FollowHook();
        this.ripples.Clear();
        this.pill = null;
        this.Tick();
        this.DropIfIdle();
    });

    public void ShowKeys(string text) => this.Post(() =>
    {
        if (!this.showInput)
            return;
        this.pill = (text, DateTimeOffset.UtcNow);
        this.Tick();
    });

    /// <summary>Lets the windows go once there's nothing on them and nothing to show.</summary>
    void DropIfIdle()
    {
        if (this.tool == null && !this.showInput && this.remotePointer == null && this.sketchOn == null && this.locating == null && this.reactions.Count == 0 && this.sheets.All(s => s.IsEmpty))
            this.Drop();
    }

    /// <summary>
    /// Follows the pointer and lets what's faded go: each window is told what it shows now and drawn again if that's
    /// changed. Keeps the frame timer going while anything still moves or fades, and stops it once nothing does.
    /// </summary>
    void Tick()
    {
        var now = DateTimeOffset.UtcNow;
        this.ripples.RemoveAll(r => InputEcho.Ripple(now - r.When) == null);
        if (this.pill is { } p && InputEcho.PillAlpha(now - p.When) <= 0)
            this.pill = null;

        GetCursorPos(out var cursor);
        // A pinned magnifier stays where it was left.
        if (this.pinnedAt is { } pin)
            cursor = pin;
        var pointerTool = this.tool is { } t && t.FollowsPointer() ? t : (DrawTool?)null;
        var style = this.style;
        var readoutAlpha = PointerTools.ReadoutAlpha(now - this.readoutAt);
        var under = this.sheets.FirstOrDefault(s => s.Contains(cursor.X, cursor.Y));
        // A phone pointing takes the mouse's place while it does.
        if (this.remotePointer is { } remote && this.sheets.Contains(remote.On))
        {
            pointerTool = remote.Tool;
            style = remote.Style;
            under = remote.On;
            cursor = remote.On.Pixel(remote.At);
            readoutAlpha = 0;
        }
        (string Text, double Alpha)? readout = pointerTool == DrawTool.Magnifier && readoutAlpha > 0 ? (PointerTools.ZoomLabel(style.Width), readoutAlpha) : null;
        // The trail is in its monitor's points: it starts again on another monitor.
        if (under != this.trailOn)
            this.trail.Clear();
        this.trailOn = under;
        if (pointerTool == DrawTool.Laser && under != null)
            this.trail.Add(under.Local(cursor.X, cursor.Y), now);
        var trail = this.trail.Visible(now);
        // Finding the pointer follows it (or the phone's dot) while its rings play, and is let go once they've played.
        var rings = this.locating is { } locate ? PointerLocate.At(now - locate.From, locate.Style.Width) : [];
        var played = this.locating != null && rings.Count == 0;
        if (played)
            this.locating = null;
        (DrawStyle Style, IReadOnlyList<(double Radius, double Alpha)> Rings)? found = this.locating is { } going ? (going.Style, rings) : null;
        // The reactions, each on its monitor, and gone once they've floated up.
        var hadReactions = this.reactions.Count > 0;
        this.reactions.RemoveAll(x => now - x.From >= ReactionFloat.Life);
        var floating = this.reactions
            .Select(x => (Sheet: this.SheetFor(x.Display), x.From, x.Glyph, x.Seed))
            .Where(x => x.Sheet != null)
            .Select(x => (x.Sheet, x.Glyph, Float: ReactionFloat.At(now - x.From, x.Seed, x.Sheet!.PointsWide, x.Sheet.PointsHigh)))
            .Where(x => x.Float != null)
            .ToList();
        var reactionsDone = hadReactions && this.reactions.Count == 0;

        foreach (var sheet in this.sheets)
        {
            var here = sheet == under;
            var loupe = here && pointerTool == DrawTool.Magnifier ? this.Capture(sheet, cursor, style) : null;
            sheet.Show(new Moving(
                here ? pointerTool : null,
                style,
                here ? sheet.Local(cursor.X, cursor.Y) : null,
                here ? trail : [],
                loupe,
                here ? readout : null,
                this.ripples.Where(r => sheet.Contains(r.X, r.Y)).Select(r => (sheet.Local(r.X, r.Y), InputEcho.Ripple(now - r.When)!.Value)).ToArray(),
                here && this.pill is { } shown ? (shown.Text, InputEcho.PillAlpha(now - shown.When)) : null,
                here ? found : null,
                [.. floating.Where(x => x.Sheet == sheet).Select(x => (x.Float!.Value.At, x.Glyph, x.Float.Value.Size, x.Float.Value.Alpha))]));
        }

        var moving = pointerTool != null || this.ripples.Count > 0 || this.pill != null || !this.trail.IsEmpty || this.locating != null || this.reactions.Count > 0;
        if (moving && !this.ticking)
            SetTimer(this.waker, FrameTimer, (uint)PointerTools.Frame.TotalMilliseconds, IntPtr.Zero);
        else if (!moving && this.ticking)
            KillTimer(this.waker, FrameTimer);
        this.ticking = moving;
        if (played || reactionsDone)
            this.DropIfIdle();
    }

    /// <summary>
    /// The screen under the loupe, in the monitor's pixels: a <c>BitBlt</c> without <c>CAPTUREBLT</c>, so the layered
    /// windows (these sheets, and the loupe on them) are left out of it. The picture, and where it goes on the sheet in points.
    /// </summary>
    (SKImage Image, SKRect Frame)? Capture(Sheet sheet, Point cursor, DrawStyle style)
    {
        var pointer = new DrawPoint(cursor.X, cursor.Y);
        // In pixels already: kept to whole ones.
        var source = PointerTools.LoupeSource(pointer, style.Lens * sheet.Scale, style.Width, 1);
        var x = (int)Math.Floor(source.X);
        var y = (int)Math.Floor(source.Y);
        var width = Math.Max(1, (int)Math.Ceiling(source.Width));
        var height = Math.Max(1, (int)Math.Ceiling(source.Height));
        var header = new BitmapInfoHeader { Size = Marshal.SizeOf<BitmapInfoHeader>(), Width = width, Height = -height, Planes = 1, BitCount = 32 };
        var screen = GetDC(IntPtr.Zero);
        var memory = CreateCompatibleDC(screen);
        var bitmap = CreateDIBSection(screen, ref header, 0, out var bits, IntPtr.Zero, 0);
        var old = SelectObject(memory, bitmap);
        var copied = BitBlt(memory, 0, 0, width, height, screen, x, y, SrcCopy);
        ReleaseDC(IntPtr.Zero, screen);
        // BitBlt leaves the alpha empty: the picture is opaque.
        var image = copied ? SKImage.FromPixelCopy(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque), bits, width * 4) : null;
        SelectObject(memory, old);
        DeleteObject(bitmap);
        DeleteDC(memory);
        if (image == null)
            return null;
        var centre = sheet.Local(cursor.X, cursor.Y);
        var frame = PointerTools.LoupeImage((x, y, width, height), pointer, new DrawPoint(centre.X * sheet.Scale, centre.Y * sheet.Scale), style.Width);
        var s = sheet.Scale;
        return (image, SKRect.Create((float)(frame.X / s), (float)(frame.Y / s), (float)(frame.Width / s), (float)(frame.Height / s)));
    }

    /// <summary>
    /// A click anywhere, while keys and clicks are shown: its ring is added on the next turn of the loop, so the hook
    /// hands the click on at once. And the wheel while the magnifier follows the pointer: kept from the app below, and
    /// zooming the magnifier on the next turn. The hook runs on the drawing's own thread, so it can ask what's showing.
    /// </summary>
    static IntPtr OnMouse(int code, IntPtr wParam, IntPtr lParam)
    {
        var message = (uint)wParam.ToInt64();
        if (code >= 0 && hooked is { } wheel && message == WmMouseWheel && wheel.Magnifying)
        {
            var info = Marshal.PtrToStructure<MouseHookInfo>(lParam);
            var notches = (short)(info.MouseData >> 16) / PointerTools.WheelNotch;
            var resize = (GetAsyncKeyState(VkLeftControl) & 0x8000) != 0;
            wheel.work.Enqueue(() => wheel.Scrolled(notches, resize));
            PostMessage(wheel.waker, WmApp, IntPtr.Zero, IntPtr.Zero);
            return 1;
        }
        // The hook runs on the drawing's thread (the one that put it in), so the tool can be read here.
        if (code >= 0 && hooked is { } pointing && message == WmRButtonDown && pointing.Pointing)
        {
            pointing.swallowRightUp = true;
            pointing.work.Enqueue(() => pointing.StopRequested?.Invoke(pointing, EventArgs.Empty));
            PostMessage(pointing.waker, WmApp, IntPtr.Zero, IntPtr.Zero);
            return 1;
        }
        if (code >= 0 && hooked is { swallowRightUp: true } released && message == WmRButtonUp)
        {
            released.swallowRightUp = false;
            released.work.Enqueue(released.FollowHook);
            PostMessage(released.waker, WmApp, IntPtr.Zero, IntPtr.Zero);
            return 1;
        }
        if (code >= 0 && hooked is { showInput: true } owner && message is WmLButtonDown or WmRButtonDown or WmMButtonDown)
        {
            var info = Marshal.PtrToStructure<MouseHookInfo>(lParam);
            var when = DateTimeOffset.UtcNow;
            owner.work.Enqueue(() =>
            {
                owner.ripples.Add((info.Point.X, info.Point.Y, when));
                owner.Tick();
            });
            PostMessage(owner.waker, WmApp, IntPtr.Zero, IntPtr.Zero);
        }
        return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    /// <summary>Runs on the drawing's thread, starting it the first time.</summary>
    void Post(Action action)
    {
        this.work.Enqueue(action);
        lock (this.gate)
        {
            if (this.thread == null)
            {
                using var ready = new ManualResetEventSlim();
                this.thread = new Thread(() => this.Loop(ready)) { IsBackground = true, Name = "Screen drawing" };
                this.thread.SetApartmentState(ApartmentState.STA);
                this.thread.Start();
                ready.Wait(TimeSpan.FromSeconds(5));
            }
        }
        PostMessage(this.waker, WmApp, IntPtr.Zero, IntPtr.Zero);
    }

    void Loop(ManualResetEventSlim ready)
    {
        SetThreadDpiAwarenessContext(PerMonitorAwareV2);
        this.waker = CreateWindowEx(0, ClassName.Value, "Notcho drawing", 0, 0, 0, 0, 0, MessageOnly, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
        Owners[this.waker] = this;
        ready.Set();
        while (GetMessage(out var message, IntPtr.Zero, 0, 0) > 0)
        {
            TranslateMessage(ref message);
            DispatchMessage(ref message);
        }
    }

    void RunQueued()
    {
        while (this.work.TryDequeue(out var action))
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                // Thrown on this thread it would take the app down: the drawing just doesn't change.
                System.Diagnostics.Debug.WriteLine($"Screen drawing: {ex}");
            }
        }
    }

    /// <summary>A window over each monitor, drawing or not as now.</summary>
    void Layout()
    {
        this.Drop();
        foreach (var (monitor, bounds) in Monitors())
        {
            var (device, primary) = DeviceOf(monitor);
            var sheet = new Sheet(this, monitor, bounds) { Device = device, Primary = primary };
            Owners[sheet.Window] = this;
            this.sheets.Add(sheet);
        }
    }

    void Drop()
    {
        foreach (var sheet in this.sheets)
        {
            Owners.TryRemove(sheet.Window, out _);
            sheet.Dispose();
        }
        this.sheets.Clear();
        this.FollowBlur();
        this.sketchOn = null;
        this.remotePointer = null;
    }

    /// <summary>
    /// The blurs' timer runs while any monitor has a blur on it (or one being dragged), each taking a new picture of what's
    /// under it at every tick, so what changes there stays hidden; it stops once there are none. On the drawing's thread.
    /// </summary>
    void FollowBlur()
    {
        var wanted = this.sheets.Any(s => s.HasBlur);
        if (wanted && !this.blurring)
        {
            SetTimer(this.waker, BlurTimer, (uint)DrawMarks.BlurRefresh.TotalMilliseconds, IntPtr.Zero);
            foreach (var sheet in this.sheets)
                sheet.RefreshBlurs();
        }
        else if (!wanted && this.blurring)
        {
            KillTimer(this.waker, BlurTimer);
            foreach (var sheet in this.sheets)
                sheet.ForgetBlurs();
        }
        this.blurring = wanted;
    }

    static IntPtr Dispatch(IntPtr window, uint message, IntPtr wParam, IntPtr lParam)
    {
        if (Live.TryGetValue(window, out var sheet) && sheet.Handle(message, wParam, lParam) is { } handled)
            return handled;
        if (Owners.TryGetValue(window, out var owner))
        {
            switch (message)
            {
                case WmApp:
                    owner.RunQueued();
                    return IntPtr.Zero;
                case WmTimer when wParam == EscapeTimer:
                    var down = (GetAsyncKeyState(VkEscape) & 0x8000) != 0;
                    if (down && !owner.escapeDown && owner.tool != null)
                        owner.StopRequested?.Invoke(owner, EventArgs.Empty);
                    owner.escapeDown = down;
                    return IntPtr.Zero;
                case WmTimer when wParam == FrameTimer:
                    owner.Tick();
                    return IntPtr.Zero;
                case WmTimer when wParam == BlurTimer:
                    foreach (var blurring in owner.sheets)
                        blurring.RefreshBlurs();
                    owner.FollowBlur();
                    return IntPtr.Zero;
                case WmDisplayChange:
                    // Every window hears it: laid out again once, on the next turn of the loop, however many heard it.
                    if (!owner.relayoutQueued && owner.sheets.Count > 0)
                    {
                        owner.relayoutQueued = true;
                        owner.work.Enqueue(() =>
                        {
                            owner.relayoutQueued = false;
                            owner.Layout();
                            foreach (var s in owner.sheets)
                                s.Take(owner.tool is { } t && !t.FollowsPointer());
                        });
                        PostMessage(owner.waker, WmApp, IntPtr.Zero, IntPtr.Zero);
                    }
                    return IntPtr.Zero;
            }
        }
        return DefWindowProc(window, message, wParam, lParam);
    }

    static string Register()
    {
        const string name = "NotchoScreenDrawing";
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

    /// <summary>A monitor's device name and whether it's the primary one.</summary>
    static unsafe (string Device, bool Primary) DeviceOf(IntPtr monitor)
    {
        var info = new MonitorInfoEx { Size = sizeof(MonitorInfoEx) };
        return GetMonitorInfoEx(monitor, ref info) ? (new string((char*)info.Device), (info.Flags & 1) != 0) : ("", false);
    }

    /// <summary>UTF-16 kept as numbers, so the struct is blittable.</summary>
    [StructLayout(LayoutKind.Sequential)]
    unsafe struct MonitorInfoEx
    {
        public int Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
        public fixed ushort Device[32];
    }

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    static extern bool GetMonitorInfoEx(IntPtr monitor, ref MonitorInfoEx info);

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

    /// <summary>
    /// What moves on one monitor now, in its points: the pointer tool on it (null when the pointer's elsewhere) and where
    /// the pointer is, the laser's trail, the loupe's picture, the clicks rippling, and the keys' pill with its alpha.
    /// </summary>
    sealed record Moving(
        DrawTool? Tool,
        DrawStyle Style,
        DrawPoint? Pointer,
        IReadOnlyList<(DrawPoint Point, double Fade)> Trail,
        (SKImage Image, SKRect Frame)? Loupe,
        (string Text, double Alpha)? Readout,
        IReadOnlyList<(DrawPoint At, (double Radius, double Alpha) Ring)> Ripples,
        (string Text, double Alpha)? Pill,
        (DrawStyle Style, IReadOnlyList<(double Radius, double Alpha)> Rings)? Locate,
        IReadOnlyList<(DrawPoint At, string Glyph, double Size, double Alpha)> Reactions)
    {
        public static readonly Moving None = new(null, DrawStyle.Default, null, [], null, null, [], null, null, []);

        /// <summary>Anything to draw at all.</summary>
        public bool IsShowing => this.Tool != null || this.Trail.Count > 0 || this.Ripples.Count > 0 || this.Pill != null || this.Locate != null || this.Reactions.Count > 0;
    }

    /// <summary>A layered window covering one monitor, its bitmap, what's drawn on it and the drag in progress.</summary>
    sealed class Sheet : IDisposable
    {
        static readonly Lazy<SKTypeface> PillTypeface = new(() => SKTypeface.FromFamilyName("Segoe UI", SKFontStyleWeight.SemiBold, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright));
        static readonly Lazy<SKTypeface> DetailTypeface = new(() => SKTypeface.FromFamilyName("Segoe UI", SKFontStyleWeight.Normal, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright));
        Moving live = Moving.None;
        readonly WindowsScreenDrawing owner;
        readonly Rect bounds;
        readonly int width;
        readonly int height;
        readonly float scale;
        readonly IntPtr memory;
        readonly IntPtr bitmap;
        readonly IntPtr old;
        readonly SKSurface surface;
        readonly List<DrawShape> shapes = [];
        (DrawTool Tool, DrawStyle Style, List<DrawPoint> Points)? dragging;
        /// <summary>The ruler's last measurement, left to be read once the mouse is let go: until the next drag or the ruler stops.</summary>
        DrawShape? measured;
        bool drawing;
        bool shown;
        /// <summary>A redraw is waiting on its timer: pointer moves come far faster than the screen shows them.</summary>
        bool renderPending;

        public Sheet(WindowsScreenDrawing owner, IntPtr monitor, Rect bounds)
        {
            this.owner = owner;
            this.bounds = bounds;
            this.width = Math.Max(1, bounds.Right - bounds.Left);
            this.height = Math.Max(1, bounds.Bottom - bounds.Top);
            this.scale = GetDpiForMonitor(monitor, EffectiveDpi, out var dpi, out _) == 0 && dpi > 0 ? dpi / 96f : 1f;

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
                    ?? throw new InvalidOperationException("No surface for the screen drawing");
            }
            catch
            {
                SelectObject(this.memory, this.old);
                DeleteObject(this.bitmap);
                DeleteDC(this.memory);
                throw;
            }

            this.Window = CreateWindowEx(ExLayered | ExTransparent | ExTopmost | ExToolWindow | ExNoActivate, ClassName.Value, "Notcho drawing", Popup,
                bounds.Left, bounds.Top, this.width, this.height, IntPtr.Zero, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
            Live[this.Window] = this;
        }

        public IntPtr Window { get; }

        /// <summary>The monitor's device name, as the notch names displays.</summary>
        public string Device { get; init; } = "";

        /// <summary>The primary monitor.</summary>
        public bool Primary { get; init; }

        /// <summary>The monitor's size in points.</summary>
        public double PointsWide => this.width / this.scale;
        public double PointsHigh => this.height / this.scale;

        public bool IsEmpty => this.shapes.Count == 0 && this.held.Count == 0 && this.sketch == null;

        /// <summary>A phone's shapes that stay only while it holds its tool.</summary>
        readonly List<DrawShape> held = [];

        public void LetGo()
        {
            if (this.held.Count == 0)
                return;
            this.held.Clear();
            this.Render();
        }

        /// <summary>A paired phone's shape being drawn now, in this monitor's points.</summary>
        DrawShape? sketch;

        public void SetSketch(DrawShape? shape)
        {
            this.sketch = shape;
            this.RenderSoon();
        }

        /// <summary>The phone's finger lifted: its shape stays, until cleared or while held, if it's a shape at all; true when it did.</summary>
        public bool EndSketch(bool untilCleared)
        {
            var kept = this.sketch is { } s && DrawGeometry.IsShape(s.Tool, s.Points[0], s.Points[^1]);
            if (kept)
                (untilCleared ? this.shapes : this.held).Add(this.sketch!);
            this.sketch = null;
            this.Render();
            return kept;
        }

        /// <summary>
        /// A point measured as the show's displays are (each monitor's pixels over its own scale) is on this monitor: how a
        /// phone's point finds its monitor.
        /// </summary>
        public bool HoldsDesktop(DrawPoint p)
            => p.X >= this.bounds.Left / this.scale && p.X < this.bounds.Right / this.scale && p.Y >= this.bounds.Top / this.scale && p.Y < this.bounds.Bottom / this.scale;

        /// <summary>A phone's point on this monitor, in points from its top-left.</summary>
        public DrawPoint FromDesktop(DrawPoint p) => new(p.X - this.bounds.Left / this.scale, p.Y - this.bounds.Top / this.scale);

        /// <summary>A point on this monitor back to the desktop's pixels, where the loupe reads the screen.</summary>
        public Point Pixel(DrawPoint local) => new() { X = (int)Math.Round(local.X * this.scale) + this.bounds.Left, Y = (int)Math.Round(local.Y * this.scale) + this.bounds.Top };

        /// <summary>Pixels to a point on this monitor.</summary>
        public float Scale => this.scale;

        /// <summary>A point on the desktop, in pixels, is on this monitor.</summary>
        public bool Contains(int x, int y) => x >= this.bounds.Left && x < this.bounds.Right && y >= this.bounds.Top && y < this.bounds.Bottom;

        /// <summary>A point on the desktop, in pixels, on this monitor in points from its top-left.</summary>
        public DrawPoint Local(int x, int y) => new((x - this.bounds.Left) / this.scale, (y - this.bounds.Top) / this.scale);

        /// <summary>What moves on this monitor now; drawn again when there's something, or was.</summary>
        public void Show(Moving next)
        {
            var was = this.live;
            this.live = next;
            if (!ReferenceEquals(was.Loupe?.Image, next.Loupe?.Image))
                was.Loupe?.Image.Dispose();
            if (was.IsShowing || next.IsShowing)
                this.Render();
        }

        /// <summary>Takes the mouse to draw, or lets every click through; on top of everything either way, a slide show too.</summary>
        public void Take(bool drawing)
        {
            this.drawing = drawing;
            if (!drawing)
            {
                this.dragging = null;
                this.measured = null;
            }
            var style = GetWindowLongPtr(this.Window, GwlExStyle).ToInt64();
            style = drawing ? style & ~(long)ExTransparent : style | ExTransparent;
            SetWindowLongPtr(this.Window, GwlExStyle, new IntPtr(style));
            this.Render();
            if (!this.shown)
                ShowWindow(this.Window, ShowNoActivate);
            this.shown = true;
            SetWindowPos(this.Window, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate | SwpFrameChanged);
        }

        /// <summary>Where this drawing's shapes start: those before it were kept by earlier tools.</summary>
        int mark;

        public void Mark() => this.mark = this.shapes.Count;

        /// <summary>Takes away what was drawn since <see cref="Mark"/>; drawn again as the window lets go of the mouse.</summary>
        public void Discard()
        {
            if (this.mark < this.shapes.Count)
                this.shapes.RemoveRange(this.mark, this.shapes.Count - this.mark);
            this.dragging = null;
        }

        public void Clear()
        {
            this.mark = 0;
            this.shapes.Clear();
            this.held.Clear();
            this.sketch = null;
            this.dragging = null;
            this.measured = null;
            this.Render();
        }

        DrawPoint Point(IntPtr lParam)
        {
            var x = (short)(lParam.ToInt64() & 0xFFFF);
            var y = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
            return new DrawPoint(x / this.scale, y / this.scale);
        }

        public IntPtr? Handle(uint message, IntPtr wParam, IntPtr lParam)
        {
            switch (message)
            {
                case WmTimer when wParam == RenderTimer:
                    KillTimer(this.Window, RenderTimer);
                    this.renderPending = false;
                    this.Render();
                    return IntPtr.Zero;

                case WmMouseActivate:
                    return new IntPtr(MaNoActivate);

                case WmRButtonDown:
                    this.dragging = null;
                    this.owner.StopRequested?.Invoke(this.owner, EventArgs.Empty);
                    return IntPtr.Zero;

                case WmLButtonDown when this.drawing && this.owner.tool is { } tool:
                    SetCapture(this.Window);
                    var at = this.Point(lParam);
                    this.dragging = (tool, this.owner.style, [at, at]);
                    // A new measurement takes the last one's place.
                    this.measured = null;
                    if (tool == DrawTool.Blur)
                        this.owner.FollowBlur();
                    this.RenderSoon();
                    return IntPtr.Zero;

                case WmMouseMove when this.dragging is { } drag:
                    var to = this.Point(lParam);
                    if (drag.Tool.IsFreehand())
                    {
                        if (DrawGeometry.Keeps(drag.Points[^1], to))
                            drag.Points.Add(to);
                    }
                    else
                    {
                        drag.Points[1] = DrawGeometry.End(drag.Tool, drag.Points[0], to, (wParam.ToInt64() & MkShift) != 0);
                    }
                    this.RenderSoon();
                    return IntPtr.Zero;

                case WmLButtonUp when this.dragging is { } done:
                    ReleaseCapture();
                    this.dragging = null;
                    // A click with anything but the pen draws nothing; the ruler's measurement stays to be read, but is never kept.
                    var isShape = DrawGeometry.IsShape(done.Tool, done.Points[0], done.Points[^1]);
                    if (isShape && done.Tool == DrawTool.Ruler)
                        this.measured = new DrawShape(done.Tool, done.Style, done.Points);
                    else if (isShape)
                    {
                        this.shapes.Add(new DrawShape(done.Tool, done.Style, done.Points));
                        this.owner.Drawn?.Invoke(this.owner, EventArgs.Empty);
                    }
                    if (done.Tool == DrawTool.Blur)
                        this.owner.FollowBlur();
                    this.Render();
                    return IntPtr.Zero;

                case WmDpiChanged:
                    // Stays the size of its monitor, in pixels, whatever Windows suggests.
                    return IntPtr.Zero;
            }
            return null;
        }

        /// <summary>Redraws within a frame, once however many moves come in the meantime.</summary>
        void RenderSoon()
        {
            if (this.renderPending)
                return;
            this.renderPending = true;
            SetTimer(this.Window, RenderTimer, 16, IntPtr.Zero);
        }

        void Render()
        {
            var canvas = this.surface.Canvas;
            canvas.Clear(SKColors.Transparent);
            if (this.drawing)
                canvas.Clear(new SKColor(0, 0, 0, 1));
            canvas.Save();
            canvas.Scale(this.scale);
            // Blurs under everything drawn, so a note over something hidden still reads.
            foreach (var blur in this.Blurs())
                this.DrawBlur(canvas, blur);
            var step = 0;
            foreach (var shape in this.shapes)
                Draw(canvas, shape, shape.Tool == DrawTool.Steps ? ++step : 0);
            if (this.dragging is { } drag && drag.Tool is not (DrawTool.Ruler or DrawTool.Blur))
                Draw(canvas, new DrawShape(drag.Tool, drag.Style, drag.Points), drag.Tool == DrawTool.Steps ? step + 1 : 0);
            foreach (var shape in this.held)
                Draw(canvas, shape);
            if (this.sketch is { } sketch)
                Draw(canvas, sketch);
            // The ruler over everything drawn, so what it measures never hides it.
            if (this.measured is { } measured)
                this.Ruler(canvas, measured);
            if (this.dragging is { Tool: DrawTool.Ruler } measuring)
                this.Ruler(canvas, new DrawShape(measuring.Tool, measuring.Style, measuring.Points));
            this.DrawLive(canvas);
            canvas.Restore();
            canvas.Flush();

            var screen = GetDC(IntPtr.Zero);
            var position = new Point { X = this.bounds.Left, Y = this.bounds.Top };
            var size = new Size { Width = this.width, Height = this.height };
            var origin = new Point();
            var blend = new BlendFunction { Operation = AcSrcOver, Alpha = 255, Format = AcSrcAlpha };
            UpdateLayeredWindow(this.Window, screen, ref position, ref size, this.memory, ref origin, 0, ref blend, UlwAlpha);
            ReleaseDC(IntPtr.Zero, screen);
        }

        /// <summary>What moves, in points: the spotlight over everything else, the loupe or the laser, then the clicks and the keys.</summary>
        void DrawLive(SKCanvas canvas)
        {
            var l = this.live;
            if (l.Pointer is { } p)
            {
                switch (l.Tool)
                {
                    case DrawTool.Spotlight:
                        this.Spotlight(canvas, p, (float)l.Style.Width);
                        break;
                    case DrawTool.Magnifier:
                        Loupe(canvas, p, (float)l.Style.Lens, l.Loupe, l.Readout);
                        break;
                }
            }
            if (l.Trail.Count > 0 || l.Tool == DrawTool.Laser)
                Laser(canvas, l.Trail, l.Tool == DrawTool.Laser ? l.Pointer : null, l.Style);
            foreach (var (at, ring) in l.Ripples)
                Ripple(canvas, at, ring.Radius, ring.Alpha);
            if (l.Pointer is { } centre && l.Locate is { } locate)
                Locate(canvas, centre, locate.Style.Colour, locate.Rings);
            foreach (var reaction in l.Reactions)
                React(canvas, reaction.At, reaction.Glyph, reaction.Size, reaction.Alpha);
            if (l.Pill is { } pill)
                this.Pill(canvas, pill.Text, pill.Alpha);
        }

        static readonly Lazy<SKTypeface> EmojiTypeface = new(() => SKTypeface.FromFamilyName("Segoe UI Emoji") ?? SKTypeface.Default);

        /// <summary>An audience's reaction, its emoji centred where it's floated to, at its alpha.</summary>
        static void React(SKCanvas canvas, DrawPoint at, string glyph, double size, double alpha)
        {
            using var font = new SKFont(EmojiTypeface.Value, (float)size);
            using var paint = new SKPaint { IsAntialias = true, Color = new SKColor(0, 0, 0, (byte)Math.Round(255 * Math.Clamp(alpha, 0, 1))) };
            canvas.DrawText(glyph, (float)at.X, (float)(at.Y + size * 0.35), SKTextAlign.Center, font, paint);
        }

        /// <summary>
        /// Finding the pointer: each ring in the tool's colour on a dark edge (so it reads on a light slide and a dark one),
        /// with a faint wash of the colour inside the widest, so the eye is drawn to it before it lands.
        /// </summary>
        static void Locate(SKCanvas canvas, DrawPoint at, Color colour, IReadOnlyList<(double Radius, double Alpha)> rings)
        {
            var (x, y) = ((float)at.X, (float)at.Y);
            if (rings.Count > 0)
            {
                using var wash = new SKPaint { Color = Ink(colour, 0.12 * rings[0].Alpha), IsAntialias = true };
                canvas.DrawCircle(x, y, (float)rings[0].Radius, wash);
            }
            using var edge = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = (float)(PointerLocate.Line + 3) };
            using var ring = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = (float)PointerLocate.Line };
            foreach (var (radius, alpha) in rings)
            {
                edge.Color = new SKColor(0, 0, 0, (byte)(102 * alpha));
                canvas.DrawCircle(x, y, (float)radius, edge);
                ring.Color = Ink(colour, alpha);
                canvas.DrawCircle(x, y, (float)radius, ring);
            }
        }

        static SKColor Ink(Color c, double alpha) => new((byte)(c.Red * 255), (byte)(c.Green * 255), (byte)(c.Blue * 255), (byte)Math.Clamp(alpha * 255, 0, 255));

        /// <summary>The monitor dimmed but for a soft circle on the pointer: clear inside, fading to the dim at its edge and beyond.</summary>
        void Spotlight(SKCanvas canvas, DrawPoint at, float radius)
        {
            var dim = new SKColor(0, 0, 0, (byte)(PointerTools.SpotlightDim * 255));
            var inner = (float)(1 - PointerTools.SpotlightFeather);
            // Clamp carries the last colour, the dim, on past the circle to the monitor's edges.
            using var shader = SKShader.CreateRadialGradient(new SKPoint((float)at.X, (float)at.Y), radius, [SKColors.Transparent, SKColors.Transparent, dim], [0, inner, 1], SKShaderTileMode.Clamp);
            using var paint = new SKPaint { Shader = shader, IsAntialias = true };
            canvas.DrawRect(SKRect.Create(0, 0, this.width / this.scale, this.height / this.scale), paint);
        }

        /// <summary>
        /// The loupe: the screen under it enlarged in a circle of <paramref name="r"/>, with a white rim edged in a dark
        /// hairline (so it reads on a white slide and a black one) and a soft shadow, and the zoom's readout while it shows.
        /// </summary>
        static void Loupe(SKCanvas canvas, DrawPoint at, float r, (SKImage Image, SKRect Frame)? picture, (string Text, double Alpha)? readout)
        {
            var centre = new SKPoint((float)at.X, (float)at.Y);
            using var shadow = SKImageFilter.CreateDropShadow(0, 4, 10, 10, new SKColor(0, 0, 0, 115));
            using var back = new SKPaint { Color = new SKColor(31, 31, 31), IsAntialias = true, ImageFilter = shadow };
            canvas.DrawCircle(centre, r, back);
            if (picture is { } p)
            {
                using var clip = new SKPathBuilder();
                clip.AddCircle(centre.X, centre.Y, r);
                using var path = clip.Detach();
                canvas.Save();
                canvas.ClipPath(path, antialias: true);
                canvas.DrawImage(p.Image, p.Frame, new SKSamplingOptions(SKCubicResampler.Mitchell));
                canvas.Restore();
            }
            using var edge = new SKPaint { Color = new SKColor(0, 0, 0, 77), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 1 };
            canvas.DrawCircle(centre, r + 0.5f, edge);
            using var rim = new SKPaint { Color = new SKColor(255, 255, 255, 242), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3 };
            canvas.DrawCircle(centre, r - 1.5f, rim);
            if (readout is not { } shown)
                return;
            // The zoom's readout ("2.5×"): white on a dark capsule, inside the loupe just above its bottom edge.
            using var font = new SKFont(PillTypeface.Value, 13);
            var metrics = font.Metrics;
            var width = font.MeasureText(shown.Text) + 16;
            var height = metrics.Descent - metrics.Ascent + 6;
            var x = centre.X - width / 2;
            var y = centre.Y + r - 14 - height;
            using var capsule = new SKPaint { Color = new SKColor(0, 0, 0, (byte)(179 * shown.Alpha)), IsAntialias = true };
            canvas.DrawRoundRect(SKRect.Create(x, y, width, height), height / 2, height / 2, capsule);
            using var ink = new SKPaint { Color = new SKColor(255, 255, 255, (byte)(255 * shown.Alpha)), IsAntialias = true };
            canvas.DrawText(shown.Text, x + 8, y + 3 - metrics.Ascent, SKTextAlign.Left, font, ink);
        }

        /// <summary>The laser: its trail thinning and fading behind it, then the dot itself, glowing in its colour.</summary>
        static void Laser(SKCanvas canvas, IReadOnlyList<(DrawPoint Point, double Fade)> trail, DrawPoint? at, DrawStyle style)
        {
            var dot = (float)style.Width;
            using var line = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round };
            for (var i = 1; i < trail.Count; i++)
            {
                var (from, _) = trail[i - 1];
                var (to, fade) = trail[i];
                line.Color = Ink(style.Colour, 0.8 * fade);
                line.StrokeWidth = (float)(dot * 0.6 * fade + 1);
                canvas.DrawLine((float)from.X, (float)from.Y, (float)to.X, (float)to.Y, line);
            }
            if (at is not { } p)
                return;
            using var glow = SKImageFilter.CreateDropShadow(0, 0, dot * 0.6f, dot * 0.6f, Ink(style.Colour, 1));
            using var fill = new SKPaint { Color = Ink(style.Colour, 1), IsAntialias = true, ImageFilter = glow };
            canvas.DrawCircle((float)p.X, (float)p.Y, dot / 2, fill);
            using var core = new SKPaint { Color = new SKColor(255, 255, 255, 217), IsAntialias = true };
            canvas.DrawCircle((float)p.X, (float)p.Y, dot / 6, core);
        }

        /// <summary>A click's ring: white with a dark edge, so it reads on a light slide and a dark one.</summary>
        static void Ripple(SKCanvas canvas, DrawPoint at, double radius, double alpha)
        {
            using var edge = new SKPaint { Color = new SKColor(0, 0, 0, (byte)(89 * alpha)), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 5 };
            canvas.DrawCircle((float)at.X, (float)at.Y, (float)radius, edge);
            using var ring = new SKPaint { Color = new SKColor(255, 255, 255, (byte)(242 * alpha)), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = 3 };
            canvas.DrawCircle((float)at.X, (float)at.Y, (float)radius, ring);
        }

        /// <summary>The keys' pill: white text on a dark pill, centred near the bottom of the monitor.</summary>
        void Pill(SKCanvas canvas, string text, double alpha)
        {
            using var font = new SKFont(PillTypeface.Value, 26);
            var metrics = font.Metrics;
            var width = font.MeasureText(text) + 40;
            var height = metrics.Descent - metrics.Ascent + 18;
            var x = (this.width / this.scale - width) / 2;
            var y = (float)(this.height / this.scale - InputEcho.PillBottom - height);
            using var background = new SKPaint { Color = new SKColor(0, 0, 0, (byte)(199 * alpha)), IsAntialias = true };
            canvas.DrawRoundRect(SKRect.Create(x, y, width, height), height / 2, height / 2, background);
            using var ink = new SKPaint { Color = new SKColor(255, 255, 255, (byte)(255 * alpha)), IsAntialias = true };
            canvas.DrawText(text, x + 20, y + 9 - metrics.Ascent, SKTextAlign.Left, font, ink);
        }

        /// <summary>
        /// The ruler, in points: its line in the tool's colour with a bar across each end and ticks along it every round number
        /// of the monitor's pixels, the box the drag spans in a faint dashed line, and the readout just past its end. All with
        /// a dark halo, so it reads on a light slide and a dark one.
        /// </summary>
        void Ruler(SKCanvas canvas, DrawShape shape)
        {
            var from = shape.Points[0];
            var to = shape.Points[^1];
            var reading = ScreenRuler.Measure(from, to, this.scale);
            using var halo = SKImageFilter.CreateDropShadow(0, 0, 1.5f, 1.5f, new SKColor(0, 0, 0, 128));
            using var paint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Butt, ImageFilter = halo };
            if (reading.Width >= 1 && reading.Height >= 1)
            {
                var box = DrawGeometry.Box(from, to);
                using var dash = SKPathEffect.CreateDash([4, 3], 0);
                paint.Color = Ink(shape.Style.Colour, 0.6);
                paint.StrokeWidth = 1;
                paint.PathEffect = dash;
                canvas.DrawRect(SKRect.Create((float)box.X, (float)box.Y, (float)box.Width, (float)box.Height), paint);
                paint.PathEffect = null;
            }
            paint.Color = Ink(shape.Style.Colour, 1);
            paint.StrokeWidth = (float)shape.Style.Width;
            using (var builder = new SKPathBuilder())
            {
                builder.MoveTo((float)from.X, (float)from.Y);
                builder.LineTo((float)to.X, (float)to.Y);
                foreach (var at in (ReadOnlySpan<double>)[0, reading.Points])
                {
                    var a = ScreenRuler.Along(from, to, at, -ScreenRuler.CapLength / 2);
                    var b = ScreenRuler.Along(from, to, at, ScreenRuler.CapLength / 2);
                    builder.MoveTo((float)a.X, (float)a.Y);
                    builder.LineTo((float)b.X, (float)b.Y);
                }
                using var line = builder.Detach();
                canvas.DrawPath(line, paint);
            }
            paint.StrokeWidth = 1;
            using (var builder = new SKPathBuilder())
            {
                foreach (var (at, major) in ScreenRuler.Ticks(reading.Points, this.scale))
                {
                    var a = ScreenRuler.Along(from, to, at, 0);
                    var b = ScreenRuler.Along(from, to, at, major ? ScreenRuler.MajorTickLength : ScreenRuler.TickLength);
                    builder.MoveTo((float)a.X, (float)a.Y);
                    builder.LineTo((float)b.X, (float)b.Y);
                }
                using var ticks = builder.Detach();
                canvas.DrawPath(ticks, paint);
            }
            this.RulerReadout(canvas, from, to, reading);
        }

        /// <summary>The ruler's readout: the distance over the box and the angle, white on a dark rounded box past the line's end.</summary>
        void RulerReadout(SKCanvas canvas, DrawPoint from, DrawPoint to, RulerReading reading)
        {
            // Windows' own name for its points: what a layout is measured in at any scale.
            var (distance, detail) = ScreenRuler.Label(reading, "epx");
            using var big = new SKFont(PillTypeface.Value, 15);
            using var small = new SKFont(DetailTypeface.Value, 11);
            var bigHeight = big.Metrics.Descent - big.Metrics.Ascent;
            var smallHeight = small.Metrics.Descent - small.Metrics.Ascent;
            var width = Math.Max(big.MeasureText(distance), small.MeasureText(detail)) + 20;
            var height = bigHeight + smallHeight + 12;
            var at = ScreenRuler.LabelAt(from, to, width, height, this.width / this.scale, this.height / this.scale);
            var x = (float)at.X;
            var y = (float)at.Y;
            using var background = new SKPaint { Color = new SKColor(0, 0, 0, 199), IsAntialias = true };
            canvas.DrawRoundRect(SKRect.Create(x, y, width, height), 8, 8, background);
            using var ink = new SKPaint { Color = SKColors.White, IsAntialias = true };
            canvas.DrawText(distance, x + 10, y + 6 - big.Metrics.Ascent, SKTextAlign.Left, big, ink);
            ink.Color = new SKColor(255, 255, 255, 204);
            canvas.DrawText(detail, x + 10, y + 6 + bigHeight - small.Metrics.Ascent, SKTextAlign.Left, small, ink);
        }

        /// <summary>The highlighter's stroke: one path in its see-through colour, so where it crosses itself is no darker.</summary>
        static void Highlight(SKCanvas canvas, DrawShape shape)
        {
            var width = (float)shape.Style.Width;
            var from = shape.Points[0];
            using var paint = new SKPaint
            {
                Color = Ink(shape.Style.Colour, DrawMarks.HighlighterAlpha),
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = width,
                StrokeCap = SKStrokeCap.Round,
                StrokeJoin = SKStrokeJoin.Round
            };
            if (shape.Points.All(p => p == from))
            {
                paint.Style = SKPaintStyle.Fill;
                canvas.DrawCircle((float)from.X, (float)from.Y, width / 2, paint);
                return;
            }
            using var builder = new SKPathBuilder();
            builder.MoveTo((float)from.X, (float)from.Y);
            foreach (var p in shape.Points.Skip(1))
                builder.LineTo((float)p.X, (float)p.Y);
            using var path = builder.Detach();
            canvas.DrawPath(path, paint);
        }

        /// <summary>A numbered badge: a disc in the tool's colour, ringed in white with a soft shadow, its number in black or white.</summary>
        static void Badge(SKCanvas canvas, DrawPoint at, DrawStyle style, int number)
        {
            var r = (float)style.Width;
            var (x, y) = ((float)at.X, (float)at.Y);
            using (var shadow = SKImageFilter.CreateDropShadow(0, 2, 4, 4, new SKColor(0, 0, 0, 102)))
            using (var disc = new SKPaint { Color = Ink(style.Colour, 1), IsAntialias = true, ImageFilter = shadow })
                canvas.DrawCircle(x, y, r, disc);
            using (var ring = new SKPaint { Color = new SKColor(255, 255, 255, 242), IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(2, r / 8) })
                canvas.DrawCircle(x, y, r - r / 16, ring);
            var text = Math.Max(1, number).ToString(System.Globalization.CultureInfo.InvariantCulture);
            using var font = new SKFont(PillTypeface.Value, r * (number > 9 ? 0.95f : 1.15f));
            using var ink = new SKPaint { Color = DrawMarks.DarkInk(style.Colour) ? SKColors.Black : SKColors.White, IsAntialias = true };
            var metrics = font.Metrics;
            canvas.DrawText(text, x, y - (metrics.Ascent + metrics.Descent) / 2, SKTextAlign.Center, font, ink);
        }

        /// <summary>
        /// The text tool's words on a rounded label in its colour, centred where it was put, a line at each new line, in
        /// black or white as reads best on the colour, with a soft shadow so the label stands off the slide.
        /// </summary>
        static void Label(SKCanvas canvas, DrawPoint at, DrawStyle style)
        {
            var lines = DrawMarks.Lines(style.Text);
            if (lines.Count == 0)
                return;
            using var font = new SKFont(PillTypeface.Value, (float)style.Width);
            var metrics = font.Metrics;
            var lineHeight = metrics.Descent - metrics.Ascent;
            var width = lines.Max(l => font.MeasureText(l));
            var (padAcross, padDown) = DrawMarks.LabelPadding(style.Width);
            var box = SKRect.Create((float)(at.X - width / 2 - padAcross), (float)(at.Y - lineHeight * lines.Count / 2 - padDown), (float)(width + padAcross * 2), (float)(lineHeight * lines.Count + padDown * 2));
            var corner = (float)Math.Min(style.Width * 0.4, box.Height / 2);
            using (var shadow = SKImageFilter.CreateDropShadow(0, 2, 6, 6, new SKColor(0, 0, 0, 102)))
            using (var fill = new SKPaint { Color = Ink(style.Colour, 1), IsAntialias = true, ImageFilter = shadow })
                canvas.DrawRoundRect(box, corner, corner, fill);
            using var ink = new SKPaint { Color = DrawMarks.DarkInk(style.Colour) ? SKColors.Black : SKColors.White, IsAntialias = true };
            for (var i = 0; i < lines.Count; i++)
                canvas.DrawText(lines[i], (float)at.X, (float)(box.Top + padDown + lineHeight * i - metrics.Ascent), SKTextAlign.Center, font, ink);
        }

        /// <summary>Each blur's picture of what's under it, pixelated, by the shape (kept by reference, as shapes may be alike).</summary>
        readonly Dictionary<DrawShape, SKImage> blurred = new(ReferenceEqualityComparer.Instance);

        /// <summary>The blur being dragged out, as one shape for as long as the drag lasts, so its picture is kept between ticks.</summary>
        DrawShape? draggedBlur;

        /// <summary>A blur is on this monitor, or being dragged out.</summary>
        public bool HasBlur => this.dragging is { Tool: DrawTool.Blur } || this.shapes.Any(s => s.Tool == DrawTool.Blur);

        /// <summary>The blurs on this monitor: those drawn, and the one being dragged out.</summary>
        IEnumerable<DrawShape> Blurs()
        {
            foreach (var shape in this.shapes.Where(s => s.Tool == DrawTool.Blur))
                yield return shape;
            if (this.dragging is { Tool: DrawTool.Blur } drag)
                yield return this.draggedBlur is { } shown && ReferenceEquals(shown.Points, drag.Points) ? shown : this.draggedBlur = new DrawShape(drag.Tool, drag.Style, drag.Points);
        }

        /// <summary>Lets go of the pictures of blurs that are gone (cleared, discarded); the blurs still here.</summary>
        public List<DrawShape> ForgetBlurs()
        {
            var blurs = this.Blurs().ToList();
            foreach (var gone in this.blurred.Keys.Where(k => !blurs.Any(b => ReferenceEquals(b, k))).ToList())
            {
                this.blurred[gone].Dispose();
                this.blurred.Remove(gone);
            }
            return blurs;
        }

        /// <summary>
        /// A new picture for each blur: a <c>BitBlt</c> of the monitor's pixels without <c>CAPTUREBLT</c>, so these sheets
        /// (and the blur on them) are left out, shrunk to <see cref="DrawMarks.Blocks"/> so each block is the average of what's
        /// under it; then drawn again.
        /// </summary>
        public void RefreshBlurs()
        {
            var blurs = this.ForgetBlurs();
            var changed = false;
            foreach (var blur in blurs.Where(b => DrawGeometry.Distance(b.Points[0], b.Points[^1]) >= DrawGeometry.MinDrag))
            {
                var box = DrawGeometry.Box(blur.Points[0], blur.Points[^1]);
                var x = this.bounds.Left + (int)Math.Floor(box.X * this.scale);
                var y = this.bounds.Top + (int)Math.Floor(box.Y * this.scale);
                var width = Math.Max(1, (int)Math.Ceiling(box.Width * this.scale));
                var height = Math.Max(1, (int)Math.Ceiling(box.Height * this.scale));
                using var full = Grab(x, y, width, height);
                if (full == null)
                    continue;
                var (across, down) = DrawMarks.Blocks(box.Width, box.Height, blur.Style.Width);
                using var small = SKSurface.Create(new SKImageInfo(across, down, SKColorType.Bgra8888, SKAlphaType.Premul));
                if (small == null)
                    continue;
                small.Canvas.DrawImage(full, SKRect.Create(across, down), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
                var picture = small.Snapshot();
                if (this.blurred.Remove(blur, out var old))
                    old.Dispose();
                this.blurred[blur] = picture;
                changed = true;
            }
            if (changed)
                this.Render();
        }

        /// <summary>The screen's pixels in a box, without the layered windows over it; null if it couldn't be read.</summary>
        static SKImage? Grab(int x, int y, int width, int height)
        {
            var header = new BitmapInfoHeader { Size = Marshal.SizeOf<BitmapInfoHeader>(), Width = width, Height = -height, Planes = 1, BitCount = 32 };
            var screen = GetDC(IntPtr.Zero);
            var memory = CreateCompatibleDC(screen);
            var bitmap = CreateDIBSection(screen, ref header, 0, out var bits, IntPtr.Zero, 0);
            var old = SelectObject(memory, bitmap);
            var copied = BitBlt(memory, 0, 0, width, height, screen, x, y, SrcCopy);
            ReleaseDC(IntPtr.Zero, screen);
            // BitBlt leaves the alpha empty: the picture is opaque.
            var image = copied ? SKImage.FromPixelCopy(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque), bits, width * 4) : null;
            SelectObject(memory, old);
            DeleteObject(bitmap);
            DeleteDC(memory);
            return image;
        }

        /// <summary>A blur: its pixelated picture, blocks left square, or a grey veil until its first picture comes.</summary>
        void DrawBlur(SKCanvas canvas, DrawShape blur)
        {
            var box = DrawGeometry.Box(blur.Points[0], blur.Points[^1]);
            var rect = SKRect.Create((float)box.X, (float)box.Y, (float)box.Width, (float)box.Height);
            if (this.blurred.TryGetValue(blur, out var picture))
            {
                canvas.DrawImage(picture, rect, new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None));
                return;
            }
            using var veil = new SKPaint { Color = new SKColor(128, 128, 128, 217) };
            canvas.DrawRect(rect, veil);
        }

        /// <summary>One shape, in points, with a soft shadow under it so it reads on a light slide and a dark one.</summary>
        static void Draw(SKCanvas canvas, DrawShape shape, int number = 0)
        {
            var points = shape.Points;
            if (points.Count == 0 || shape.Tool == DrawTool.Blur)
                return;
            if (shape.Tool == DrawTool.Highlighter)
            {
                Highlight(canvas, shape);
                return;
            }
            if (shape.Tool == DrawTool.Steps)
            {
                Badge(canvas, points[^1], shape.Style, number);
                return;
            }
            if (shape.Tool == DrawTool.Text)
            {
                Label(canvas, points[^1], shape.Style);
                return;
            }
            var c = shape.Style.Colour;
            var width = (float)shape.Style.Width;
            using var shadow = SKImageFilter.CreateDropShadow(0, 1, 2, 2, new SKColor(0, 0, 0, 90));
            using var paint = new SKPaint
            {
                Color = new SKColor((byte)(c.Red * 255), (byte)(c.Green * 255), (byte)(c.Blue * 255), (byte)(c.Alpha * 255)),
                IsAntialias = true,
                Style = SKPaintStyle.Stroke,
                StrokeWidth = width,
                StrokeCap = SKStrokeCap.Round,
                StrokeJoin = SKStrokeJoin.Round,
                ImageFilter = shadow
            };

            var from = points[0];
            var to = points[^1];
            switch (shape.Tool)
            {
                case DrawTool.Pen when points.All(p => p == from):
                    // A click: a dot the line's width across.
                    paint.Style = SKPaintStyle.Fill;
                    canvas.DrawCircle((float)from.X, (float)from.Y, width / 2, paint);
                    break;
                case DrawTool.Pen:
                    using (var builder = new SKPathBuilder())
                    {
                        builder.MoveTo((float)from.X, (float)from.Y);
                        foreach (var p in points.Skip(1))
                            builder.LineTo((float)p.X, (float)p.Y);
                        using var path = builder.Detach();
                        canvas.DrawPath(path, paint);
                    }
                    break;
                case DrawTool.Arrow:
                    if (DrawGeometry.Distance(from, to) < 1)
                        break;
                    var (left, right, end) = DrawGeometry.ArrowHead(from, to, shape.Style.Width);
                    canvas.DrawLine((float)from.X, (float)from.Y, (float)end.X, (float)end.Y, paint);
                    using (var builder = new SKPathBuilder())
                    {
                        builder.MoveTo((float)to.X, (float)to.Y);
                        builder.LineTo((float)left.X, (float)left.Y);
                        builder.LineTo((float)right.X, (float)right.Y);
                        builder.Close();
                        using var head = builder.Detach();
                        paint.Style = SKPaintStyle.StrokeAndFill;
                        canvas.DrawPath(head, paint);
                    }
                    break;
                case DrawTool.Circle:
                    var oval = DrawGeometry.Box(from, to);
                    canvas.DrawOval(SKRect.Create((float)oval.X, (float)oval.Y, (float)oval.Width, (float)oval.Height), paint);
                    break;
                case DrawTool.Rectangle:
                    var box = DrawGeometry.Box(from, to);
                    canvas.DrawRect(SKRect.Create((float)box.X, (float)box.Y, (float)box.Width, (float)box.Height), paint);
                    break;
            }
        }

        public void Dispose()
        {
            Live.TryRemove(this.Window, out _);
            DestroyWindow(this.Window);
            this.surface.Dispose();
            SelectObject(this.memory, this.old);
            DeleteObject(this.bitmap);
            DeleteDC(this.memory);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Win32
    // ---------------------------------------------------------------------------------------------

    const uint WmApp = 0x8000;
    const uint WmDisplayChange = 0x007E;
    const uint WmMouseActivate = 0x0021;
    const uint WmDpiChanged = 0x02E0;
    const uint WmTimer = 0x0113;
    const uint WmMouseMove = 0x0200;
    const uint WmLButtonDown = 0x0201;
    const uint WmLButtonUp = 0x0202;
    const uint WmRButtonDown = 0x0204;
    const uint WmMButtonDown = 0x0207;
    const uint WmMouseWheel = 0x020A;
    const uint WmRButtonUp = 0x0205;
    const int MouseLowLevel = 14;
    const uint SrcCopy = 0x00CC0020;
    const int MaNoActivate = 3;
    const long MkShift = 0x0004;
    const uint Popup = 0x80000000;
    const uint ExLayered = 0x00080000;
    const uint ExTransparent = 0x00000020;
    const uint ExTopmost = 0x00000008;
    const uint ExToolWindow = 0x00000080;
    const uint ExNoActivate = 0x08000000;
    const int GwlExStyle = -20;
    const int ShowNoActivate = 4;
    const int CrossCursor = 32515;
    const uint SwpNoSize = 0x0001;
    const uint SwpNoMove = 0x0002;
    const uint SwpNoActivate = 0x0010;
    const uint SwpFrameChanged = 0x0020;
    const byte AcSrcOver = 0;
    const byte AcSrcAlpha = 1;
    const uint UlwAlpha = 2;
    const int EffectiveDpi = 0;
    static readonly IntPtr RenderTimer = 1;
    static readonly IntPtr EscapeTimer = 2;
    static readonly IntPtr FrameTimer = 3;
    static readonly IntPtr BlurTimer = 4;
    static readonly IntPtr VkEscape = 0x1B;
    static readonly IntPtr VkLeftControl = 0xA2;
    static readonly IntPtr HwndTopmost = -1;
    static readonly IntPtr PerMonitorAwareV2 = -4;
    static readonly IntPtr MessageOnly = -3;

    [StructLayout(LayoutKind.Sequential)]
    struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Point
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

    [StructLayout(LayoutKind.Sequential)]
    struct MouseHookInfo
    {
        public Point Point;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public IntPtr Extra;
    }

    delegate IntPtr WindowProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    static extern IntPtr SetWindowsHookEx(int hook, HookProc procedure, IntPtr module, uint threadId);

    [DllImport("user32.dll")]
    static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    static extern bool GetCursorPos(out Point point);

    [DllImport("gdi32.dll")]
    static extern bool BitBlt(IntPtr destination, int x, int y, int width, int height, IntPtr source, int sourceX, int sourceY, uint operation);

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
    static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    static extern IntPtr GetWindowLongPtr(IntPtr window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);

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
    static extern bool UpdateLayeredWindow(IntPtr window, IntPtr screen, ref Point position, ref Size size, IntPtr source, ref Point sourcePosition, uint key, ref BlendFunction blend, uint flags);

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

    [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", CharSet = CharSet.Unicode)]
    static extern IntPtr GetModuleHandle(string? name);

    [DllImport("shcore.dll")]
    static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);
}

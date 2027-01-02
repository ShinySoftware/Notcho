using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Notcho.Deck;
using Notcho.Platform;

namespace Notcho.Windows;

/// <summary>
/// The Keyboard and Mouse feature's hold on the keyboard and mouse on Windows, so a PC's own keyboard and mouse can drive
/// the person's other computers. Capturing is a low-level keyboard hook and a low-level mouse hook (<c>WH_KEYBOARD_LL</c>,
/// <c>WH_MOUSE_LL</c>) that swallow every key, click, scroll and move, handing each on, while Raw Input (<c>WM_INPUT</c>)
/// gives the mouse's own movement, which keeps coming with the pointer held still. The pointer stays where it crossed,
/// hidden under a tiny window of Notcho's that has no cursor. Watching the edges is Raw Input alone, where the pointer is
/// read beside each movement, so a push against an edge it can't pass is still seen; watching the person's own hands on a
/// PC being driven is the two hooks taking nothing, passing over what Notcho posted (<see cref="WindowsRemoteInput.PostedMark"/>
/// in each event's <c>dwExtraInfo</c>). Windows asks for nothing to be allowed.
/// </summary>
/// <remarks>
/// <para>
/// The hooks, the windows and a timer live on one thread of their own with its own message loop, per-monitor DPI aware,
/// so a busy UI thread never holds up the keyboard and every place is in pixels, as the displays' frames are. The capture
/// keeps its own limit, pushed on by the feature as the other computer answers: the timer looks at it ten times a second
/// and, past it, lets everything through, shows the pointer where it was and raises <see cref="Ended"/>, even if Notcho's
/// UI thread has stopped answering. The pointer is held by putting it back, never by <c>ClipCursor</c>, which would
/// outlast this thread if it ever stopped. Windows also quietly takes away a hook that's too slow, which lets input
/// through rather than leaving it stuck.
/// </para>
/// <para>
/// Keys go by their virtual key and extended flag (<see cref="InputKeys.FromWindows"/>), so a key's place travels; the
/// left Ctrl Windows makes up ahead of AltGr isn't sent, as the other computer's own layout decides what AltGr types. A
/// key let go of goes through here as well as on, as on a Mac, so one held as the pointer crossed doesn't stay down; so
/// does a button held from before (<see cref="CapturedButtons"/>). Moves are the mouse's counts times Windows' pointer
/// speed (<see cref="RawPointerMotion"/>), in points (pixels over the largest display scale, as the feature measures
/// this PC's screens). Every call into Windows is a <c>LibraryImport</c> with blittable arguments and function
/// pointers, so NativeAOT needs no marshalling stubs. Untried on a PC: written and type-checked on a Mac.
/// </para>
/// </remarks>
[Singleton]
sealed unsafe partial class WindowsInputCapture : IInputCapture
{
    /// <summary>How often the thread looks at the limit and holds the pointer where it is.</summary>
    const uint TickMilliseconds = 100;

    /// <summary>The window the pointer hides under, in pixels a side.</summary>
    const int CoverSize = 64;

    /// <summary>The one capture, for the unmanaged callbacks.</summary>
    static WindowsInputCapture? current;

    static readonly Lazy<IntPtr> ClassName = new(Register);

    readonly ConcurrentQueue<Action> work = new();
    readonly Lock gate = new();
    // Only touched on the capture's thread.
    readonly RawPointerMotion motion = new();
    readonly CapturedButtons buttons = new();
    Thread? thread;
    IntPtr sink;
    IntPtr cover;
    IntPtr keyboardHook;
    IntPtr mouseHook;
    bool rawInput;
    NativePoint parked;
    double speed = 1;
    double unitsPerPoint = 1;
    /// <summary>When the capture lets everything through and goes, on <see cref="Environment.TickCount64"/>'s clock.</summary>
    long deadline;
    volatile bool capturing;
    volatile bool watchingPointer;
    volatile bool watchingHands;
    /// <summary>Who wants the person's own hands watched: the KVM's guest, the Assistant driving.</summary>
    readonly HashSet<string> handsOwners = [];
    const string KvmOwner = "Kvm";

    public WindowsInputCapture() => current = this;

    public event Action<PointerMove>? PointerMoved;

    public event Action? OwnInput;

    public event Action<CapturedInput>? Captured;

    public event EventHandler? Ended;

    public bool IsSupported => true;

    public bool IsTrusted => true;

    public void RequestTrust()
    {
    }

    public bool IsCapturing => this.capturing;

    bool PastLimit => Environment.TickCount64 >= Interlocked.Read(ref this.deadline);

    bool OnThread => this.thread != null && Thread.CurrentThread == this.thread;

    // ---------------------------------------------------------------------------------------------
    // Watching
    // ---------------------------------------------------------------------------------------------

    public bool WatchPointer(bool on)
    {
        this.watchingPointer = on;
        return this.Invoke(this.Apply, false);
    }

    public bool WatchOwnInput(bool on) => this.WatchOwnInput(KvmOwner, on);

    public bool CanWatchOwnInput => true;

    public bool WatchOwnInput(string owner, bool on)
    {
        lock (this.handsOwners)
        {
            if (on)
                this.handsOwners.Add(owner);
            else
                this.handsOwners.Remove(owner);
            this.watchingHands = this.handsOwners.Count > 0;
        }
        return this.Invoke(this.Apply, false);
    }

    // ---------------------------------------------------------------------------------------------
    // Capturing
    // ---------------------------------------------------------------------------------------------

    public bool Start(TimeSpan limit)
    {
        this.Stop();
        this.Extend(limit);
        return this.Invoke(() =>
        {
            GetCursorPos(out this.parked);
            this.speed = RawPointerMotion.SpeedMultiplier(PointerSpeed());
            this.unitsPerPoint = LargestScale();
            this.motion.Reset();
            this.buttons.Clear();
            this.capturing = true;
            if (!this.Apply() || this.keyboardHook == IntPtr.Zero || this.mouseHook == IntPtr.Zero || !this.rawInput)
            {
                // Nothing half taken: the hooks that did go in come out again.
                this.capturing = false;
                this.Apply();
                return false;
            }
            this.ShowCover();
            return true;
        }, false);
    }

    public void Extend(TimeSpan limit) => Interlocked.Exchange(ref this.deadline, Environment.TickCount64 + (long)limit.TotalMilliseconds);

    public void Stop(Microsoft.Maui.Graphics.Point? pointer = null)
    {
        if (this.thread == null)
            return;
        this.Invoke(() =>
        {
            this.EndCapture(pointer);
            return true;
        }, false);
    }

    /// <summary>
    /// On the capture's thread: nothing taken from now, the cover gone and the pointer shown at <paramref name="pointer"/>
    /// or where it crossed. The hooks come out on the loop's next turn, as this may be inside one of them.
    /// </summary>
    void EndCapture(Microsoft.Maui.Graphics.Point? pointer)
    {
        if (!this.capturing)
            return;
        this.capturing = false;
        this.HideCover();
        var at = pointer is { } p ? new NativePoint { X = (int)Math.Round(p.X), Y = (int)Math.Round(p.Y) } : this.parked;
        SetCursorPos(at.X, at.Y);
        this.buttons.Clear();
        this.Post(() => this.Apply());
    }

    /// <summary>
    /// On the capture's thread: the hooks in while anything needs them (a capture, or the person's own hands watched),
    /// and Raw Input while the edges are watched or a capture runs; out otherwise. False when one that's needed couldn't go in.
    /// </summary>
    bool Apply()
    {
        var hooks = this.capturing || this.watchingHands;
        var raw = this.capturing || this.watchingPointer;
        var module = GetModuleHandle(IntPtr.Zero);
        if (hooks && this.keyboardHook == IntPtr.Zero)
            this.keyboardHook = SetWindowsHookEx(WhKeyboardLl, (IntPtr)(delegate* unmanaged<int, IntPtr, IntPtr, IntPtr>)&OnKeyboard, module, 0);
        if (hooks && this.mouseHook == IntPtr.Zero)
            this.mouseHook = SetWindowsHookEx(WhMouseLl, (IntPtr)(delegate* unmanaged<int, IntPtr, IntPtr, IntPtr>)&OnMouse, module, 0);
        if (!hooks)
            this.Unhook();
        if (raw != this.rawInput)
            this.rawInput = Register(raw ? this.sink : IntPtr.Zero, raw) && raw;
        var hooked = !hooks || (this.keyboardHook != IntPtr.Zero && this.mouseHook != IntPtr.Zero);
        return hooked && raw == this.rawInput;
    }

    void Unhook()
    {
        if (this.keyboardHook != IntPtr.Zero)
            UnhookWindowsHookEx(this.keyboardHook);
        if (this.mouseHook != IntPtr.Zero)
            UnhookWindowsHookEx(this.mouseHook);
        this.keyboardHook = IntPtr.Zero;
        this.mouseHook = IntPtr.Zero;
    }

    /// <summary>The mouse's movement from Raw Input, for whichever site of ours is asking (the sink window) or none.</summary>
    static bool Register(IntPtr target, bool on)
    {
        var device = new RawInputDevice
        {
            UsagePage = 0x01,
            Usage = 0x02,
            Flags = on ? RideVInputSink : RideVRemove,
            Target = on ? target : IntPtr.Zero
        };
        return RegisterRawInputDevices(&device, 1, (uint)sizeof(RawInputDevice));
    }

    // ---------------------------------------------------------------------------------------------
    // The pointer, hidden and held
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// A tiny window that's all but clear, topmost and never activated, with no cursor of its own, put under the pointer:
    /// the pointer hides over it. The mouse hook keeps the pointer from leaving it.
    /// </summary>
    void ShowCover()
    {
        this.HideCover();
        var title = Marshal.StringToHGlobalUni("Notcho keyboard and mouse");
        try
        {
            this.cover = CreateWindowEx(ExLayered | ExTopmost | ExToolWindow | ExNoActivate, ClassName.Value, title, Popup,
                this.parked.X - CoverSize / 2, this.parked.Y - CoverSize / 2, CoverSize, CoverSize, IntPtr.Zero, IntPtr.Zero, GetModuleHandle(IntPtr.Zero), IntPtr.Zero);
        }
        finally
        {
            Marshal.FreeHGlobal(title);
        }
        if (this.cover == IntPtr.Zero)
            return;
        // Not quite clear: a fully clear layered window would let the pointer through to the one below, cursor and all.
        SetLayeredWindowAttributes(this.cover, 0, 1, LwaAlpha);
        ShowWindow(this.cover, ShowNoActivate);
        // Put on it again, so Windows asks the cover for its cursor.
        SetCursorPos(this.parked.X, this.parked.Y);
    }

    void HideCover()
    {
        if (this.cover == IntPtr.Zero)
            return;
        DestroyWindow(this.cover);
        this.cover = IntPtr.Zero;
    }

    /// <summary>The pointer back where it crossed, if anything moved it (a tablet, another app's input, Windows itself).</summary>
    void Hold()
    {
        if (GetCursorPos(out var at) && (at.X != this.parked.X || at.Y != this.parked.Y))
            SetCursorPos(this.parked.X, this.parked.Y);
    }

    // ---------------------------------------------------------------------------------------------
    // The thread
    // ---------------------------------------------------------------------------------------------

    /// <summary>Runs on the capture's thread and waits for it, starting the thread the first time; inline when already on it.</summary>
    T Invoke<T>(Func<T> action, T fallback)
    {
        if (this.OnThread)
            return action();
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        this.Post(() =>
        {
            try
            {
                done.TrySetResult(action());
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Keyboard and Mouse: {ex}");
                done.TrySetResult(fallback);
            }
        });
        return done.Task.Wait(TimeSpan.FromSeconds(2)) ? done.Task.Result : fallback;
    }

    void Post(Action action)
    {
        this.work.Enqueue(action);
        lock (this.gate)
        {
            if (this.thread == null)
            {
                using var ready = new ManualResetEventSlim();
                var worker = new Thread(() => this.Loop(ready)) { IsBackground = true, Name = "Notcho keyboard and mouse" };
                worker.SetApartmentState(ApartmentState.STA);
                this.thread = worker;
                worker.Start();
                ready.Wait(TimeSpan.FromSeconds(5));
            }
        }
        PostMessage(this.sink, WmApp, IntPtr.Zero, IntPtr.Zero);
    }

    void Loop(ManualResetEventSlim ready)
    {
        SetThreadDpiAwarenessContext(PerMonitorAwareV2);
        var title = Marshal.StringToHGlobalUni("Notcho keyboard and mouse sink");
        // A hidden top-level window rather than a message-only one: Raw Input's sink needs a window to send to.
        this.sink = CreateWindowEx(ExToolWindow, ClassName.Value, title, Popup, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, GetModuleHandle(IntPtr.Zero), IntPtr.Zero);
        Marshal.FreeHGlobal(title);
        SetTimer(this.sink, 1, TickMilliseconds, IntPtr.Zero);
        ready.Set();
        while (GetMessage(out var message, IntPtr.Zero, 0, 0) > 0)
        {
            TranslateMessage(in message);
            DispatchMessage(in message);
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
                // Thrown on this thread it would take the app down.
                System.Diagnostics.Debug.WriteLine($"Keyboard and Mouse: {ex}");
            }
        }
    }

    /// <summary>Ten times a second: past the limit, everything goes through and the pointer comes back; else it's held.</summary>
    void Tick()
    {
        if (!this.capturing)
            return;
        if (!this.PastLimit)
        {
            this.Hold();
            return;
        }
        this.EndCapture(null);
        this.Ended?.Invoke(this, EventArgs.Empty);
    }

    // ---------------------------------------------------------------------------------------------
    // The hooks
    // ---------------------------------------------------------------------------------------------

    /// <summary>A key, on the capture's thread. Nonzero keeps it from every app.</summary>
    IntPtr Keyboard(int code, IntPtr wParam, IntPtr lParam)
    {
        var info = (KbdLlHookStruct*)lParam;
        if (this.capturing && !this.PastLimit)
        {
            var up = (info->Flags & LlkhfUp) != 0;
            if (Read(info) is { } key)
                this.Captured?.Invoke(CapturedInput.Press(key, !up));
            // An up goes through as well: a key held as the pointer crossed would otherwise stay down here.
            return up ? CallNextHookEx(IntPtr.Zero, code, wParam, lParam) : 1;
        }
        if (this.watchingHands && info->ExtraInfo != WindowsRemoteInput.PostedMark)
            this.OwnInput?.Invoke();
        return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    /// <summary>A key as one to hand on, or null for one that isn't (AltGr's made-up Ctrl, a key no other system has).</summary>
    static InputKey? Read(KbdLlHookStruct* info)
    {
        if (info->ScanCode == AltGrControlScan || info->VkCode is 0 or > 0xFE)
            return null;
        return InputKeys.FromWindows((ushort)info->VkCode, (info->Flags & LlkhfExtended) != 0);
    }

    /// <summary>A click, a scroll or a move, on the capture's thread. Nonzero keeps it from every app.</summary>
    IntPtr Mouse(int code, IntPtr wParam, IntPtr lParam)
    {
        var info = (MsllHookStruct*)lParam;
        var message = (uint)wParam;
        if (this.capturing && !this.PastLimit)
            return this.Take(message, info) ? 1 : CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        if (this.watchingHands && info->ExtraInfo != WindowsRemoteInput.PostedMark)
            this.OwnInput?.Invoke();
        return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    /// <summary>A mouse event while capturing: handed on, and true to keep it back. A move is kept back only: Raw Input says how far.</summary>
    bool Take(uint message, MsllHookStruct* info)
    {
        var wheel = (short)(info->MouseData >> 16);
        switch (message)
        {
            case WmMouseMove:
                return true;
            case WmMouseWheel:
                // A notch is 120, positive away from the person; the page moves the other way.
                this.Captured?.Invoke(CapturedInput.Scroll(0, -wheel / 120.0, true));
                return true;
            case WmMouseHWheel:
                this.Captured?.Invoke(CapturedInput.Scroll(wheel / 120.0, 0, true));
                return true;
        }
        if (Button(message, wheel) is not { } click)
            return true;
        if (!this.buttons.Take(click.Which, click.Down))
            return false;
        this.Captured?.Invoke(CapturedInput.Click(click.Which, click.Down));
        return true;
    }

    /// <summary>Which button a message is about (0 left, 1 right, 2 middle, 3 back, 4 forward), and whether it went down.</summary>
    static (int Which, bool Down)? Button(uint message, short data) => message switch
    {
        WmLButtonDown => (0, true),
        WmLButtonUp => (0, false),
        WmRButtonDown => (1, true),
        WmRButtonUp => (1, false),
        WmMButtonDown => (2, true),
        WmMButtonUp => (2, false),
        // XBUTTON1 is back, XBUTTON2 forward.
        WmXButtonDown when data is 1 or 2 => (data + 2, true),
        WmXButtonUp when data is 1 or 2 => (data + 2, false),
        _ => null
    };

    /// <summary>The mouse's own movement: sent on while capturing (the pointer held where it is), else for the edges.</summary>
    void Raw(IntPtr handle)
    {
        var size = (uint)sizeof(RawInput);
        RawInput input;
        if (GetRawInputData(handle, RidInput, &input, &size, (uint)sizeof(RawInputHeader)) == unchecked((uint)-1) || input.Header.Type != RimTypeMouse)
            return;
        var mouse = input.Mouse;
        var (dx, dy) = (mouse.Flags & MouseMoveAbsolute) != 0
            ? this.motion.Absolute(mouse.LastX, mouse.LastY, VirtualWidth(mouse.Flags), VirtualHeight(mouse.Flags))
            : this.motion.Relative(mouse.LastX, mouse.LastY, this.speed);
        if (dx == 0 && dy == 0)
            return;
        if (this.capturing && !this.PastLimit)
        {
            this.Captured?.Invoke(CapturedInput.Move(dx / this.unitsPerPoint, dy / this.unitsPerPoint));
            this.Hold();
            return;
        }
        if (this.watchingPointer && !this.capturing && GetCursorPos(out var at))
            this.PointerMoved?.Invoke(new PointerMove(new Microsoft.Maui.Graphics.Point(at.X, at.Y), dx, dy));
    }

    static double VirtualWidth(ushort flags)
        => GetSystemMetrics((flags & MouseVirtualDesktop) != 0 ? SmCxVirtualScreen : SmCxScreen);

    static double VirtualHeight(ushort flags)
        => GetSystemMetrics((flags & MouseVirtualDesktop) != 0 ? SmCyVirtualScreen : SmCyScreen);

    [UnmanagedCallersOnly]
    static IntPtr OnKeyboard(int code, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (code >= 0 && current is { } self)
                return self.Keyboard(code, wParam, lParam);
        }
        catch
        {
            // Nothing may escape into Windows; a key that can't be read goes on as it was.
        }
        return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    [UnmanagedCallersOnly]
    static IntPtr OnMouse(int code, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (code >= 0 && current is { } self)
                return self.Mouse(code, wParam, lParam);
        }
        catch
        {
            // As for keys.
        }
        return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    [UnmanagedCallersOnly]
    static IntPtr Dispatch(IntPtr window, uint message, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (current is { } self)
            {
                switch (message)
                {
                    case WmApp when window == self.sink:
                        self.RunQueued();
                        return IntPtr.Zero;
                    case WmTimer when window == self.sink:
                        self.Tick();
                        return IntPtr.Zero;
                    case WmInput when window == self.sink:
                        self.Raw(lParam);
                        // Windows frees the input's buffer in the default procedure.
                        break;
                    case WmSetCursor when window == self.cover:
                        SetCursor(IntPtr.Zero);
                        return 1;
                    case WmMouseActivate:
                        return MaNoActivate;
                }
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Keyboard and Mouse: {ex}");
        }
        return DefWindowProc(window, message, wParam, lParam);
    }

    static IntPtr Register()
    {
        // Kept for the life of the app: Windows reads the class name through this pointer.
        var name = Marshal.StringToHGlobalUni("NotchoKeyboardMouse");
        var info = new WindowClass
        {
            Size = sizeof(WindowClass),
            Procedure = (IntPtr)(delegate* unmanaged<IntPtr, uint, IntPtr, IntPtr, IntPtr>)&Dispatch,
            Instance = GetModuleHandle(IntPtr.Zero),
            // No cursor of its own: the pointer over the cover is hidden.
            Cursor = IntPtr.Zero,
            ClassName = name
        };
        RegisterClassEx(in info);
        return name;
    }

    /// <summary>Windows' pointer speed from Settings, 1 to 20 (10 when it can't be read).</summary>
    static int PointerSpeed()
    {
        var speed = 10;
        return SystemParametersInfo(SpiGetMouseSpeed, 0, &speed, 0) ? speed : 10;
    }

    /// <summary>The largest display scale, as the feature counts this PC's pixels to a point.</summary>
    static double LargestScale()
    {
        var scales = new List<double>();
        var handle = GCHandle.Alloc(scales);
        try
        {
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, &OnMonitor, GCHandle.ToIntPtr(handle));
        }
        finally
        {
            handle.Free();
        }
        return scales.Count > 0 ? scales.Max() : 1;
    }

    [UnmanagedCallersOnly]
    static int OnMonitor(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr data)
    {
        try
        {
            var scales = (List<double>)GCHandle.FromIntPtr(data).Target!;
            if (GetDpiForMonitor(monitor, EffectiveDpi, out var dpi, out _) == 0 && dpi > 0)
                scales.Add(dpi / 96.0);
        }
        catch
        {
            // A monitor that can't be read counts as unscaled.
        }
        return 1;
    }

    // ---------------------------------------------------------------------------------------------
    // Win32
    // ---------------------------------------------------------------------------------------------

    const int WhKeyboardLl = 13;
    const int WhMouseLl = 14;
    const uint LlkhfExtended = 0x01;
    const uint LlkhfUp = 0x80;
    /// <summary>The scan code of the left Ctrl Windows sends ahead of AltGr on layouts that have it.</summary>
    const uint AltGrControlScan = 0x21D;
    const uint WmApp = 0x8000;
    const uint WmTimer = 0x0113;
    const uint WmInput = 0x00FF;
    const uint WmSetCursor = 0x0020;
    const uint WmMouseActivate = 0x0021;
    const uint WmMouseMove = 0x0200;
    const uint WmLButtonDown = 0x0201;
    const uint WmLButtonUp = 0x0202;
    const uint WmRButtonDown = 0x0204;
    const uint WmRButtonUp = 0x0205;
    const uint WmMButtonDown = 0x0207;
    const uint WmMButtonUp = 0x0208;
    const uint WmMouseWheel = 0x020A;
    const uint WmXButtonDown = 0x020B;
    const uint WmXButtonUp = 0x020C;
    const uint WmMouseHWheel = 0x020E;
    const int MaNoActivate = 3;
    const uint Popup = 0x80000000;
    const uint ExLayered = 0x00080000;
    const uint ExTopmost = 0x00000008;
    const uint ExToolWindow = 0x00000080;
    const uint ExNoActivate = 0x08000000;
    const int ShowNoActivate = 4;
    const uint LwaAlpha = 0x2;
    const uint RideVRemove = 0x00000001;
    const uint RideVInputSink = 0x00000100;
    const uint RidInput = 0x10000003;
    const uint RimTypeMouse = 0;
    const ushort MouseMoveAbsolute = 0x01;
    const ushort MouseVirtualDesktop = 0x02;
    const int SmCxScreen = 0;
    const int SmCyScreen = 1;
    const int SmCxVirtualScreen = 78;
    const int SmCyVirtualScreen = 79;
    const uint SpiGetMouseSpeed = 0x0070;
    const int EffectiveDpi = 0;
    static readonly IntPtr PerMonitorAwareV2 = -4;

    [StructLayout(LayoutKind.Sequential)]
    struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct KbdLlHookStruct
    {
        public uint VkCode;
        public uint ScanCode;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MsllHookStruct
    {
        public NativePoint Point;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct RawInputDevice
    {
        public ushort UsagePage;
        public ushort Usage;
        public uint Flags;
        public IntPtr Target;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct RawInputHeader
    {
        public uint Type;
        public uint Size;
        public IntPtr Device;
        public IntPtr WParam;
    }

    /// <summary>RAWMOUSE: the flags, the buttons' changes (unused here), the movement, and the device's own extra.</summary>
    [StructLayout(LayoutKind.Sequential)]
    struct RawMouse
    {
        public ushort Flags;
        public ushort Padding;
        public ushort ButtonFlags;
        public ushort ButtonData;
        public uint RawButtons;
        public int LastX;
        public int LastY;
        public uint ExtraInformation;
    }

    /// <summary>RAWINPUT for a mouse: the header, then the mouse (a keyboard's or a HID's are never asked for).</summary>
    [StructLayout(LayoutKind.Sequential)]
    struct RawInput
    {
        public RawInputHeader Header;
        public RawMouse Mouse;
    }

    [StructLayout(LayoutKind.Sequential)]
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
        public IntPtr MenuName;
        public IntPtr ClassName;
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
        public NativePoint Point;
        public uint Private;
    }

    [LibraryImport("user32.dll", EntryPoint = "SetWindowsHookExW", SetLastError = true)]
    private static partial IntPtr SetWindowsHookEx(int hook, IntPtr procedure, IntPtr module, uint threadId);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnhookWindowsHookEx(IntPtr hook);

    [LibraryImport("user32.dll")]
    private static partial IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RegisterRawInputDevices(RawInputDevice* devices, uint count, uint size);

    [LibraryImport("user32.dll")]
    private static partial uint GetRawInputData(IntPtr rawInput, uint command, void* data, uint* size, uint headerSize);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out NativePoint point);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetCursorPos(int x, int y);

    [LibraryImport("user32.dll")]
    private static partial IntPtr SetCursor(IntPtr cursor);

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int index);

    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SystemParametersInfo(uint action, uint param, void* value, uint winIni);

    [LibraryImport("user32.dll", EntryPoint = "RegisterClassExW")]
    private static partial ushort RegisterClassEx(in WindowClass info);

    [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW")]
    private static partial IntPtr CreateWindowEx(uint exStyle, IntPtr className, IntPtr title, uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [LibraryImport("user32.dll", EntryPoint = "DefWindowProcW")]
    private static partial IntPtr DefWindowProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyWindow(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(IntPtr window, int command);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetLayeredWindowAttributes(IntPtr window, uint key, byte alpha, uint flags);

    [LibraryImport("user32.dll")]
    private static partial IntPtr SetTimer(IntPtr window, IntPtr id, uint elapse, IntPtr timerProc);

    [LibraryImport("user32.dll", EntryPoint = "GetMessageW")]
    private static partial int GetMessage(out Message message, IntPtr window, uint min, uint max);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TranslateMessage(in Message message);

    [LibraryImport("user32.dll", EntryPoint = "DispatchMessageW")]
    private static partial IntPtr DispatchMessage(in Message message);

    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [LibraryImport("user32.dll")]
    private static partial IntPtr SetThreadDpiAwarenessContext(IntPtr context);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, delegate* unmanaged<IntPtr, IntPtr, IntPtr, IntPtr, int> callback, IntPtr data);

    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleW")]
    private static partial IntPtr GetModuleHandle(IntPtr name);

    [LibraryImport("shcore.dll")]
    private static partial int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);
}

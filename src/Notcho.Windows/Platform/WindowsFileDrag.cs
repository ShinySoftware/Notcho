using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Shiny;
using Notcho.Platform;

namespace Notcho.Windows;

/// <summary>
/// Files being dragged on Windows, in another app's OLE drag. Windows tells only a drop target what's dragged, so while it's
/// watched a thread of its own (an OLE apartment with a message loop) looks at the mouse every 30 ms: once a button held
/// has moved past the system's drag distance, a tiny window that's all but clear (<see cref="Probe"/>, a drop target)
/// goes under the pointer for a moment. The drag's next move enters it, its <c>DragEnter</c> reads the files (CF_HDROP),
/// refuses the drop and the window goes at once, so the drag carries on to wherever it was going. The files are kept until
/// the button comes up; each press is looked at once.
/// </summary>
/// <remarks>
/// The window is up for at most <see cref="ProbeFor"/> and takes no click (the button's already held by the app dragging),
/// and while it's up the drag's target sees it leave and come back. A drop let go of in that moment lands nowhere.
/// </remarks>
[Singleton]
sealed unsafe partial class WindowsFileDrag : IFileDrag
{
    const int Probe = 96;
    const int ProbeFor = 1500;
    const uint TimerId = 1;
    const uint WmTimer = 0x0113;
    const uint WmClose = 0x0010;
    const uint WmDestroy = 0x0002;
    const uint WmMouseActivate = 0x0021;
    const uint WmHideProbe = 0x8001;
    const int MaNoActivate = 3;
    const uint ExLayered = 0x00080000;
    const uint ExTopmost = 0x00000008;
    const uint ExToolWindow = 0x00000080;
    const uint ExNoActivate = 0x08000000;
    const uint Popup = 0x80000000;
    const uint LwaAlpha = 2;
    const int SwHide = 0;
    const int SwShowNoActivate = 4;
    const uint SwpNoActivate = 0x0010;
    const uint SwpShowWindow = 0x0040;
    const int VkLeftButton = 0x01;
    const int VkRightButton = 0x02;
    const int VkEscape = 0x1B;
    const int SmCxDrag = 68;
    const int SmCyDrag = 69;
    const int SmSwapButton = 23;
    const ushort ClipboardDrop = 15;
    const uint TymedHGlobal = 1;
    const uint KeyUp = 0x0002;
    static readonly IntPtr TopMost = new(-1);
    static readonly Guid DropTargetId = new("00000122-0000-0000-C000-000000000046");
    static readonly StrategyBasedComWrappers Wrappers = new();

    /// <summary>The one watching now, for the window's procedure (there's one window at a time).</summary>
    static WindowsFileDrag? current;

    int watchers;
    Thread? thread;
    IntPtr window;
    volatile string[] files = [];

    // The thread's own, read and written only there.
    bool wasDown;
    Point32 downAt;
    bool looked;
    long probeUntil;

    public void Watch(bool on)
    {
        this.watchers = Math.Max(0, this.watchers + (on ? 1 : -1));
        if (this.watchers > 0 && this.thread == null)
        {
            this.thread = new Thread(this.Run) { IsBackground = true, Name = "Notcho file drag" };
            this.thread.SetApartmentState(ApartmentState.STA);
            this.thread.Start();
        }
        else if (this.watchers == 0 && this.thread != null)
        {
            var closing = Interlocked.Exchange(ref this.window, IntPtr.Zero);
            if (closing != IntPtr.Zero)
                PostMessageW(closing, WmClose, IntPtr.Zero, IntPtr.Zero);
            this.thread = null;
            this.files = [];
        }
    }

    public IReadOnlyList<string> Dragged() => this.thread != null && IsPrimaryDown() ? this.files : [];

    public void Cancel()
    {
        // Escape, with Notcho's mark so a capture passes it over: OLE's drag loop calls the drag off on it.
        var inputs = stackalloc KeyInput[2];
        inputs[0] = new KeyInput { Type = 1, Vk = VkEscape, ExtraInfo = WindowsRemoteInput.PostedMark };
        inputs[1] = new KeyInput { Type = 1, Vk = VkEscape, Flags = KeyUp, ExtraInfo = WindowsRemoteInput.PostedMark };
        SendInput(2, inputs, sizeof(KeyInput));
    }

    void Run()
    {
        OleInitialize(IntPtr.Zero);
        current = this;
        var className = "NotchoFileDragProbe";
        IntPtr mine;
        fixed (char* name = className)
        {
            var info = new WindowClass
            {
                Size = (uint)sizeof(WindowClass),
                Procedure = &Procedure,
                Instance = GetModuleHandleW(IntPtr.Zero),
                ClassName = name
            };
            RegisterClassExW(&info);
            mine = CreateWindowExW(ExLayered | ExTopmost | ExToolWindow | ExNoActivate, name, name, Popup, 0, 0, Probe, Probe, IntPtr.Zero, IntPtr.Zero, info.Instance, IntPtr.Zero);
        }
        this.window = mine;
        // Painted at 1 in 255: nothing to see, but the window is there for the drag to find, as a clear one wouldn't be.
        SetLayeredWindowAttributes(mine, 0, 1, LwaAlpha);
        var target = new DropTarget(this);
        var unknown = Wrappers.GetOrCreateComInterfaceForObject(target, CreateComInterfaceFlags.None);
        var hasTarget = Marshal.QueryInterface(unknown, in DropTargetId, out var targetPointer);
        Marshal.Release(unknown);
        if (hasTarget == 0)
        {
            RegisterDragDrop(mine, targetPointer);
            Marshal.Release(targetPointer);
        }
        SetTimer(mine, TimerId, 30, IntPtr.Zero);
        Message message;
        while (GetMessageW(&message, IntPtr.Zero, 0, 0) > 0)
        {
            TranslateMessage(&message);
            DispatchMessageW(&message);
        }
        // A watch started again while this one closed has a window of its own, which stays.
        Interlocked.CompareExchange(ref this.window, IntPtr.Zero, mine);
        GC.KeepAlive(target);
        OleUninitialize();
    }

    [UnmanagedCallersOnly]
    static IntPtr Procedure(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam)
    {
        switch (message)
        {
            case WmTimer:
                current?.Tick(hwnd);
                return IntPtr.Zero;
            case WmHideProbe:
                ShowWindow(hwnd, SwHide);
                return IntPtr.Zero;
            case WmMouseActivate:
                return MaNoActivate;
            case WmClose:
                KillTimer(hwnd, TimerId);
                RevokeDragDrop(hwnd);
                DestroyWindow(hwnd);
                return IntPtr.Zero;
            case WmDestroy:
                PostQuitMessage(0);
                return IntPtr.Zero;
            default:
                return DefWindowProcW(hwnd, message, wParam, lParam);
        }
    }

    /// <summary>Follows the primary button: a press starts afresh, a move past the drag distance looks once, and the probe follows the pointer while it's up.</summary>
    void Tick(IntPtr hwnd)
    {
        // No longer watched (stopped before this window was made, or started again with another): this one closes.
        if (this.watchers == 0 || this.window != hwnd)
        {
            PostMessageW(hwnd, WmClose, IntPtr.Zero, IntPtr.Zero);
            return;
        }
        var down = IsPrimaryDown();
        GetCursorPos(out var at);
        if (!down)
        {
            if (this.wasDown)
                ShowWindow(hwnd, SwHide);
            this.wasDown = false;
            this.files = [];
            return;
        }
        var now = Environment.TickCount64;
        if (!this.wasDown)
        {
            this.wasDown = true;
            this.downAt = at;
            this.looked = false;
            this.files = [];
            return;
        }
        var moved = Math.Abs(at.X - this.downAt.X) > GetSystemMetrics(SmCxDrag) || Math.Abs(at.Y - this.downAt.Y) > GetSystemMetrics(SmCyDrag);
        if (!this.looked && moved)
        {
            this.looked = true;
            this.probeUntil = now + ProbeFor;
        }
        if (this.looked && this.probeUntil > 0)
        {
            if (now > this.probeUntil || this.files.Length > 0)
            {
                this.probeUntil = 0;
                ShowWindow(hwnd, SwHide);
                return;
            }
            SetWindowPos(hwnd, TopMost, at.X - Probe / 2, at.Y - Probe / 2, Probe, Probe, SwpNoActivate | SwpShowWindow);
        }
    }

    /// <summary>A drag has entered the probe: its files are read, and the probe goes so the drag carries on.</summary>
    void Entered(IntPtr data)
    {
        this.files = FilesOf(data);
        this.probeUntil = 0;
        if (this.window != IntPtr.Zero)
            PostMessageW(this.window, WmHideProbe, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>The paths a drag's data object carries as CF_HDROP; none when it carries no files.</summary>
    static string[] FilesOf(IntPtr data)
    {
        if (data == IntPtr.Zero)
            return [];
        Marshal.AddRef(data);
        var reading = ComInterop.Take<IDataObject>(data);
        if (reading == null)
            return [];
        try
        {
            var format = new FormatEtc { Format = ClipboardDrop, Aspect = 1, Index = -1, Tymed = TymedHGlobal };
            if (reading.GetData(in format, out var medium) != 0)
                return [];
            try
            {
                var drop = medium.Handle;
                var count = DragQueryFileW(drop, 0xFFFFFFFF, null, 0);
                return Enumerable.Range(0, (int)count).Select(i => FileAt(drop, (uint)i)).Where(p => p.Length > 0).Distinct().ToArray();
            }
            finally
            {
                ReleaseStgMedium(&medium);
            }
        }
        finally
        {
            ComInterop.Release(reading);
        }
    }

    static string FileAt(IntPtr drop, uint index)
    {
        var length = DragQueryFileW(drop, index, null, 0);
        var buffer = new char[length + 1];
        fixed (char* chars = buffer)
        {
            DragQueryFileW(drop, index, chars, length + 1);
        }
        return new string(buffer, 0, (int)length);
    }

    static bool IsPrimaryDown() => (GetAsyncKeyState(GetSystemMetrics(SmSwapButton) != 0 ? VkRightButton : VkLeftButton) & 0x8000) != 0;

    /// <summary>The probe's drop target: reads what enters and never takes a drop.</summary>
    [GeneratedComClass]
    sealed partial class DropTarget(WindowsFileDrag owner) : IDropTarget
    {
        public int DragEnter(IntPtr data, uint keys, Point32 at, ref uint effect)
        {
            owner.Entered(data);
            effect = 0;
            return 0;
        }

        public int DragOver(uint keys, Point32 at, ref uint effect)
        {
            effect = 0;
            return 0;
        }

        public int DragLeave() => 0;

        public int Drop(IntPtr data, uint keys, Point32 at, ref uint effect)
        {
            effect = 0;
            return 0;
        }
    }

    [GeneratedComInterface]
    [Guid("00000122-0000-0000-C000-000000000046")]
    internal partial interface IDropTarget
    {
        [PreserveSig] int DragEnter(IntPtr data, uint keys, Point32 at, ref uint effect);
        [PreserveSig] int DragOver(uint keys, Point32 at, ref uint effect);
        [PreserveSig] int DragLeave();
        [PreserveSig] int Drop(IntPtr data, uint keys, Point32 at, ref uint effect);
    }

    /// <summary>A data object, as far as its first method, the one that's read.</summary>
    [GeneratedComInterface]
    [Guid("0000010E-0000-0000-C000-000000000046")]
    internal partial interface IDataObject
    {
        [PreserveSig] int GetData(in FormatEtc format, out StgMedium medium);
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Point32
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct FormatEtc
    {
        public ushort Format;
        public IntPtr Device;
        public uint Aspect;
        public int Index;
        public uint Tymed;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct StgMedium
    {
        public uint Tymed;
        public IntPtr Handle;
        public IntPtr Release;
    }

    /// <summary>An INPUT holding a key, laid out as 64-bit Windows has it: the union starts 8 bytes in and is 32 long.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    struct KeyInput
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public ushort Vk;
        [FieldOffset(10)] public ushort Scan;
        [FieldOffset(12)] public uint Flags;
        [FieldOffset(16)] public uint Time;
        [FieldOffset(24)] public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WindowClass
    {
        public uint Size;
        public uint Style;
        public delegate* unmanaged<IntPtr, uint, IntPtr, IntPtr, IntPtr> Procedure;
        public int ClassExtra;
        public int WindowExtra;
        public IntPtr Instance;
        public IntPtr Icon;
        public IntPtr Cursor;
        public IntPtr Background;
        public char* MenuName;
        public char* ClassName;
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
        public Point32 At;
        public uint Private;
    }

    [LibraryImport("ole32.dll")]
    private static partial int OleInitialize(IntPtr reserved);

    [LibraryImport("ole32.dll")]
    private static partial void OleUninitialize();

    [LibraryImport("ole32.dll")]
    private static partial int RegisterDragDrop(IntPtr hwnd, IntPtr target);

    [LibraryImport("ole32.dll")]
    private static partial int RevokeDragDrop(IntPtr hwnd);

    [LibraryImport("ole32.dll")]
    private static partial void ReleaseStgMedium(StgMedium* medium);

    [LibraryImport("shell32.dll")]
    private static partial uint DragQueryFileW(IntPtr drop, uint index, char* file, uint length);

    [LibraryImport("user32.dll")]
    private static partial ushort RegisterClassExW(WindowClass* info);

    [LibraryImport("user32.dll")]
    private static partial IntPtr CreateWindowExW(uint exStyle, char* className, char* title, uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [LibraryImport("user32.dll")]
    private static partial IntPtr DefWindowProcW(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyWindow(IntPtr hwnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(IntPtr hwnd, int command);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetLayeredWindowAttributes(IntPtr hwnd, uint key, byte alpha, uint flags);

    [LibraryImport("user32.dll")]
    private static partial UIntPtr SetTimer(IntPtr hwnd, uint id, uint elapse, IntPtr callback);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool KillTimer(IntPtr hwnd, uint id);

    [LibraryImport("user32.dll")]
    private static partial int GetMessageW(Message* message, IntPtr hwnd, uint min, uint max);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TranslateMessage(Message* message);

    [LibraryImport("user32.dll")]
    private static partial IntPtr DispatchMessageW(Message* message);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessageW(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    [LibraryImport("user32.dll")]
    private static partial void PostQuitMessage(int code);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out Point32 point);

    [LibraryImport("user32.dll")]
    private static partial short GetAsyncKeyState(int key);

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int index);

    [LibraryImport("user32.dll")]
    private static partial uint SendInput(uint count, KeyInput* inputs, int size);

    [LibraryImport("kernel32.dll")]
    private static partial IntPtr GetModuleHandleW(IntPtr name);
}

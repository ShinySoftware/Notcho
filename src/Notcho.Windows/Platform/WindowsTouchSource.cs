using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Notcho.Platform;

namespace Notcho.Windows;

/// <summary>
/// A precision touchpad's fingers, read through Raw Input (the HID digitizer's touch pad, usage page 0x0D usage 0x05,
/// delivered with <c>RIDEV_INPUTSINK</c> to a hidden window on a thread of its own with its message loop), each report
/// read with the HID parser against the device's own description: every link collection with an X and a Y is a finger,
/// its contact id, tip switch and confidence beside them, and the top collection's contact count says how many a frame
/// has (a pad in hybrid mode sends a frame in several reports). It takes nothing from the system: the pointer and
/// Windows' own gestures carry on as ever. Holding the pointer puts it back where the slide began each report, never
/// <c>ClipCursor</c>, which would outlast a stuck thread. Every call into Windows is a <c>LibraryImport</c>. Untried on
/// a PC.
/// </summary>
[Singleton]
sealed unsafe partial class WindowsTouchSource : ITouchSource, IDisposable
{
    const ushort DigitizerPage = 0x0D;
    const ushort TouchPadUsage = 0x05;
    const ushort GenericPage = 0x01;
    const ushort XUsage = 0x30;
    const ushort YUsage = 0x31;
    const ushort TipSwitch = 0x42;
    const ushort Confidence = 0x47;
    const ushort ContactId = 0x51;
    const ushort ContactCount = 0x54;
    const uint RideVInputSink = 0x00000100;
    const uint RideVRemove = 0x00000001;
    const uint RidInput = 0x10000003;
    const uint RidiPreparsedData = 0x20000005;
    const uint RimTypeHid = 2;
    const int HidPInput = 0;
    const int HidPSuccess = 0x00110000;
    const uint WmInput = 0x00FF;
    const uint WmApp = 0x8000;
    const uint WmClose = 0x0010;
    const uint ExToolWindow = 0x00000080;
    const uint Popup = 0x80000000;

    /// <summary>A finger's size when the pad says it's sure it is one, and when it says it isn't (a palm).</summary>
    const double FingerSize = 9, PalmSize = 40;

    static readonly Lazy<IntPtr> ClassName = new(RegisterClass);
    static WindowsTouchSource? current;

    readonly object gate = new();
    readonly Dictionary<IntPtr, Pad> pads = [];
    Action<TouchFrame>? handler;
    Thread? thread;
    IntPtr sink;
    bool holding;
    NativePoint held;

    public bool IsSupported => true;

    /// <summary>Windows' own Settings ▸ Bluetooth and devices ▸ Touchpad ▸ Taps: a tap clicks unless it's been turned off.</summary>
    public bool TapsClick
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\PrecisionTouchPad");
            return key?.GetValue("TapsEnabled") is not int taps || taps != 0;
        }
    }

    /// <summary>Shift and Alt for small steps, as ⇧⌥ on a Mac; Control for the gate, as Windows keeps Fn to the keyboard.</summary>
    public TouchModifiers Modifiers
    {
        get
        {
            var modifiers = TouchModifiers.None;
            if (Down(0x10) && Down(0x12))
                modifiers |= TouchModifiers.Fine;
            if (Down(0x11))
                modifiers |= TouchModifiers.Gate;
            return modifiers;
        }
    }

    static bool Down(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;

    public IDisposable Watch(Action<TouchFrame> frame)
    {
        lock (this.gate)
        {
            this.handler = frame;
            this.Start();
        }
        return new Watching(this, frame);
    }

    void Unwatch(Action<TouchFrame> frame)
    {
        lock (this.gate)
        {
            if (this.handler != frame)
                return;
            this.handler = null;
            this.Stop();
        }
    }

    public void HoldPointer(bool hold)
    {
        lock (this.gate)
        {
            if (hold && !this.holding)
                GetCursorPos(out this.held);
            this.holding = hold;
        }
    }

    public void Dispose()
    {
        lock (this.gate)
        {
            this.handler = null;
            this.holding = false;
            this.Stop();
        }
    }

    void Start()
    {
        if (this.thread != null)
            return;
        current = this;
        using var ready = new ManualResetEventSlim();
        var worker = new Thread(() => this.Loop(ready)) { IsBackground = true, Name = "Notcho touchpad" };
        this.thread = worker;
        worker.Start();
        ready.Wait(TimeSpan.FromSeconds(5));
    }

    void Stop()
    {
        if (this.thread == null)
            return;
        PostMessage(this.sink, WmClose, IntPtr.Zero, IntPtr.Zero);
        this.thread.Join(TimeSpan.FromSeconds(2));
        this.thread = null;
        this.sink = IntPtr.Zero;
        this.holding = false;
        foreach (var pad in this.pads.Values)
            Marshal.FreeHGlobal(pad.Description);
        this.pads.Clear();
    }

    void Loop(ManualResetEventSlim ready)
    {
        var title = Marshal.StringToHGlobalUni("Notcho touchpad");
        // A hidden top-level window rather than a message-only one: Raw Input's sink needs a window to send to.
        this.sink = CreateWindowEx(ExToolWindow, ClassName.Value, title, Popup, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, GetModuleHandle(IntPtr.Zero), IntPtr.Zero);
        Marshal.FreeHGlobal(title);
        var device = new RawInputDevice { UsagePage = DigitizerPage, Usage = TouchPadUsage, Flags = RideVInputSink, Target = this.sink };
        RegisterRawInputDevices(&device, 1, (uint)sizeof(RawInputDevice));
        ready.Set();
        while (GetMessage(out var message, IntPtr.Zero, 0, 0) > 0)
        {
            TranslateMessage(in message);
            DispatchMessage(in message);
        }
        var gone = new RawInputDevice { UsagePage = DigitizerPage, Usage = TouchPadUsage, Flags = RideVRemove, Target = IntPtr.Zero };
        RegisterRawInputDevices(&gone, 1, (uint)sizeof(RawInputDevice));
    }

    [UnmanagedCallersOnly]
    static IntPtr Dispatch(IntPtr window, uint message, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (message == WmInput && current is { } self && window == self.sink)
                self.OnInput(lParam);
            if (message == WmClose)
            {
                DestroyWindow(window);
                PostQuitMessage(0);
                return IntPtr.Zero;
            }
        }
        catch
        {
            // Nothing may escape into Windows' message loop; a report that can't be read is passed over.
        }
        return DefWindowProc(window, message, wParam, lParam);
    }

    void OnInput(IntPtr handle)
    {
        uint size = 0;
        GetRawInputData(handle, RidInput, null, &size, (uint)sizeof(RawInputHeader));
        if (size == 0 || size > 64 * 1024)
            return;
        var buffer = stackalloc byte[(int)size];
        if (GetRawInputData(handle, RidInput, buffer, &size, (uint)sizeof(RawInputHeader)) == unchecked((uint)-1))
            return;
        var header = (RawInputHeader*)buffer;
        if (header->Type != RimTypeHid)
            return;
        var pad = this.PadOf(header->Device);
        if (pad == null)
            return;
        var hid = buffer + sizeof(RawInputHeader);
        var reportSize = *(uint*)hid;
        var reports = *(uint*)(hid + 4);
        var report = hid + 8;
        for (uint i = 0; i < reports; i++)
            this.Read(pad, report + i * reportSize, reportSize);
    }

    /// <summary>One report: its fingers added to the frame being put together, which is handed on once it has them all.</summary>
    void Read(Pad pad, byte* report, uint length)
    {
        var description = pad.Description;
        uint count = 0;
        if (HidP_GetUsageValue(HidPInput, DigitizerPage, 0, ContactCount, &count, description, report, length) == HidPSuccess && count > 0)
        {
            pad.Expected = (int)count;
            pad.Gathered.Clear();
        }
        foreach (var finger in pad.Fingers)
        {
            uint x = 0, y = 0, id = 0;
            var read = HidP_GetUsageValue(HidPInput, GenericPage, finger.Link, XUsage, &x, description, report, length) == HidPSuccess
                && HidP_GetUsageValue(HidPInput, GenericPage, finger.Link, YUsage, &y, description, report, length) == HidPSuccess;
            HidP_GetUsageValue(HidPInput, DigitizerPage, finger.Link, ContactId, &id, description, report, length);
            var buttons = stackalloc ushort[8];
            uint pressed = 8;
            var touching = false;
            var sure = true;
            if (HidP_GetUsages(HidPInput, DigitizerPage, finger.Link, buttons, &pressed, description, report, length) == HidPSuccess)
            {
                var all = new ReadOnlySpan<ushort>(buttons, (int)pressed);
                touching = all.Contains(TipSwitch);
                sure = !pad.HasConfidence || all.Contains(Confidence);
            }
            var contact = (int)id;
            var fresh = read && pad.Gathered.Count < pad.Expected && pad.Gathered.All(c => c.Id != contact);
            if (fresh)
            {
                // HID's Y grows down the pad; a frame's grows up it, as a Mac's does.
                var across = (x - finger.MinX) / (double)Math.Max(1, finger.MaxX - finger.MinX);
                var up = 1 - (y - finger.MinY) / (double)Math.Max(1, finger.MaxY - finger.MinY);
                pad.Gathered.Add(new TouchContact(contact, Math.Clamp(across, 0, 1), Math.Clamp(up, 0, 1), sure ? FingerSize : PalmSize, touching));
            }
        }
        if (pad.Expected == 0 || pad.Gathered.Count < pad.Expected)
            return;
        var frame = new TouchFrame(pad.Id, TouchPadKind.Trackpad, pad.Aspect, Stopwatch.GetElapsedTime(0), [.. pad.Gathered]);
        pad.Expected = 0;
        pad.Gathered.Clear();
        this.Hand(frame);
    }

    void Hand(TouchFrame frame)
    {
        Action<TouchFrame>? to;
        var hold = false;
        NativePoint at;
        lock (this.gate)
        {
            to = this.handler;
            hold = this.holding;
            at = this.held;
        }
        to?.Invoke(frame);
        // Put back where the slide began: the pad moved it meanwhile, and there's no way to keep it from moving that
        // doesn't outlast a stuck thread.
        if (hold)
            SetCursorPos(at.X, at.Y);
    }

    /// <summary>The device's description and where its fingers are in a report, read once per device.</summary>
    Pad? PadOf(IntPtr device)
    {
        if (this.pads.TryGetValue(device, out var known))
            return known;
        uint size = 0;
        GetRawInputDeviceInfo(device, RidiPreparsedData, null, &size);
        if (size == 0)
            return null;
        var description = Marshal.AllocHGlobal((int)size);
        if (GetRawInputDeviceInfo(device, RidiPreparsedData, (void*)description, &size) == unchecked((uint)-1))
        {
            Marshal.FreeHGlobal(description);
            return null;
        }
        var pad = Describe(device, description);
        if (pad == null)
        {
            Marshal.FreeHGlobal(description);
            return null;
        }
        this.pads[device] = pad;
        return pad;
    }

    static Pad? Describe(IntPtr device, IntPtr description)
    {
        HidCaps caps;
        if (HidP_GetCaps(description, &caps) != HidPSuccess || caps.NumberInputValueCaps == 0)
            return null;
        var count = caps.NumberInputValueCaps;
        var values = new HidValueCaps[count];
        fixed (HidValueCaps* list = values)
        {
            if (HidP_GetValueCaps(HidPInput, list, &count, description) != HidPSuccess)
                return null;
        }
        var read = values.Take(count).ToList();
        var fingers = read.Where(v => v.UsagePage == GenericPage && v.Usage == XUsage)
            .Select(x => (X: x, Y: read.FirstOrDefault(v => v.UsagePage == GenericPage && v.Usage == YUsage && v.LinkCollection == x.LinkCollection)))
            .Where(f => f.Y.Usage == YUsage)
            .Select(f => new Finger(f.X.LinkCollection, f.X.LogicalMin, f.X.LogicalMax, f.Y.LogicalMin, f.Y.LogicalMax, f.X.PhysicalMax - f.X.PhysicalMin, f.Y.PhysicalMax - f.Y.PhysicalMin))
            .ToList();
        if (fingers.Count == 0)
            return null;
        var first = fingers[0];
        var aspect = first.Wide > 0 && first.High > 0
            ? first.Wide / (double)first.High
            : (first.MaxX - first.MinX) / (double)Math.Max(1, first.MaxY - first.MinY);
        return new Pad($"hid-{device:x}", description, fingers, aspect, SaysConfidence(description, caps.NumberInputButtonCaps));
    }

    /// <summary>Whether the pad marks each contact it's sure is a finger (Confidence), so one without the mark is a palm.</summary>
    static bool SaysConfidence(IntPtr description, ushort count)
    {
        if (count == 0)
            return false;
        var buttons = new HidButtonCaps[count];
        fixed (HidButtonCaps* list = buttons)
        {
            if (HidP_GetButtonCaps(HidPInput, list, &count, description) != HidPSuccess)
                return false;
        }
        return buttons.Take(count).Any(b => b.UsagePage == DigitizerPage
            && (b.IsRange != 0 ? b.Usage <= Confidence && Confidence <= b.UsageMax : b.Usage == Confidence));
    }

    static IntPtr RegisterClass()
    {
        // Kept for the life of the app: Windows reads the class name through this pointer.
        var name = Marshal.StringToHGlobalUni("NotchoTouchpad");
        var info = new WindowClass
        {
            Size = sizeof(WindowClass),
            Procedure = (IntPtr)(delegate* unmanaged<IntPtr, uint, IntPtr, IntPtr, IntPtr>)&Dispatch,
            Instance = GetModuleHandle(IntPtr.Zero),
            ClassName = name
        };
        RegisterClassEx(in info);
        return name;
    }

    sealed class Watching(WindowsTouchSource source, Action<TouchFrame> frame) : IDisposable
    {
        public void Dispose() => source.Unwatch(frame);
    }

    /// <summary>A finger's place in a report: its link collection and its X's and Y's ranges (logical, and physical for the pad's shape).</summary>
    sealed record Finger(ushort Link, int MinX, int MaxX, int MinY, int MaxY, int Wide, int High);

    /// <summary>One touchpad: its description, its fingers, its shape and the frame being put together.</summary>
    sealed class Pad(string id, IntPtr description, IReadOnlyList<Finger> fingers, double aspect, bool hasConfidence)
    {
        public string Id => id;
        public IntPtr Description => description;
        public IReadOnlyList<Finger> Fingers => fingers;
        public double Aspect => aspect;
        public bool HasConfidence => hasConfidence;
        public int Expected { get; set; }
        public List<TouchContact> Gathered { get; } = [];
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

    /// <summary>HIDP_CAPS: the top collection's usage, report lengths, and how many of each kind of cap it has.</summary>
    [StructLayout(LayoutKind.Sequential)]
    struct HidCaps
    {
        public ushort Usage;
        public ushort UsagePage;
        public ushort InputReportByteLength;
        public ushort OutputReportByteLength;
        public ushort FeatureReportByteLength;
        public fixed ushort Reserved[17];
        public ushort NumberLinkCollectionNodes;
        public ushort NumberInputButtonCaps;
        public ushort NumberInputValueCaps;
        public ushort NumberInputDataIndices;
        public ushort NumberOutputButtonCaps;
        public ushort NumberOutputValueCaps;
        public ushort NumberOutputDataIndices;
        public ushort NumberFeatureButtonCaps;
        public ushort NumberFeatureValueCaps;
        public ushort NumberFeatureDataIndices;
    }

    /// <summary>HIDP_VALUE_CAPS, 72 bytes: only what's read is named; the usage is the union's first field (NotRange.Usage, Range.UsageMin).</summary>
    [StructLayout(LayoutKind.Explicit, Size = 72)]
    struct HidValueCaps
    {
        [FieldOffset(0)] public ushort UsagePage;
        [FieldOffset(6)] public ushort LinkCollection;
        [FieldOffset(40)] public int LogicalMin;
        [FieldOffset(44)] public int LogicalMax;
        [FieldOffset(48)] public int PhysicalMin;
        [FieldOffset(52)] public int PhysicalMax;
        [FieldOffset(56)] public ushort Usage;
    }

    /// <summary>HIDP_BUTTON_CAPS, 72 bytes: its page, whether it's a range, and the usage or the range's ends.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 72)]
    struct HidButtonCaps
    {
        [FieldOffset(0)] public ushort UsagePage;
        [FieldOffset(12)] public byte IsRange;
        [FieldOffset(56)] public ushort Usage;
        [FieldOffset(58)] public ushort UsageMax;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct NativePoint
    {
        public int X;
        public int Y;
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

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RegisterRawInputDevices(RawInputDevice* devices, uint count, uint size);

    [LibraryImport("user32.dll")]
    private static partial uint GetRawInputData(IntPtr rawInput, uint command, void* data, uint* size, uint headerSize);

    [LibraryImport("user32.dll", EntryPoint = "GetRawInputDeviceInfoW")]
    private static partial uint GetRawInputDeviceInfo(IntPtr device, uint command, void* data, uint* size);

    [LibraryImport("hid.dll")]
    private static partial int HidP_GetCaps(IntPtr preparsed, HidCaps* caps);

    [LibraryImport("hid.dll")]
    private static partial int HidP_GetValueCaps(int reportType, HidValueCaps* caps, ushort* length, IntPtr preparsed);

    [LibraryImport("hid.dll")]
    private static partial int HidP_GetButtonCaps(int reportType, HidButtonCaps* caps, ushort* length, IntPtr preparsed);

    [LibraryImport("hid.dll")]
    private static partial int HidP_GetUsageValue(int reportType, ushort usagePage, ushort linkCollection, ushort usage, uint* value, IntPtr preparsed, byte* report, uint reportLength);

    [LibraryImport("hid.dll")]
    private static partial int HidP_GetUsages(int reportType, ushort usagePage, ushort linkCollection, ushort* usages, uint* length, IntPtr preparsed, byte* report, uint reportLength);

    [LibraryImport("user32.dll")]
    private static partial short GetAsyncKeyState(int key);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out NativePoint point);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetCursorPos(int x, int y);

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
    private static partial void PostQuitMessage(int code);

    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

    [LibraryImport("user32.dll", EntryPoint = "GetMessageW")]
    private static partial int GetMessage(out Message message, IntPtr window, uint min, uint max);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TranslateMessage(in Message message);

    [LibraryImport("user32.dll", EntryPoint = "DispatchMessageW")]
    private static partial IntPtr DispatchMessage(in Message message);

    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleW")]
    private static partial IntPtr GetModuleHandle(IntPtr name);
}

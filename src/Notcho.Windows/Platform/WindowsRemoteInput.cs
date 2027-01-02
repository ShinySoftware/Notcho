using System.Runtime.InteropServices;
using Shiny;
using Notcho.Deck;
using Notcho.Platform;

namespace Notcho.Windows;

/// <summary>
/// The pointer and keyboard through <c>SendInput</c>, as a mouse and keyboard would send them. Windows asks
/// for no permission; its one rule is that input can't reach a window running as administrator (UIPI).
/// </summary>
[Singleton]
sealed partial class WindowsRemoteInput : IRemoteInput
{
    const uint InputMouse = 0;
    const uint InputKeyboard = 1;
    const uint MouseMove = 0x0001;
    const uint LeftDown = 0x0002;
    const uint LeftUp = 0x0004;
    const uint RightDown = 0x0008;
    const uint RightUp = 0x0010;
    const uint MiddleDown = 0x0020;
    const uint MiddleUp = 0x0040;
    const uint XDown = 0x0080;
    const uint XUp = 0x0100;
    const uint Absolute = 0x8000;
    const uint VirtualDesk = 0x4000;
    const uint WheelFlag = 0x0800;
    const uint HorizontalWheel = 0x1000;
    const uint KeyUp = 0x0002;
    const uint ExtendedKey = 0x0001;
    const uint Unicode = 0x0004;
    /// <summary>One notch of a wheel, which Windows counts in 120ths.</summary>
    const double WheelDelta = 120;
    /// <summary>Pixels of the phone's scroll to one notch.</summary>
    const double PixelsPerNotch = 40;

    [StructLayout(LayoutKind.Sequential)]
    struct MouseInput
    {
        public int Dx;
        public int Dy;
        public int MouseData;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct KeyboardInput
    {
        public ushort Vk;
        public ushort Scan;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Explicit)]
    struct InputUnion
    {
        [FieldOffset(0)] public MouseInput Mouse;
        [FieldOffset(0)] public KeyboardInput Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Input
    {
        public uint Type;
        public InputUnion Data;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial uint SendInput(uint count, [In] Input[] inputs, int size);

    [LibraryImport("user32.dll")]
    private static partial int GetSystemMetrics(int index);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out CursorPoint point);

    [StructLayout(LayoutKind.Sequential)]
    struct CursorPoint
    {
        public int X;
        public int Y;
    }

    /// <summary>
    /// <see cref="MoveTo"/> takes the desktop's pixels (the app is per-monitor DPI aware), and the screen tools measure a
    /// monitor in its pixels over its own scale, so a point is the display's scale in pixels.
    /// </summary>
    public double UnitsPerPoint(ScreenDisplay display) => display.Scale;

    /// <summary>Where the pointer is, in the desktop's pixels.</summary>
    public Point? PointerAt => GetCursorPos(out var at) ? new Point(at.X, at.Y) : null;

    [LibraryImport("user32.dll", EntryPoint = "MapVirtualKeyW")]
    private static partial uint MapVirtualKey(uint code, uint mapType);

    const int SmXVirtualScreen = 76;
    const int SmYVirtualScreen = 77;
    const int SmCxVirtualScreen = 78;
    const int SmCyVirtualScreen = 79;
    const uint MapVkToVscEx = 4;

    /// <summary>
    /// What's in every input Notcho sends (<c>dwExtraInfo</c>), so its own hooks (the KVM's watch for the person's own
    /// hands) can tell it from a person's, beside the injected flag that other apps' input has too.
    /// </summary>
    public static readonly IntPtr PostedMark = unchecked((IntPtr)0x4E6F7463686F);

    double wheelX;
    double wheelY;
    // Moves arrive in fractions of a pixel too.
    double moveX;
    double moveY;

    public bool IsAvailable => true;

    public bool IsTrusted => true;

    public string? TrustLocation => null;

    public void RequestTrust()
    {
    }

    public void Move(double dx, double dy)
    {
        this.moveX += dx;
        this.moveY += dy;
        var x = (int)Math.Truncate(this.moveX);
        var y = (int)Math.Truncate(this.moveY);
        if (x == 0 && y == 0)
            return;
        this.moveX -= x;
        this.moveY -= y;
        Send(Mouse(MouseMove, x, y));
    }

    public void Button(int which, bool down, int clicks)
    {
        // Windows counts a double-click itself, from the time and place of the clicks.
        var input = which switch
        {
            0 => Mouse(down ? LeftDown : LeftUp),
            1 => Mouse(down ? RightDown : RightUp),
            2 => Mouse(down ? MiddleDown : MiddleUp),
            // XBUTTON1 is back, XBUTTON2 forward.
            3 or 4 => Mouse(down ? XDown : XUp, data: which - 2),
            _ => (Input?)null
        };
        if (input is { } send)
            Send(send);
    }

    public void MoveTo(double x, double y)
    {
        // Absolute moves are in 0 to 65535 across the whole virtual desktop, every monitor together.
        var left = GetSystemMetrics(SmXVirtualScreen);
        var top = GetSystemMetrics(SmYVirtualScreen);
        var width = Math.Max(1, GetSystemMetrics(SmCxVirtualScreen) - 1);
        var height = Math.Max(1, GetSystemMetrics(SmCyVirtualScreen) - 1);
        var nx = (int)Math.Round(Math.Clamp((x - left) / width, 0, 1) * 65535);
        var ny = (int)Math.Round(Math.Clamp((y - top) / height, 0, 1) * 65535);
        this.moveX = 0;
        this.moveY = 0;
        Send(Mouse(MouseMove | Absolute | VirtualDesk, nx, ny));
    }

    public void Press(InputKey key, bool down)
    {
        // A second down is the key repeating, as a keyboard sends it.
        if (key.OnWindows)
            Send(Keyboard(key.Windows, key.Extended, !down));
    }

    public void Scroll(double dx, double dy, bool lines)
    {
        if (!lines)
        {
            this.Wheel(dx, dy);
            return;
        }
        // A notch is a notch: 120 each, as the wheel itself would send.
        var inputs = new List<Input>();
        if (dy != 0)
            inputs.Add(Mouse(WheelFlag, data: -(int)Math.Round(dy * WheelDelta)));
        if (dx != 0)
            inputs.Add(Mouse(HorizontalWheel, data: (int)Math.Round(dx * WheelDelta)));
        if (inputs.Count > 0)
            Send([.. inputs]);
    }

    public void Wheel(double dx, double dy)
    {
        // A positive wheel is away from the user, the page going up; the phone sends the way the page moves.
        this.wheelY -= dy / PixelsPerNotch * WheelDelta;
        this.wheelX += dx / PixelsPerNotch * WheelDelta;
        var y = (int)Math.Truncate(this.wheelY);
        var x = (int)Math.Truncate(this.wheelX);
        this.wheelY -= y;
        this.wheelX -= x;
        var inputs = new List<Input>();
        if (y != 0)
            inputs.Add(Mouse(WheelFlag, data: y));
        if (x != 0)
            inputs.Add(Mouse(HorizontalWheel, data: x));
        if (inputs.Count > 0)
            Send([.. inputs]);
    }

    public void Key(InputKey key, IReadOnlyList<string> modifiers)
    {
        var mods = modifiers.Select(InputKeys.Modifier).ToList();
        var inputs = new List<Input>();
        inputs.AddRange(mods.Select(m => Keyboard(m.Windows, m.Extended, false)));
        inputs.Add(Keyboard(key.Windows, key.Extended, false));
        inputs.Add(Keyboard(key.Windows, key.Extended, true));
        inputs.AddRange(Enumerable.Reverse(mods).Select(m => Keyboard(m.Windows, m.Extended, true)));
        Send([.. inputs]);
    }

    public void Text(string text)
    {
        var inputs = new List<Input>();
        foreach (var ch in text.Replace("\r\n", "\n"))
        {
            if (ch == '\n')
            {
                inputs.Add(Keyboard(0x0D, false, false));
                inputs.Add(Keyboard(0x0D, false, true));
            }
            else
            {
                inputs.Add(new Input { Type = InputKeyboard, Data = new InputUnion { Keyboard = new KeyboardInput { Scan = ch, Flags = Unicode, ExtraInfo = PostedMark } } });
                inputs.Add(new Input { Type = InputKeyboard, Data = new InputUnion { Keyboard = new KeyboardInput { Scan = ch, Flags = Unicode | KeyUp, ExtraInfo = PostedMark } } });
            }
        }
        if (inputs.Count > 0)
            Send([.. inputs]);
    }

    static Input Mouse(uint flags, int dx = 0, int dy = 0, int data = 0)
        => new() { Type = InputMouse, Data = new InputUnion { Mouse = new MouseInput { Dx = dx, Dy = dy, MouseData = data, Flags = flags, ExtraInfo = PostedMark } } };

    /// <summary>A key by its virtual key and its scan code too, which games and remote sessions read instead.</summary>
    static Input Keyboard(ushort vk, bool extended, bool up)
        => new() { Type = InputKeyboard, Data = new InputUnion { Keyboard = new KeyboardInput { Vk = vk, Scan = (ushort)(MapVirtualKey(vk, MapVkToVscEx) & 0xFF), Flags = (extended ? ExtendedKey : 0) | (up ? KeyUp : 0), ExtraInfo = PostedMark } } };

    static void Send(params Input[] inputs) => SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());
}

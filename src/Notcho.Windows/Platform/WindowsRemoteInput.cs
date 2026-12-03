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
        => Send(Mouse(which == 1 ? down ? RightDown : RightUp : down ? LeftDown : LeftUp));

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
                inputs.Add(new Input { Type = InputKeyboard, Data = new InputUnion { Keyboard = new KeyboardInput { Scan = ch, Flags = Unicode } } });
                inputs.Add(new Input { Type = InputKeyboard, Data = new InputUnion { Keyboard = new KeyboardInput { Scan = ch, Flags = Unicode | KeyUp } } });
            }
        }
        if (inputs.Count > 0)
            Send([.. inputs]);
    }

    static Input Mouse(uint flags, int dx = 0, int dy = 0, int data = 0)
        => new() { Type = InputMouse, Data = new InputUnion { Mouse = new MouseInput { Dx = dx, Dy = dy, MouseData = data, Flags = flags } } };

    static Input Keyboard(ushort vk, bool extended, bool up)
        => new() { Type = InputKeyboard, Data = new InputUnion { Keyboard = new KeyboardInput { Vk = vk, Flags = (extended ? ExtendedKey : 0) | (up ? KeyUp : 0) } } };

    static void Send(params Input[] inputs) => SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());
}

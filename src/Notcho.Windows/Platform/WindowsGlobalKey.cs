using System.Runtime.InteropServices;
using Shiny;
using Notcho.Platform;

namespace Notcho.Windows;

/// <summary>
/// The watched keys (Dictation's, Capture's), anywhere: one low-level keyboard hook (no administrator rights), on a
/// thread of its own with a message loop, so a slow UI thread never holds up the keyboard. A modifier held alone passes through; an F13 to F19
/// key is kept from the app in front. Windows needs nothing allowed for it, but can't see keys meant for apps run as
/// administrator. The same hook hands every key-down on to <see cref="Typed"/> while an owner wants them all (Draw's
/// showing keys), rather than a second hook for it.
/// </summary>
/// <remarks>
/// The same hook serves <see cref="ITypingWatcher"/> (Clipboard's text expansion), so there's only ever one keyboard hook.
/// While typing is watched a low-level mouse hook joins it on the same thread, for the clicks that move the cursor, and
/// goes again when it stops. Each key is read down to what it typed and handed on at once; nothing typed is kept here.
/// </remarks>
[Singleton]
sealed partial class WindowsGlobalKey : IGlobalKey, ITypingWatcher
{
    const int WH_KEYBOARD_LL = 13;
    const int WH_MOUSE_LL = 14;
    const int WM_LBUTTONDOWN = 0x0201;
    const int WM_RBUTTONDOWN = 0x0204;
    const int WM_MBUTTONDOWN = 0x0207;
    const int WM_XBUTTONDOWN = 0x020B;
    /// <summary>Sent to the hook's thread to put the mouse hook in or take it out, as typing is watched or not.</summary>
    const uint WM_APP_MOUSE = 0x8001;
    const int VK_BACK = 0x08;
    const int VK_TAB = 0x09;
    const int VK_RETURN = 0x0D;
    const int VK_SHIFT = 0x10;
    const int VK_CONTROL = 0x11;
    const int VK_MENU = 0x12;
    const int VK_CAPITAL = 0x14;
    const int VK_LWIN = 0x5B;
    const int VK_RWIN = 0x5C;
    const int GWL_STYLE = -16;
    const int ES_PASSWORD = 0x20;

    /// <summary>Keys that only say a modifier is down: they type nothing and change nothing.</summary>
    static readonly HashSet<uint> ModifierKeys = [VK_SHIFT, VK_CONTROL, VK_MENU, VK_CAPITAL, 0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5];

    /// <summary>
    /// Keys that type nothing but move the cursor or take text away somewhere it can't be followed (Esc, Page Up and Down,
    /// End, Home, the arrows, Insert, Delete): what was typed lately no longer leads up to the cursor.
    /// </summary>
    static readonly HashSet<uint> MovingKeys = [0x1B, 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x2D, 0x2E];

    [StructLayout(LayoutKind.Sequential)]
    struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct GuiThreadInfo
    {
        public int Size;
        public uint Flags;
        public IntPtr Active;
        public IntPtr Focus;
        public IntPtr Capture;
        public IntPtr MenuOwner;
        public IntPtr MoveSize;
        public IntPtr Caret;
        public Rect CaretRect;
    }

    [DllImport("user32.dll")]
    static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("user32.dll")]
    static extern bool GetGUIThreadInfo(uint threadId, ref GuiThreadInfo info);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int GetClassName(IntPtr hwnd, char[] name, int max);

    [DllImport("user32.dll")]
    static extern short GetAsyncKeyState(int vk);

    [DllImport("user32.dll")]
    static extern short GetKeyState(int vk);

    [DllImport("user32.dll")]
    static extern IntPtr GetKeyboardLayout(uint threadId);

    [DllImport("user32.dll")]
    static extern int ToUnicodeEx(uint vk, uint scanCode, byte[] keyState, [Out] char[] buffer, int bufferSize, uint flags, IntPtr layout);
    const int WM_KEYDOWN = 0x0100;
    const int WM_KEYUP = 0x0101;
    const int WM_SYSKEYDOWN = 0x0104;
    const int WM_SYSKEYUP = 0x0105;
    const uint WM_QUIT = 0x0012;
    const int VK_ESCAPE = 0x1B;
    const uint LLKHF_INJECTED = 0x10;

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
    struct Msg
    {
        public IntPtr Hwnd;
        public uint Message;
        public IntPtr WParam;
        public IntPtr LParam;
        public uint Time;
        public int X;
        public int Y;
    }

    delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    static extern IntPtr SetWindowsHookEx(int idHook, HookProc proc, IntPtr hMod, uint threadId);

    [DllImport("user32.dll")]
    static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    static extern int GetMessage(out Msg msg, IntPtr hwnd, uint min, uint max);

    [DllImport("user32.dll")]
    static extern bool PostThreadMessage(uint threadId, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    static extern uint GetCurrentThreadId();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr GetModuleHandle(string? name);

    static readonly Dictionary<string, (uint Vk, bool Modifier)> Keys = new()
    {
        ["RightControl"] = (0xA3, true),
        ["RightOption"] = (0xA5, true),
        ["RightShift"] = (0xA1, true),
        ["RightCommand"] = (0x5C, true),
        ["F13"] = (0x7C, false),
        ["F14"] = (0x7D, false),
        ["F15"] = (0x7E, false),
        ["F16"] = (0x7F, false),
        ["F17"] = (0x80, false),
        ["F18"] = (0x81, false),
        ["F19"] = (0x82, false)
    };

    /// <summary>One owner's key, and whether it's down now. A shortcut's key counts only with exactly its modifiers held.</summary>
    sealed class Watcher(string binding, uint vk, bool modifier, KeyStrokeModifiers? shortcut = null)
    {
        public string Binding { get; } = binding;
        public uint Vk { get; } = vk;
        public bool Modifier { get; } = modifier;
        /// <summary>The modifiers a shortcut's key is pressed with; null for a key held on its own.</summary>
        public KeyStrokeModifiers? Shortcut { get; } = shortcut;
        public bool Held { get; set; }

        /// <summary>
        /// The key is this owner's: its virtual key, and for a shortcut, a key-down with exactly its modifiers held or a
        /// key-up while it's down. Ctrl and Alt held with right Alt is AltGr on many keyboards (€, @, [), which types, so
        /// it's never a shortcut: the left Ctrl and Alt are.
        /// </summary>
        public bool IsFor(uint vk, bool down, bool up)
        {
            if (this.Vk != vk)
                return false;
            if (this.Shortcut is not { } wanted)
                return true;
            if (up)
                return this.Held;
            var altGr = wanted.HasFlag(KeyStrokeModifiers.Control) && wanted.HasFlag(KeyStrokeModifiers.Option) && (GetAsyncKeyState(VK_RMENU) & 0x8000) != 0;
            return down && !altGr && WindowsGlobalKey.Held() == wanted;
        }
    }

    const int VK_RMENU = 0xA5;

    /// <summary>
    /// The keys a shortcut can be made with (<see cref="KeyShortcuts.Keys"/>), by name, as virtual keys: the punctuation
    /// where it is on a US keyboard, as keys are read by their place.
    /// </summary>
    static readonly Dictionary<string, uint> ShortcutKeys = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase)
    {
        ["Left"] = 0x25, ["Up"] = 0x26, ["Right"] = 0x27, ["Down"] = 0x28, ["Return"] = 0x0D, ["Delete"] = 0x08, ["Space"] = 0x20,
        ["Home"] = 0x24, ["End"] = 0x23, ["PageUp"] = 0x21, ["PageDown"] = 0x22,
        ["["] = 0xDB, ["]"] = 0xDD, ["-"] = 0xBD, ["="] = 0xBB, [","] = 0xBC, ["."] = 0xBE
    }
        .Concat(Enumerable.Range('A', 26).Select(c => KeyValuePair.Create(((char)c).ToString(), (uint)c)))
        .Concat(Enumerable.Range('0', 10).Select(c => KeyValuePair.Create(((char)c).ToString(), (uint)c)))
        .Concat(Enumerable.Range(1, 12).Select(n => KeyValuePair.Create($"F{n}", (uint)(0x70 + n - 1))))
        .ToDictionary(k => k.Key, k => k.Value, StringComparer.OrdinalIgnoreCase);

    const uint INPUT_KEYBOARD = 1;
    const uint KEYEVENTF_KEYUP = 0x0002;
    /// <summary>A virtual key nothing is mapped to: pressed to tell Windows the Alt or Windows key held was used.</summary>
    const ushort VK_NOTHING = 0xFF;

    [StructLayout(LayoutKind.Sequential)]
    struct KeyboardInput
    {
        public ushort Vk;
        public ushort Scan;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    /// <summary>The union's mouse member, only for its size: the largest, so every input is as long as one.</summary>
    [StructLayout(LayoutKind.Sequential)]
    struct MouseInput
    {
        public int Dx;
        public int Dy;
        public uint Data;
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
    struct KeyInput
    {
        public uint Type;
        public InputUnion Union;
    }

    [DllImport("user32.dll", SetLastError = true)]
    static extern uint SendInput(uint count, KeyInput[] inputs, int size);

    /// <summary>
    /// A shortcut with Alt or the Windows key was kept from the app: a key nothing is mapped to is pressed, so letting go
    /// of Alt doesn't then open the app's menu, nor the Windows key the Start menu. Notcho's own input is passed on untouched.
    /// Snap's drags with Alt held use it too.
    /// </summary>
    internal static void MaskMenuKey()
    {
        var inputs = new[]
        {
            new KeyInput { Type = INPUT_KEYBOARD, Union = new InputUnion { Keyboard = new KeyboardInput { Vk = VK_NOTHING } } },
            new KeyInput { Type = INPUT_KEYBOARD, Union = new InputUnion { Keyboard = new KeyboardInput { Vk = VK_NOTHING, Flags = KEYEVENTF_KEYUP } } }
        };
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<KeyInput>());
    }

    readonly IDispatcher dispatcher;
    readonly HookProc proc;
    readonly HookProc mouseProc;
    /// <summary>Guards <see cref="watchers"/> and their held state, read on the hook's thread and set on the UI one.</summary>
    readonly object gate = new();
    /// <summary>Each owner's key, by owner.</summary>
    readonly Dictionary<string, Watcher> watchers = new();
    /// <summary>The owners every key pressed is handed on to (<see cref="Typed"/>).</summary>
    readonly HashSet<string> listeners = [];
    /// <summary>The keys down now, so Windows' repeated key-downs for a key held aren't handed on again.</summary>
    readonly HashSet<uint> pressed = [];
    Thread? thread;
    uint threadId;
    /// <summary>Where typed keys go while text expansion is on; read on the hook's thread.</summary>
    volatile Func<TypedKey, bool>? typing;
    /// <summary>The mouse hook, on the hook's thread, while typing is watched.</summary>
    IntPtr mouseHook;
    /// <summary>The window the last key typed went to, on the hook's thread: a key for another window starts afresh.</summary>
    IntPtr typedInto;

    public WindowsGlobalKey(IDispatcher dispatcher)
    {
        this.dispatcher = dispatcher;
        this.proc = this.OnKey;
        this.mouseProc = this.OnMouse;
    }

    public event EventHandler<GlobalKeyEventArgs>? Changed;

    public event EventHandler<KeyStroke>? Typed;

    public IReadOnlyList<string> Bindings { get; } = new[] { "RightControl", "RightOption", "RightShift", "RightCommand", "F13", "F14", "F15", "F16", "F17", "F18", "F19" };

    public bool IsTrusted => true;

    public void RequestTrust()
    {
    }

    public IReadOnlyDictionary<string, string> Watched
    {
        get
        {
            lock (this.gate)
                return this.watchers.ToDictionary(w => w.Key, w => w.Value.Binding);
        }
    }

    public bool CanWatchShortcuts => true;

    public bool Watch(string owner, string binding)
    {
        if (!this.EnsureHook())
            return false;
        var shortcut = KeyShortcuts.Parse(binding);
        if (shortcut != null && ShortcutKeys.TryGetValue(shortcut.Key, out var vk))
        {
            lock (this.gate)
                this.watchers[owner] = new Watcher(KeyShortcuts.Format(shortcut), vk, false, shortcut.Modifiers);
            return true;
        }
        this.Keep(owner, Keys.ContainsKey(binding) ? binding : "RightControl");
        return true;
    }

    bool ITypingWatcher.Start(Func<TypedKey, bool> typed)
    {
        this.typing = typed;
        if (!this.EnsureHook())
        {
            this.typing = null;
            return false;
        }
        PostThreadMessage(this.threadId, WM_APP_MOUSE, IntPtr.Zero, IntPtr.Zero);
        return true;
    }

    void ITypingWatcher.Stop()
    {
        this.typing = null;
        if (this.thread != null)
            PostThreadMessage(this.threadId, WM_APP_MOUSE, IntPtr.Zero, IntPtr.Zero);
        this.StopIfIdle();
    }

    /// <summary>Every key from now handed on to <see cref="Typed"/>, through the same hook as the watched keys.</summary>
    public bool WatchAll(string owner)
    {
        if (!this.EnsureHook())
            return false;
        lock (this.gate)
            this.listeners.Add(owner);
        return true;
    }

    public void StopAll(string owner)
    {
        lock (this.gate)
            this.listeners.Remove(owner);
        this.StopIfIdle();
    }

    /// <summary>The hook, on a thread of its own with a message loop, when there's none yet. False when Windows refuses it.</summary>
    bool EnsureHook()
    {
        if (this.thread != null)
            return true;

        using var ready = new ManualResetEventSlim();
        var hooked = false;
        this.thread = new Thread(() =>
        {
            this.threadId = GetCurrentThreadId();
            var hook = SetWindowsHookEx(WH_KEYBOARD_LL, this.proc, GetModuleHandle(null), 0);
            hooked = hook != IntPtr.Zero;
            ready.Set();
            if (!hooked)
                return;
            this.FollowMouse();
            // The hooks are called from this loop; the only message of its own is to follow the mouse or not.
            while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                if (msg.Message == WM_APP_MOUSE)
                    this.FollowMouse();
            }
            if (this.mouseHook != IntPtr.Zero)
                UnhookWindowsHookEx(this.mouseHook);
            this.mouseHook = IntPtr.Zero;
            UnhookWindowsHookEx(hook);
        })
        { IsBackground = true, Name = "Notcho global keys" };
        this.thread.Start();
        // Waited for however long it takes: given up on early, the hook would go in anyway with nothing to stop it.
        ready.Wait();
        if (!hooked)
            this.thread = null;
        return hooked;
    }

    /// <summary>On the hook's thread: the mouse hook in while typing is watched, out when it isn't.</summary>
    void FollowMouse()
    {
        var wanted = this.typing != null;
        if (wanted && this.mouseHook == IntPtr.Zero)
            this.mouseHook = SetWindowsHookEx(WH_MOUSE_LL, this.mouseProc, GetModuleHandle(null), 0);
        else if (!wanted && this.mouseHook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(this.mouseHook);
            this.mouseHook = IntPtr.Zero;
        }
    }

    IntPtr OnMouse(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0 && wParam.ToInt32() is WM_LBUTTONDOWN or WM_RBUTTONDOWN or WM_MBUTTONDOWN or WM_XBUTTONDOWN)
            this.typing?.Invoke(TypedKey.Reset);
        return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    /// <summary>The owner's key from now, not held: only once the hook is in, so <see cref="Watched"/> is what's seen.</summary>
    void Keep(string owner, string name)
    {
        var key = Keys[name];
        lock (this.gate)
            this.watchers[owner] = new Watcher(name, key.Vk, key.Modifier);
    }

    public void Stop(string owner)
    {
        lock (this.gate)
            this.watchers.Remove(owner);
        this.StopIfIdle();
    }

    /// <summary>Takes the hook out once no owner watches a key or every key, and text expansion isn't watching typing.</summary>
    void StopIfIdle()
    {
        lock (this.gate)
        {
            // Anyone still watching keeps the hook.
            if (this.watchers.Count > 0 || this.listeners.Count > 0 || this.typing != null)
                return;
        }
        if (this.thread == null)
            return;
        PostThreadMessage(this.threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        this.thread = null;
    }

    IntPtr OnKey(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code < 0)
            return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
        var info = Marshal.PtrToStructure<KbdLlHookStruct>(lParam);
        // Keys Notcho presses itself (Ctrl+V when pasting) are passed on untouched.
        if ((info.Flags & LLKHF_INJECTED) != 0)
            return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);

        var message = wParam.ToInt32();
        var down = message is WM_KEYDOWN or WM_SYSKEYDOWN;
        var up = message is WM_KEYUP or WM_SYSKEYUP;
        bool watched;
        lock (this.gate)
            watched = this.watchers.Values.Any(w => w.IsFor(info.VkCode, down, up));
        var typed = this.typing;
        // An owner's key is never typing; a modifier alone changes nothing.
        if (down && typed != null && !watched && !ModifierKeys.Contains(info.VkCode) && typed(this.Read(info)))
            return new IntPtr(1);
        return this.HandleWatched(code, wParam, lParam, info, down, up);
    }

    /// <summary>
    /// What a key-down typed: its text, a backspace, or a reset for anything that moves the cursor, a shortcut (Ctrl, Alt
    /// or Windows held, but not AltGr), a dead key, a key for another window than the last, or a password box.
    /// </summary>
    TypedKey Read(KbdLlHookStruct info)
    {
        var window = GetForegroundWindow();
        var otherWindow = window != this.typedInto;
        this.typedInto = window;
        var control = GetAsyncKeyState(VK_CONTROL) < 0;
        var alt = GetAsyncKeyState(VK_MENU) < 0;
        var shortcut = (control != alt) || GetAsyncKeyState(VK_LWIN) < 0 || GetAsyncKeyState(VK_RWIN) < 0;
        var thread = GetWindowThreadProcessId(window, out _);
        if (otherWindow || shortcut || MovingKeys.Contains(info.VkCode) || IsPasswordBox(thread))
            return TypedKey.Reset;
        if (info.VkCode == VK_BACK)
            return TypedKey.Backspace;
        if (info.VkCode == VK_RETURN)
            return new TypedKey(TypedKind.Text, "\n");
        if (info.VkCode == VK_TAB)
            return new TypedKey(TypedKind.Text, "\t");

        var state = new byte[256];
        if (GetAsyncKeyState(VK_SHIFT) < 0)
            state[VK_SHIFT] = 0x80;
        if ((GetKeyState(VK_CAPITAL) & 1) != 0)
            state[VK_CAPITAL] = 1;
        // AltGr is Ctrl and Alt together: the layout's third level (€, @ on many keyboards).
        if (control && alt)
        {
            state[VK_CONTROL] = 0x80;
            state[VK_MENU] = 0x80;
        }
        var buffer = new char[8];
        // Flag 4: read without changing the keyboard's state, so a dead key still works in the app it's meant for.
        var count = ToUnicodeEx(info.VkCode, info.ScanCode, state, buffer, buffer.Length, 4, GetKeyboardLayout(thread));
        if (count <= 0)
            return TypedKey.Reset;
        var text = new string(buffer, 0, Math.Min(count, buffer.Length));
        return text.Any(Char.IsControl) ? TypedKey.Reset : new TypedKey(TypedKind.Text, text);
    }

    /// <summary>
    /// The focused control of the window in front is a classic password box (an Edit with ES_PASSWORD). Password fields
    /// drawn by browsers and other toolkits can't be seen from here.
    /// </summary>
    static bool IsPasswordBox(uint thread)
    {
        var info = new GuiThreadInfo { Size = Marshal.SizeOf<GuiThreadInfo>() };
        if (!GetGUIThreadInfo(thread, ref info) || info.Focus == IntPtr.Zero)
            return false;
        var name = new char[16];
        var length = GetClassName(info.Focus, name, name.Length);
        var edit = new string(name, 0, Math.Max(0, length)).Equals("Edit", StringComparison.OrdinalIgnoreCase);
        return edit && (GetWindowLong(info.Focus, GWL_STYLE) & ES_PASSWORD) != 0;
    }

    /// <summary>The watched owners' part of a key: kept from the app in front (an F13 to F19 key) or passed on.</summary>
    IntPtr HandleWatched(int code, IntPtr wParam, IntPtr lParam, KbdLlHookStruct info, bool down, bool up)
    {
        lock (this.gate)
        {
            // The owners whose key this is: theirs went down or up, and nobody else hears of it as another key.
            var mine = this.watchers.Where(w => w.Value.IsFor(info.VkCode, down, up)).ToList();
            foreach (var (owner, watcher) in mine)
            {
                // Held down, Windows repeats the key-down: only the first counts.
                if (down && !watcher.Held)
                {
                    watcher.Held = true;
                    this.Raise(owner, GlobalKeyEvent.Down);
                }
                else if (up && watcher.Held)
                {
                    watcher.Held = false;
                    this.Raise(owner, GlobalKeyEvent.Up);
                }
            }

            if (down && info.VkCode == VK_ESCAPE)
            {
                foreach (var owner in this.watchers.Keys)
                    this.Raise(owner, GlobalKeyEvent.Escape);
            }
            else if (down)
            {
                // Pressed while another owner's key is held (another owner's key too): theirs was a shortcut.
                foreach (var (owner, _) in this.watchers.Where(w => w.Value.Held && w.Value.Vk != info.VkCode))
                    this.Raise(owner, GlobalKeyEvent.OtherKey);
            }

            // Every key for those showing them: the first key-down of a press, not a modifier on its own, and not a
            // watched key, which is Notcho's own.
            var first = down && this.pressed.Add(info.VkCode);
            if (up)
                this.pressed.Remove(info.VkCode);
            var typed = first && this.listeners.Count > 0 && mine.Count == 0 && !Modifiers.Contains(info.VkCode);
            var name = typed ? KeyName(info.VkCode) : null;
            if (name != null)
            {
                var stroke = new KeyStroke(Held(), name, info.ExtraInfo == WindowsRemoteInput.PostedMark);
                this.dispatcher.Dispatch(() => this.Typed?.Invoke(this, stroke));
            }

            // An F13 to F19 key or a shortcut is kept from the app in front, so it never types; a modifier goes through.
            if (mine.Any(w => !w.Value.Modifier))
            {
                if (down && mine.Any(w => w.Value.Shortcut is { } m && (m & (KeyStrokeModifiers.Option | KeyStrokeModifiers.Command)) != 0))
                    MaskMenuKey();
                return new IntPtr(1);
            }
        }
        return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    void Raise(string owner, GlobalKeyEvent e) => this.dispatcher.Dispatch(() => this.Changed?.Invoke(this, new GlobalKeyEventArgs(owner, e)));

    // ---------------------------------------------------------------------------------------------
    // Every key, for showing them
    // ---------------------------------------------------------------------------------------------

    const uint MAPVK_VK_TO_CHAR = 2;

    [DllImport("user32.dll", EntryPoint = "MapVirtualKeyW")]
    static extern uint MapVirtualKey(uint code, uint mapType);

    /// <summary>Shift, Ctrl, Alt (either side), the Windows keys and Caps Lock: held with a key, never shown alone.</summary>
    static readonly HashSet<uint> Modifiers = [0x10, 0x11, 0x12, 0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, 0x5B, 0x5C, 0x14];

    /// <summary>Keys that type nothing, by virtual key, named as <see cref="KeyStrokes"/> knows them.</summary>
    static readonly Dictionary<uint, string> NamedKeys = new()
    {
        [0x0D] = "Return", [0x1B] = "Escape", [0x09] = "Tab", [0x20] = "Space", [0x08] = "Delete", [0x2E] = "ForwardDelete",
        [0x25] = "Left", [0x26] = "Up", [0x27] = "Right", [0x28] = "Down", [0x24] = "Home", [0x23] = "End",
        [0x21] = "PageUp", [0x22] = "PageDown", [0x2D] = "Insert", [0x2C] = "PrintScreen"
    };

    /// <summary>The modifiers held now. Read as the key goes down, so it's what was held with it.</summary>
    static KeyStrokeModifiers Held()
    {
        static bool IsDown(int key) => (GetAsyncKeyState(key) & 0x8000) != 0;
        var held = KeyStrokeModifiers.None;
        if (IsDown(0x11))
            held |= KeyStrokeModifiers.Control;
        if (IsDown(0x12))
            held |= KeyStrokeModifiers.Option;
        if (IsDown(0x10))
            held |= KeyStrokeModifiers.Shift;
        if (IsDown(0x5B) || IsDown(0x5C))
            held |= KeyStrokeModifiers.Command;
        return held;
    }

    /// <summary>
    /// A key by name: one that types nothing as <see cref="KeyStrokes"/> names it, an F key, a letter or digit as on its
    /// cap, the number pad's digits as digits, and anything else by the character the keyboard's layout gives it; null
    /// when there's none.
    /// </summary>
    static string? KeyName(uint vk)
    {
        if (NamedKeys.TryGetValue(vk, out var named))
            return named;
        if (vk is >= 0x70 and <= 0x87)
            return $"F{vk - 0x70 + 1}";
        if (vk is >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A)
            return ((char)vk).ToString();
        if (vk is >= 0x60 and <= 0x69)
            return ((char)('0' + vk - 0x60)).ToString();
        var character = MapVirtualKey(vk, MAPVK_VK_TO_CHAR) & 0x7FFF;
        return character == 0 ? null : ((char)character).ToString();
    }
}

using System.Runtime.InteropServices;
using Shiny;
using Notcho.Platform;

namespace Notcho.Windows;

/// <summary>
/// The watched keys (Dictation's, Capture's), anywhere: one low-level keyboard hook (no administrator rights), on a
/// thread of its own with a message loop, so a slow UI thread never holds up the keyboard. A modifier held alone passes through; an F13 to F19
/// key is kept from the app in front. Windows needs nothing allowed for it, but can't see keys meant for apps run as
/// administrator.
/// </summary>
[Singleton]
sealed partial class WindowsGlobalKey : IGlobalKey
{
    const int WH_KEYBOARD_LL = 13;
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

    /// <summary>One owner's key, and whether it's down now.</summary>
    sealed class Watcher(string binding, uint vk, bool modifier)
    {
        public string Binding { get; } = binding;
        public uint Vk { get; } = vk;
        public bool Modifier { get; } = modifier;
        public bool Held { get; set; }
    }

    readonly IDispatcher dispatcher;
    readonly HookProc proc;
    /// <summary>Guards <see cref="watchers"/> and their held state, read on the hook's thread and set on the UI one.</summary>
    readonly object gate = new();
    /// <summary>Each owner's key, by owner.</summary>
    readonly Dictionary<string, Watcher> watchers = new();
    Thread? thread;
    uint threadId;

    public WindowsGlobalKey(IDispatcher dispatcher)
    {
        this.dispatcher = dispatcher;
        this.proc = this.OnKey;
    }

    public event EventHandler<GlobalKeyEventArgs>? Changed;

    public IReadOnlyList<string> Bindings { get; } = ["RightControl", "RightOption", "RightShift", "RightCommand", "F13", "F14", "F15", "F16", "F17", "F18", "F19"];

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

    public bool Watch(string owner, string binding)
    {
        var name = Keys.ContainsKey(binding) ? binding : "RightControl";
        if (this.thread != null)
        {
            this.Keep(owner, name);
            return true;
        }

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
            while (GetMessage(out _, IntPtr.Zero, 0, 0) > 0)
            {
                // The hook is called from this loop; nothing else to do with the messages.
            }
            UnhookWindowsHookEx(hook);
        })
        { IsBackground = true, Name = "Notcho global keys" };
        this.thread.Start();
        // Waited for however long it takes: given up on early, the hook would go in anyway with nothing to stop it.
        ready.Wait();
        if (!hooked)
            this.thread = null;
        else
            this.Keep(owner, name);
        return hooked;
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
        {
            this.watchers.Remove(owner);
            // Another owner still watching keeps the hook.
            if (this.watchers.Count > 0)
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
        lock (this.gate)
        {
            // The owners whose key this is: theirs went down or up, and nobody else hears of it as another key.
            var mine = this.watchers.Where(w => w.Value.Vk == info.VkCode).ToList();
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

            // An F13 to F19 key is kept from the app in front, so it never types; a modifier goes through.
            if (mine.Any(w => !w.Value.Modifier))
                return new IntPtr(1);
        }
        return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    void Raise(string owner, GlobalKeyEvent e) => this.dispatcher.Dispatch(() => this.Changed?.Invoke(this, new GlobalKeyEventArgs(owner, e)));
}

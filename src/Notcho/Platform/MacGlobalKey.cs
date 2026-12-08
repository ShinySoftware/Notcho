using System.Runtime.InteropServices;
using AppKit;
using Shiny;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// The watched keys (Dictation's, Capture's), anywhere: one event tap on the session's key and modifier events, on a
/// thread and run loop of its own, so every key pressed anywhere never waits on Notcho's main thread. A
/// modifier held alone (right ⌥) is read from its flags-changed events and passed through untouched; an F13 to F19 key
/// is kept from the app in front, so it never types. Needs Accessibility. The tap does nothing itself but hand the
/// press on, and turns itself back on when macOS turns it off for being slow.
/// </summary>
[Singleton]
sealed class MacGlobalKey : IGlobalKey
{
    const string CoreGraphicsLib = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    const string CoreFoundationLib = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    const int SessionEventTap = 1;
    const int HeadInsertEventTap = 0;
    const int TapOptionDefault = 0;
    const uint KeyDown = 10;
    const uint KeyUp = 11;
    const uint FlagsChanged = 12;
    const uint TapDisabledByTimeout = 0xFFFFFFFE;
    const uint TapDisabledByUserInput = 0xFFFFFFFF;
    const int KeycodeField = 9;
    const int AutorepeatField = 8;
    const long EscapeKey = 53;

    [DllImport(CoreGraphicsLib)]
    static extern unsafe IntPtr CGEventTapCreate(int tap, int place, int options, ulong eventsOfInterest, delegate* unmanaged<IntPtr, uint, IntPtr, IntPtr, IntPtr> callback, IntPtr userInfo);

    [DllImport(CoreGraphicsLib)]
    static extern void CGEventTapEnable(IntPtr tap, [MarshalAs(UnmanagedType.I1)] bool enable);

    [DllImport(CoreGraphicsLib)]
    static extern long CGEventGetIntegerValueField(IntPtr evt, int field);

    [DllImport(CoreGraphicsLib)]
    static extern ulong CGEventGetFlags(IntPtr evt);

    [DllImport(CoreFoundationLib)]
    static extern IntPtr CFMachPortCreateRunLoopSource(IntPtr allocator, IntPtr port, nint order);

    [DllImport(CoreFoundationLib)]
    static extern IntPtr CFRunLoopGetCurrent();

    [DllImport(CoreFoundationLib)]
    static extern int CFRunLoopRunInMode(IntPtr mode, double seconds, [MarshalAs(UnmanagedType.I1)] bool returnAfterSourceHandled);

    [DllImport(CoreFoundationLib)]
    static extern void CFRunLoopStop(IntPtr runLoop);

    [DllImport(CoreFoundationLib)]
    static extern void CFRunLoopAddSource(IntPtr runLoop, IntPtr source, IntPtr mode);

    [DllImport(CoreFoundationLib)]
    static extern void CFRunLoopRemoveSource(IntPtr runLoop, IntPtr source, IntPtr mode);

    [DllImport(CoreFoundationLib)]
    static extern void CFMachPortInvalidate(IntPtr port);

    [DllImport(CoreFoundationLib)]
    static extern void CFRelease(IntPtr value);

    /// <summary>A key: its virtual key code, and for a modifier, the device flag that says it's down.</summary>
    readonly record struct Key(long Code, ulong Flag)
    {
        public bool IsModifier => this.Flag != 0;
    }

    static readonly Dictionary<string, Key> Keys = new()
    {
        ["RightOption"] = new(61, 0x40),
        ["RightCommand"] = new(54, 0x10),
        ["RightControl"] = new(62, 0x2000),
        ["RightShift"] = new(60, 0x04),
        ["Fn"] = new(63, 0x800000),
        ["F13"] = new(105, 0),
        ["F14"] = new(107, 0),
        ["F15"] = new(113, 0),
        ["F16"] = new(106, 0),
        ["F17"] = new(64, 0),
        ["F18"] = new(79, 0),
        ["F19"] = new(80, 0)
    };

    /// <summary>One owner's key, and whether it's down now.</summary>
    sealed class Watcher(string binding, Key key)
    {
        public string Binding { get; } = binding;
        public Key Key { get; } = key;
        public bool Held { get; set; }
    }

    /// <summary>The watcher running now, for the unmanaged callback.</summary>
    static MacGlobalKey? current;

    readonly IRemoteInput input;
    /// <summary>Guards <see cref="watchers"/> and their held state, read on the tap's thread and set on the main one.</summary>
    readonly object gate = new();
    /// <summary>Each owner's key, by owner.</summary>
    readonly Dictionary<string, Watcher> watchers = new();
    IntPtr tap;
    IntPtr loop;
    Thread? thread;
    volatile bool stopping;

    public MacGlobalKey(IRemoteInput input) => this.input = input;

    public event EventHandler<GlobalKeyEventArgs>? Changed;

    public IReadOnlyList<string> Bindings { get; } = ["RightOption", "RightCommand", "RightControl", "RightShift", "Fn", "F13", "F14", "F15", "F16", "F17", "F18", "F19"];

    public bool IsTrusted => this.input.IsTrusted;

    public void RequestTrust() => this.input.RequestTrust();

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
        var name = Keys.ContainsKey(binding) ? binding : "RightOption";
        if (this.tap != IntPtr.Zero)
        {
            this.Keep(owner, name);
            return true;
        }
        if (!this.IsTrusted)
            return false;

        current = this;
        this.stopping = false;
        using var ready = new ManualResetEventSlim();
        var worker = new Thread(() => this.Run(ready)) { IsBackground = true, Name = "Notcho global keys" };
        worker.Start();
        ready.Wait();
        if (this.tap == IntPtr.Zero)
        {
            worker.Join(TimeSpan.FromSeconds(1));
            return false;
        }
        this.thread = worker;
        this.Keep(owner, name);
        return true;
    }

    /// <summary>The owner's key from now, not held: only once the tap is there, so <see cref="Watched"/> is what's seen.</summary>
    void Keep(string owner, string name)
    {
        lock (this.gate)
            this.watchers[owner] = new Watcher(name, Keys[name]);
    }

    /// <summary>The tap's thread: makes the tap, runs its run loop until stopped, then takes the tap down.</summary>
    unsafe void Run(ManualResetEventSlim ready)
    {
        var mask = (1UL << (int)KeyDown) | (1UL << (int)KeyUp) | (1UL << (int)FlagsChanged);
        var port = CGEventTapCreate(SessionEventTap, HeadInsertEventTap, TapOptionDefault, mask, &OnEvent, IntPtr.Zero);
        if (port == IntPtr.Zero)
        {
            ready.Set();
            return;
        }

        var runLoop = CFRunLoopGetCurrent();
        var source = CFMachPortCreateRunLoopSource(IntPtr.Zero, port, 0);
        // The default mode, which this thread runs. Not "common modes": CFRunLoop knows that one only by the pointer of its
        // own constant, so a string with the same text names a mode that never runs, and the tap never sees a key.
        using var defaultMode = new Foundation.NSString("kCFRunLoopDefaultMode");
        CFRunLoopAddSource(runLoop, source, defaultMode.Handle);
        CGEventTapEnable(port, true);
        this.loop = runLoop;
        this.tap = port;
        ready.Set();

        // In slices rather than CFRunLoopRun, so a stop asked for before the loop got going is still seen.
        while (!this.stopping)
            CFRunLoopRunInMode(defaultMode.Handle, 1.0, false);

        CGEventTapEnable(port, false);
        CFRunLoopRemoveSource(runLoop, source, defaultMode.Handle);
        CFMachPortInvalidate(port);
        CFRelease(source);
        CFRelease(port);
    }

    public void Stop(string owner)
    {
        lock (this.gate)
        {
            this.watchers.Remove(owner);
            // Another owner still watching keeps the tap.
            if (this.watchers.Count > 0)
                return;
        }
        if (this.tap == IntPtr.Zero)
            return;
        this.stopping = true;
        CFRunLoopStop(this.loop);
        this.thread?.Join(TimeSpan.FromSeconds(2));
        this.thread = null;
        this.tap = IntPtr.Zero;
        this.loop = IntPtr.Zero;
        if (current == this)
            current = null;
    }

    [UnmanagedCallersOnly]
    static IntPtr OnEvent(IntPtr proxy, uint type, IntPtr evt, IntPtr userInfo)
    {
        try
        {
            return current?.Handle(type, evt) ?? evt;
        }
        catch
        {
            // Nothing may escape into the event system.
            return evt;
        }
    }

    /// <summary>Reads one event: the event to pass on, or zero to keep it from the app in front.</summary>
    IntPtr Handle(uint type, IntPtr evt)
    {
        if (type is TapDisabledByTimeout or TapDisabledByUserInput)
        {
            if (this.tap != IntPtr.Zero)
                CGEventTapEnable(this.tap, true);
            return evt;
        }

        var code = CGEventGetIntegerValueField(evt, KeycodeField);
        lock (this.gate)
        {
            // The owners whose key this is: theirs went down or up, and nobody else hears of it as another key.
            var mine = this.watchers.Where(w => w.Value.Key.Code == code).ToList();
            foreach (var (owner, watcher) in mine.Where(w => w.Value.Key.IsModifier && type == FlagsChanged))
            {
                var down = (CGEventGetFlags(evt) & watcher.Key.Flag) != 0;
                if (down != watcher.Held)
                {
                    watcher.Held = down;
                    this.Raise(owner, down ? GlobalKeyEvent.Down : GlobalKeyEvent.Up);
                }
            }

            var plain = mine.Where(w => !w.Value.Key.IsModifier && type is KeyDown or KeyUp).ToList();
            var repeat = plain.Count > 0 && CGEventGetIntegerValueField(evt, AutorepeatField) != 0;
            foreach (var (owner, watcher) in plain.Where(_ => !repeat))
            {
                watcher.Held = type == KeyDown;
                this.Raise(owner, watcher.Held ? GlobalKeyEvent.Down : GlobalKeyEvent.Up);
            }

            if (type == KeyDown && code == EscapeKey)
            {
                foreach (var owner in this.watchers.Keys)
                    this.Raise(owner, GlobalKeyEvent.Escape);
            }
            else if (type == KeyDown)
            {
                // Pressed while another owner's key is held (an F key of another owner's too): theirs was a shortcut.
                foreach (var (owner, _) in this.watchers.Where(w => w.Value.Held && w.Value.Key.Code != code))
                    this.Raise(owner, GlobalKeyEvent.OtherKey);
            }

            // An F13 to F19 key is kept from the app in front, so it never types; a modifier goes through.
            return plain.Count > 0 ? IntPtr.Zero : evt;
        }
    }

    /// <summary>Handed to the main thread, so the tap itself stays quick and every listener runs where it expects.</summary>
    void Raise(string owner, GlobalKeyEvent e) => NSApplication.SharedApplication.BeginInvokeOnMainThread(() => this.Changed?.Invoke(this, new GlobalKeyEventArgs(owner, e)));
}

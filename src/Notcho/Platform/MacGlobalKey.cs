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
/// press on, and turns itself back on when macOS turns it off for being slow. The same tap hands every key-down on to
/// <see cref="Typed"/> while an owner wants them all (Draw's showing keys), rather than a second tap for it.
/// </summary>
/// <remarks>
/// The same tap serves <see cref="ITypingWatcher"/> (Clipboard's text expansion), so there's only ever one: it also sees
/// mouse-downs then, which only reset what was typed. Each key typed is read down to what it typed and handed on at once;
/// nothing typed is kept here. Keys Notcho posts itself (its own paste and backspaces) are told apart by their process.
/// </remarks>
[Singleton]
sealed class MacGlobalKey : IGlobalKey, ITypingWatcher
{
    const string CoreGraphicsLib = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    const string CoreFoundationLib = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    const int SessionEventTap = 1;
    const int HeadInsertEventTap = 0;
    const int TapOptionDefault = 0;
    const uint LeftMouseDown = 1;
    const uint RightMouseDown = 3;
    const uint OtherMouseDown = 25;
    const uint KeyDown = 10;
    const uint KeyUp = 11;
    const uint FlagsChanged = 12;
    const uint TapDisabledByTimeout = 0xFFFFFFFE;
    const uint TapDisabledByUserInput = 0xFFFFFFFF;
    const int KeycodeField = 9;
    const int AutorepeatField = 8;
    /// <summary><c>kCGEventSourceUserData</c>: <see cref="MacRemoteInput.PostedMark"/> on what Notcho posted itself.</summary>
    const int SourceUserDataField = 42;
    const long EscapeKey = 53;
    const long BackspaceKey = 51;
    const long ReturnKey = 36;
    const long EnterKey = 76;
    const long TabKey = 48;
    const int SourceProcessField = 41;
    const int TargetProcessField = 40;
    const ulong CommandFlag = 0x100000;
    const ulong ControlFlag = 0x40000;

    /// <summary>
    /// Keys that type nothing but move the cursor or take text away somewhere it can't be followed (Esc, forward delete,
    /// Home, End, Page Up and Down, the arrows): what was typed lately no longer leads up to the cursor.
    /// </summary>
    static readonly HashSet<long> MovingKeys = [EscapeKey, 117, 115, 119, 116, 121, 123, 124, 125, 126];

    [DllImport(CoreGraphicsLib)]
    static extern void CGEventKeyboardGetUnicodeString(IntPtr evt, nuint maxLength, out nuint actualLength, [Out] char[] buffer);

    [DllImport("/System/Library/Frameworks/Carbon.framework/Carbon")]
    [return: MarshalAs(UnmanagedType.I1)]
    static extern bool IsSecureEventInputEnabled();

    [DllImport(CoreGraphicsLib)]
    static extern unsafe IntPtr CGEventTapCreate(int tap, int place, int options, ulong eventsOfInterest, delegate* unmanaged<IntPtr, uint, IntPtr, IntPtr, IntPtr> callback, IntPtr userInfo);

    [DllImport(CoreGraphicsLib)]
    static extern void CGEventTapEnable(IntPtr tap, [MarshalAs(UnmanagedType.I1)] bool enable);

    [DllImport(CoreGraphicsLib)]
    static extern long CGEventGetIntegerValueField(IntPtr evt, int field);

    [DllImport(CoreGraphicsLib)]
    static extern ulong CGEventGetFlags(IntPtr evt);

    [DllImport(CoreGraphicsLib)]
    static extern unsafe void CGEventKeyboardGetUnicodeString(IntPtr evt, nuint maxLength, out nuint length, char* text);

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

    /// <summary>One owner's key, and whether it's down now. A shortcut's key counts only with exactly its modifiers held.</summary>
    sealed class Watcher(string binding, Key key, ulong shortcutFlags = 0)
    {
        public string Binding { get; } = binding;
        public Key Key { get; } = key;
        /// <summary>The modifier flags a shortcut's key is pressed with; zero for a key held on its own.</summary>
        public ulong ShortcutFlags { get; } = shortcutFlags;
        public bool IsShortcut => this.ShortcutFlags != 0;
        public bool Held { get; set; }

        /// <summary>
        /// The event is this owner's key: its code, and for a shortcut, a key-down with exactly its modifiers held (⌃, ⌥, ⇧
        /// and ⌘; fn and the number pad's flag come with the arrows by themselves) or a key-up while it's down.
        /// </summary>
        public bool IsFor(long code, uint type, ulong flags)
        {
            if (this.Key.Code != code)
                return false;
            if (!this.IsShortcut)
                return true;
            return type == KeyDown ? (flags & ShortcutModifierMask) == this.ShortcutFlags : type == KeyUp && this.Held;
        }
    }

    /// <summary>The modifiers a shortcut is told apart by.</summary>
    const ulong ShortcutModifierMask = ControlFlag | OptionFlag | ShiftFlag | CommandFlag;

    /// <summary>
    /// The keys a shortcut can be made with (<see cref="KeyShortcuts.Keys"/>), by name, as virtual key codes: the keys
    /// that type nothing first, then the caps of a US keyboard, as the keys are read by their place. Made when first
    /// asked for, as the tables it's made from are further down and static fields are set in the order they're written.
    /// </summary>
    static Dictionary<string, long> ShortcutCodes => shortcutCodes ??= NamedKeys
        .GroupBy(k => k.Value, StringComparer.OrdinalIgnoreCase)
        .Select(g => (Name: g.Key, Code: g.Min(k => k.Key)))
        .Concat(Caps.Select(c => (Name: c.Value, Code: c.Key)))
        .DistinctBy(k => k.Name, StringComparer.OrdinalIgnoreCase)
        .ToDictionary(k => k.Name, k => k.Code, StringComparer.OrdinalIgnoreCase);

    static Dictionary<string, long>? shortcutCodes;

    /// <summary>A shortcut's modifiers as the event's flags have them.</summary>
    static ulong FlagsOf(KeyStrokeModifiers modifiers)
    {
        var flags = 0UL;
        if (modifiers.HasFlag(KeyStrokeModifiers.Control))
            flags |= ControlFlag;
        if (modifiers.HasFlag(KeyStrokeModifiers.Option))
            flags |= OptionFlag;
        if (modifiers.HasFlag(KeyStrokeModifiers.Shift))
            flags |= ShiftFlag;
        if (modifiers.HasFlag(KeyStrokeModifiers.Command))
            flags |= CommandFlag;
        return flags;
    }

    /// <summary>The watcher running now, for the unmanaged callback.</summary>
    static MacGlobalKey? current;

    readonly IRemoteInput input;
    /// <summary>Guards <see cref="watchers"/> and their held state, read on the tap's thread and set on the main one.</summary>
    readonly object gate = new();
    /// <summary>Each owner's key, by owner.</summary>
    readonly Dictionary<string, Watcher> watchers = new();
    /// <summary>The owners every key pressed is handed on to (<see cref="Typed"/>).</summary>
    readonly HashSet<string> listeners = [];
    IntPtr tap;
    IntPtr loop;
    Thread? thread;
    volatile bool stopping;
    /// <summary>Where typed keys go while text expansion is on; read on the tap's thread.</summary>
    volatile Func<TypedKey, bool>? typing;
    /// <summary>The process the last key typed went to, on the tap's thread: a key for another app starts afresh.</summary>
    long typedInto;

    public MacGlobalKey(IRemoteInput input)
    {
        this.input = input;
        // Accessibility taken away: the tap goes at once, keeping who watches what; given back, it's made again for them.
        MacTapGuard.Lost += this.TakeDown;
        MacTapGuard.Regained += () =>
        {
            if (this.IsWanted())
                this.EnsureTap();
        };
    }

    public event EventHandler<GlobalKeyEventArgs>? Changed;

    public event EventHandler<KeyStroke>? Typed;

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

    public bool CanWatchShortcuts => true;

    public bool Watch(string owner, string binding)
    {
        if (!this.EnsureTap())
            return false;
        var shortcut = KeyShortcuts.Parse(binding);
        if (shortcut != null && ShortcutCodes.TryGetValue(shortcut.Key, out var code))
        {
            lock (this.gate)
                this.watchers[owner] = new Watcher(KeyShortcuts.Format(shortcut), new Key(code, 0), FlagsOf(shortcut.Modifiers));
            return true;
        }
        this.Keep(owner, Keys.ContainsKey(binding) ? binding : "RightOption");
        return true;
    }

    bool ITypingWatcher.Start(Func<TypedKey, bool> typed)
    {
        if (!this.EnsureTap())
            return false;
        this.typedInto = 0;
        this.typing = typed;
        return true;
    }

    void ITypingWatcher.Stop()
    {
        this.typing = null;
        this.StopIfIdle();
    }

    /// <summary>Every key from now handed on to <see cref="Typed"/>, through the same tap as the watched keys.</summary>
    public bool WatchAll(string owner)
    {
        if (!this.EnsureTap())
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

    /// <summary>The tap, made on a thread of its own when there's none yet. False when macOS won't allow it (Accessibility).</summary>
    bool EnsureTap()
    {
        if (this.tap != IntPtr.Zero)
            return true;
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
        // Mouse-downs too, for text expansion: a click puts the cursor somewhere else. Moves and drags are never asked for.
        var mask = (1UL << (int)KeyDown) | (1UL << (int)KeyUp) | (1UL << (int)FlagsChanged)
            | (1UL << (int)LeftMouseDown) | (1UL << (int)RightMouseDown) | (1UL << (int)OtherMouseDown);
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
        MacTapGuard.Add(this, port);
        ready.Set();

        // In slices rather than CFRunLoopRun, so a stop asked for before the loop got going is still seen.
        while (!this.stopping)
            CFRunLoopRunInMode(defaultMode.Handle, 1.0, false);

        MacTapGuard.Remove(this);
        CGEventTapEnable(port, false);
        CFRunLoopRemoveSource(runLoop, source, defaultMode.Handle);
        CFMachPortInvalidate(port);
        CFRelease(source);
        CFRelease(port);
    }

    public void Stop(string owner)
    {
        lock (this.gate)
            this.watchers.Remove(owner);
        this.StopIfIdle();
    }

    /// <summary>Takes the tap down once no owner watches a key or every key, and text expansion isn't watching typing.</summary>
    void StopIfIdle()
    {
        // Anyone still watching keeps the tap.
        if (!this.IsWanted())
            this.TakeDown();
    }

    /// <summary>Someone watches a key or every key, or text expansion is watching typing.</summary>
    bool IsWanted()
    {
        lock (this.gate)
            return this.watchers.Count > 0 || this.listeners.Count > 0 || this.typing != null;
    }

    /// <summary>Takes the tap down, whoever still wants it: when it's idle, or when Accessibility has gone.</summary>
    void TakeDown()
    {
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
            // Never armed again once Notcho isn't allowed: macOS would hold every key and click for it (see MacTapGuard).
            if (this.tap != IntPtr.Zero && MacTapGuard.Allowed)
                CGEventTapEnable(this.tap, true);
            return evt;
        }

        if (type is LeftMouseDown or RightMouseDown or OtherMouseDown)
        {
            this.typing?.Invoke(TypedKey.Reset);
            return evt;
        }

        // Whether it's an owner's key is asked before the watchers see it, as a shortcut's key-down marks it held.
        var watchedKey = type == KeyDown && this.IsWatchedKey(evt);
        var passed = this.HandleWatched(type, evt);
        // An owner's key (kept from the app or not) is never typing; any other key-down passed on may be.
        var typed = this.typing;
        if (typed == null || type != KeyDown || passed == IntPtr.Zero || watchedKey)
            return passed;
        return typed(this.Read(evt)) ? IntPtr.Zero : passed;
    }

    bool IsWatchedKey(IntPtr evt)
    {
        var code = CGEventGetIntegerValueField(evt, KeycodeField);
        var flags = CGEventGetFlags(evt);
        lock (this.gate)
            return this.watchers.Values.Any(w => w.IsFor(code, KeyDown, flags));
    }

    /// <summary>
    /// What a key-down typed: its text, a backspace, or a reset for anything that moves the cursor, a shortcut, a key for
    /// another app than the last, Secure Keyboard Entry, or a key Notcho posted itself.
    /// </summary>
    TypedKey Read(IntPtr evt)
    {
        if (CGEventGetIntegerValueField(evt, SourceProcessField) == Environment.ProcessId)
            return TypedKey.Reset;
        var target = CGEventGetIntegerValueField(evt, TargetProcessField);
        var otherApp = target != this.typedInto;
        this.typedInto = target;
        var code = CGEventGetIntegerValueField(evt, KeycodeField);
        var flags = CGEventGetFlags(evt);
        if (otherApp || (flags & (CommandFlag | ControlFlag)) != 0 || MovingKeys.Contains(code) || IsSecureEventInputEnabled())
            return TypedKey.Reset;
        if (code == BackspaceKey)
            return TypedKey.Backspace;
        if (code is ReturnKey or EnterKey)
            return new TypedKey(TypedKind.Text, "\n");
        if (code == TabKey)
            return new TypedKey(TypedKind.Text, "\t");

        var buffer = new char[8];
        CGEventKeyboardGetUnicodeString(evt, (nuint)buffer.Length, out var length, buffer);
        var text = new string(buffer, 0, (int)Math.Min(length, (nuint)buffer.Length));
        // A dead key (⌥E) types nothing yet; anything else that isn't printable is a key that can't be followed.
        return text.Length == 0 || text.Any(Char.IsControl) ? TypedKey.Reset : new TypedKey(TypedKind.Text, text);
    }

    /// <summary>The watched owners' part of an event: the event to pass on, or zero to keep it from the app in front.</summary>
    IntPtr HandleWatched(uint type, IntPtr evt)
    {
        var code = CGEventGetIntegerValueField(evt, KeycodeField);
        var flags = CGEventGetFlags(evt);
        lock (this.gate)
        {
            // The owners whose key this is: theirs went down or up, and nobody else hears of it as another key.
            var mine = this.watchers.Where(w => w.Value.IsFor(code, type, flags)).ToList();
            foreach (var (owner, watcher) in mine.Where(w => w.Value.Key.IsModifier && type == FlagsChanged))
            {
                var down = (flags & watcher.Key.Flag) != 0;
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

            // Every key for those showing them: not a repeat, and not a watched key, which is Notcho's own.
            var typed = type == KeyDown && this.listeners.Count > 0 && mine.Count == 0 && CGEventGetIntegerValueField(evt, AutorepeatField) == 0;
            if (typed)
            {
                var stroke = Stroke(evt, code);
                NSApplication.SharedApplication.BeginInvokeOnMainThread(() => this.Typed?.Invoke(this, stroke));
            }

            // An F13 to F19 key or a shortcut is kept from the app in front, so it never types; a modifier goes through.
            return plain.Count > 0 ? IntPtr.Zero : evt;
        }
    }

    /// <summary>Handed to the main thread, so the tap itself stays quick and every listener runs where it expects.</summary>
    void Raise(string owner, GlobalKeyEvent e) => NSApplication.SharedApplication.BeginInvokeOnMainThread(() => this.Changed?.Invoke(this, new GlobalKeyEventArgs(owner, e)));

    // ---------------------------------------------------------------------------------------------
    // Every key, for showing them
    // ---------------------------------------------------------------------------------------------

    const ulong ShiftFlag = 0x20000;
    const ulong OptionFlag = 0x80000;

    /// <summary>Keys that type nothing, by virtual key code, named as <see cref="KeyStrokes"/> knows them.</summary>
    static readonly Dictionary<long, string> NamedKeys = new()
    {
        [36] = "Return", [76] = "Return", [48] = "Tab", [49] = "Space", [51] = "Delete", [53] = "Escape", [117] = "ForwardDelete",
        [123] = "Left", [124] = "Right", [125] = "Down", [126] = "Up", [115] = "Home", [119] = "End", [116] = "PageUp", [121] = "PageDown",
        [114] = "Insert",
        [122] = "F1", [120] = "F2", [99] = "F3", [118] = "F4", [96] = "F5", [97] = "F6", [98] = "F7", [100] = "F8", [101] = "F9",
        [109] = "F10", [103] = "F11", [111] = "F12", [105] = "F13", [107] = "F14", [113] = "F15", [106] = "F16", [64] = "F17",
        [79] = "F18", [80] = "F19", [90] = "F20"
    };

    /// <summary>
    /// The character on each key of a US keyboard, by virtual key code: what's shown when ⇧, ⌥ or ⌃ is held, as the
    /// character the key types then (⇧4 types $, ⌥S types ß, ⌃C a control code) isn't what's on its cap.
    /// </summary>
    static readonly Dictionary<long, string> Caps = new()
    {
        [0] = "A", [11] = "B", [8] = "C", [2] = "D", [14] = "E", [3] = "F", [5] = "G", [4] = "H", [34] = "I", [38] = "J",
        [40] = "K", [37] = "L", [46] = "M", [45] = "N", [31] = "O", [35] = "P", [12] = "Q", [15] = "R", [1] = "S", [17] = "T",
        [32] = "U", [9] = "V", [13] = "W", [7] = "X", [16] = "Y", [6] = "Z",
        [29] = "0", [18] = "1", [19] = "2", [20] = "3", [21] = "4", [23] = "5", [22] = "6", [26] = "7", [28] = "8", [25] = "9",
        [27] = "-", [24] = "=", [33] = "[", [30] = "]", [42] = "\\", [41] = ";", [39] = "'", [43] = ",", [47] = ".", [44] = "/", [50] = "`"
    };

    /// <summary>
    /// A key-down as it's shown: its modifiers, and the key by name or by the character on it. With nothing held but ⌘
    /// that's the character it types in the keyboard's own layout; with ⇧, ⌥ or ⌃ held, its cap on a US keyboard.
    /// </summary>
    static KeyStroke Stroke(IntPtr evt, long code)
    {
        var flags = CGEventGetFlags(evt);
        var modifiers = KeyStrokeModifiers.None;
        if ((flags & ControlFlag) != 0)
            modifiers |= KeyStrokeModifiers.Control;
        if ((flags & OptionFlag) != 0)
            modifiers |= KeyStrokeModifiers.Option;
        if ((flags & ShiftFlag) != 0)
            modifiers |= KeyStrokeModifiers.Shift;
        if ((flags & CommandFlag) != 0)
            modifiers |= KeyStrokeModifiers.Command;

        var posted = CGEventGetIntegerValueField(evt, SourceUserDataField) == MacRemoteInput.PostedMark;
        if (NamedKeys.TryGetValue(code, out var named))
            return new KeyStroke(modifiers, named, posted);
        var changed = (modifiers & (KeyStrokeModifiers.Control | KeyStrokeModifiers.Option | KeyStrokeModifiers.Shift)) != 0;
        var typed = changed ? null : TypedText(evt);
        return new KeyStroke(modifiers, typed ?? (Caps.TryGetValue(code, out var cap) ? cap : "?"), posted);
    }

    /// <summary>The character a key-down types, or null when it's none worth showing (a control code, or nothing).</summary>
    static unsafe string? TypedText(IntPtr evt)
    {
        var buffer = stackalloc char[4];
        CGEventKeyboardGetUnicodeString(evt, 4, out var length, buffer);
        if (length == 0)
            return null;
        var text = new string(buffer, 0, (int)length);
        return text.Any(Char.IsControl) || String.IsNullOrWhiteSpace(text) ? null : text;
    }
}

using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Notcho.Platform;

namespace Notcho.Linux;

/// <summary>
/// The watched keys on X11, anywhere: XRecord's record of every key pressed, read on a thread of its own with two display
/// connections of its own (XRecord takes one over; the other controls it and holds the grabs), so GTK's connection and its
/// main thread are never involved. A modifier held on its own (right Ctrl) is seen and passed through, as on the other
/// heads; an F13 to F19 key or a shortcut is also grabbed on the root window, so the app in front never gets it. X needs
/// nothing allowed for any of this. The same record hands every key-down on to <see cref="Typed"/> while an owner wants
/// them all (Draw's showing keys).
/// </summary>
/// <remarks>
/// Keys are read by their place (the kernel's codes, which are X's less 8), as the other heads read them. A grab another
/// app already holds can't be taken: that key is still seen, just not kept from the app in front. An X error from a grab
/// would otherwise end the process (Xlib's default handler), so a handler of Notcho's own is in place only while grabbing.
/// </remarks>
sealed class X11GlobalKeys : IGlobalKey, IDisposable
{
    /// <summary>How long the thread waits for X before looking at what it's been asked to do.</summary>
    const int PollMilliseconds = 100;

    /// <summary>The instance whose thread is reading the record, for XRecord's unmanaged callback (made on that thread).</summary>
    static X11GlobalKeys? current;

    /// <summary>A grab failed: set by the error handler, on the keys' thread.</summary>
    static volatile bool grabFailed;

    /// <summary>One owner's key, and whether it's down now. A shortcut's key counts only with exactly its modifiers held.</summary>
    sealed class Watcher(string binding, int code, KeyStrokeModifiers? shortcut = null)
    {
        public string Binding { get; } = binding;
        /// <summary>The kernel's code for the key.</summary>
        public int Code { get; } = code;
        /// <summary>The modifiers a shortcut's key is pressed with; null for a key held on its own.</summary>
        public KeyStrokeModifiers? Shortcut { get; } = shortcut;
        public bool Held { get; set; }

        /// <summary>The key is grabbed from the app in front: an F key or a shortcut, never a modifier on its own.</summary>
        public bool Grabs => !LinuxKeys.IsModifier(this.Code);

        /// <summary>The key is this owner's: its code, and for a shortcut, a key-down with exactly its modifiers or a key-up while it's down.</summary>
        public bool IsFor(int code, bool down, KeyStrokeModifiers held)
        {
            if (this.Code != code)
                return false;
            if (this.Shortcut is not { } wanted)
                return true;
            return down ? held == wanted : this.Held;
        }
    }

    readonly IDispatcher dispatcher;
    readonly ILogger logger;
    /// <summary>Guards <see cref="watchers"/> and <see cref="listeners"/>, read on the keys' thread and set on the main one.</summary>
    readonly object gate = new();
    readonly Dictionary<string, Watcher> watchers = new();
    readonly HashSet<string> listeners = [];
    /// <summary>X's codes of the keys down now, on the keys' thread, so a key held isn't handed on again as it repeats.</summary>
    readonly HashSet<int> pressed = [];
    /// <summary>The grabs in place, on the keys' thread: X's code and modifiers.</summary>
    readonly HashSet<(int Code, uint Modifiers)> grabbed = [];
    /// <summary>Read into by XQueryKeymap: a bit per X key code, set while it's down.</summary>
    readonly byte[] keymap = new byte[32];
    Thread? thread;
    volatile bool stopping;
    /// <summary>The watched keys changed: the thread grabs what it should and lets go of the rest.</summary>
    volatile bool regrab;
    IntPtr control;

    public X11GlobalKeys(IDispatcher dispatcher, ILogger logger)
    {
        this.dispatcher = dispatcher;
        this.logger = logger;
    }

    public event EventHandler<GlobalKeyEventArgs>? Changed;

    public event EventHandler<KeyStroke>? Typed;

    public IReadOnlyList<string> Bindings => LinuxKeys.X11Bindings;

    /// <summary>X lets any app see every key: there's nothing to allow.</summary>
    public bool IsTrusted => true;

    public void RequestTrust()
    {
    }

    public bool CanWatchShortcuts => true;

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
        if (!this.EnsureThread())
            return false;
        var shortcut = KeyShortcuts.Parse(binding);
        var shortcutCode = shortcut == null ? null : LinuxKeys.Code(shortcut.Key);
        lock (this.gate)
        {
            if (shortcut != null && shortcutCode is { } code)
            {
                this.watchers[owner] = new Watcher(KeyShortcuts.Format(shortcut), code, shortcut.Modifiers);
            }
            else
            {
                var name = LinuxKeys.X11Bindings.Contains(binding) ? binding : LinuxKeys.X11Bindings[0];
                this.watchers[owner] = new Watcher(name, LinuxKeys.Code(name)!.Value);
            }
        }
        this.regrab = true;
        return true;
    }

    public void Stop(string owner)
    {
        lock (this.gate)
            this.watchers.Remove(owner);
        this.regrab = true;
        this.StopIfIdle();
    }

    public bool WatchAll(string owner)
    {
        if (!this.EnsureThread())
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

    public void Dispose() => this.TakeDown();

    /// <summary>The thread reading the record, started when there's none. False when X won't record (no display, no XRecord).</summary>
    bool EnsureThread()
    {
        if (this.thread != null)
            return true;
        this.stopping = false;
        var started = false;
        using var ready = new ManualResetEventSlim();
        var worker = new Thread(() =>
        {
            this.Run(ready, ok => started = ok);
        }) { IsBackground = true, Name = "Notcho global keys (X11)" };
        worker.Start();
        ready.Wait();
        if (!started)
        {
            worker.Join(TimeSpan.FromSeconds(1));
            return false;
        }
        this.thread = worker;
        return true;
    }

    void StopIfIdle()
    {
        bool wanted;
        lock (this.gate)
            wanted = this.watchers.Count > 0 || this.listeners.Count > 0;
        if (!wanted)
            this.TakeDown();
    }

    void TakeDown()
    {
        if (this.thread == null)
            return;
        this.stopping = true;
        this.thread.Join(TimeSpan.FromSeconds(2));
        this.thread = null;
    }

    /// <summary>
    /// The keys' thread: opens its two connections, records every key press and release, and waits on both for X until
    /// stopped, grabbing keys as the watched ones change. Everything X is done here, so no connection is used by two threads.
    /// </summary>
    unsafe void Run(ManualResetEventSlim ready, Action<bool> started)
    {
        IntPtr control;
        IntPtr data;
        try
        {
            control = Xlib.XOpenDisplay(null);
            data = Xlib.XOpenDisplay(null);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            this.logger.LogWarning(ex, "No libX11 for the global keys");
            started(false);
            ready.Set();
            return;
        }

        var context = 0UL;
        var range = IntPtr.Zero;
        var events = IntPtr.Zero;
        try
        {
            if (control == IntPtr.Zero || data == IntPtr.Zero)
            {
                started(false);
                ready.Set();
                return;
            }

            // Device events from KeyPress to KeyRelease: XRecordRange's device_events (first and last) are its 19th and 20th bytes.
            range = Xlib.XRecordAllocRange();
            Marshal.WriteByte(range, 18, Xlib.KeyPress);
            Marshal.WriteByte(range, 19, Xlib.KeyRelease);
            var clients = Xlib.RecordAllClients;
            context = Xlib.XRecordCreateContext(control, 0, ref clients, 1, ref range, 1);
            Xlib.XSync(control, 0);
            current = this;
            if (context == 0 || Xlib.XRecordEnableContextAsync(data, context, &OnRecord, IntPtr.Zero) == 0)
            {
                started(false);
                ready.Set();
                return;
            }

            this.control = control;
            this.regrab = true;
            started(true);
            ready.Set();

            // An XEvent is 24 longs; the grabbed keys' events are read into it and dropped (the record has them already).
            events = Marshal.AllocHGlobal(24 * sizeof(long));
            var fds = stackalloc Xlib.PollFd[2];
            fds[0] = new Xlib.PollFd { Fd = Xlib.XConnectionNumber(data), Events = Xlib.PollIn };
            fds[1] = new Xlib.PollFd { Fd = Xlib.XConnectionNumber(control), Events = Xlib.PollIn };
            while (!this.stopping)
            {
                if (this.regrab)
                {
                    this.regrab = false;
                    this.Grab(control);
                }
                Xlib.XRecordProcessReplies(data);
                while (Xlib.XPending(control) > 0)
                    Xlib.XNextEvent(control, events);
                Xlib.poll(fds, 2, PollMilliseconds);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // No libXtst: XRecord can't be asked.
            this.logger.LogWarning(ex, "No XRecord for the global keys");
            started(false);
            ready.Set();
        }
        finally
        {
            this.ReleaseGrabs(control);
            if (context != 0)
            {
                Xlib.XRecordDisableContext(control, context);
                Xlib.XRecordFreeContext(control, context);
                Xlib.XSync(control, 0);
            }
            if (range != IntPtr.Zero)
                Xlib.XFree(range);
            if (events != IntPtr.Zero)
                Marshal.FreeHGlobal(events);
            if (data != IntPtr.Zero)
                Xlib.XCloseDisplay(data);
            if (control != IntPtr.Zero)
                Xlib.XCloseDisplay(control);
            this.control = IntPtr.Zero;
            this.pressed.Clear();
            if (current == this)
                current = null;
        }
    }

    /// <summary>
    /// The grabs as the watched keys want them: each F key or shortcut on the root window, with and without Caps Lock and
    /// Num Lock (X counts them as modifiers), and none left for a key no longer watched.
    /// </summary>
    unsafe void Grab(IntPtr display)
    {
        HashSet<(int Code, uint Modifiers)> wanted;
        lock (this.gate)
        {
            wanted = this.watchers.Values
                .Where(w => w.Grabs)
                .SelectMany(w => w.Shortcut is { } modifiers
                    ? Locks(LinuxKeys.X11Mask(modifiers)).Select(m => (LinuxKeys.X11Code(w.Code), m))
                    : [(LinuxKeys.X11Code(w.Code), Xlib.AnyModifier)])
                .ToHashSet();
        }
        if (wanted.SetEquals(this.grabbed))
            return;

        var root = Xlib.XDefaultRootWindow(display);
        grabFailed = false;
        var previous = Xlib.XSetErrorHandler(&OnError);
        try
        {
            foreach (var (code, modifiers) in this.grabbed.Except(wanted))
                Xlib.XUngrabKey(display, code, modifiers, root);
            foreach (var (code, modifiers) in wanted.Except(this.grabbed))
                Xlib.XGrabKey(display, code, modifiers, root, 0, Xlib.GrabModeAsync, Xlib.GrabModeAsync);
            // The errors come back by now, while Notcho's handler is the one in place.
            Xlib.XSync(display, 0);
        }
        finally
        {
            Xlib.XSetErrorHandler(previous);
        }
        if (grabFailed)
            this.logger.LogInformation("Another app holds one of the watched keys: it's seen, but not kept from the app in front");
        this.grabbed.Clear();
        this.grabbed.UnionWith(wanted);
    }

    void ReleaseGrabs(IntPtr display)
    {
        if (display == IntPtr.Zero || this.grabbed.Count == 0)
            return;
        var root = Xlib.XDefaultRootWindow(display);
        foreach (var (code, modifiers) in this.grabbed)
            Xlib.XUngrabKey(display, code, modifiers, root);
        this.grabbed.Clear();
    }

    /// <summary>A shortcut's modifiers with Caps Lock and Num Lock on and off, as each is a grab of its own.</summary>
    static IEnumerable<uint> Locks(uint modifiers) =>
    [
        modifiers,
        modifiers | Xlib.LockMask,
        modifiers | Xlib.Mod2Mask,
        modifiers | Xlib.LockMask | Xlib.Mod2Mask
    ];

    [UnmanagedCallersOnly]
    static int OnError(IntPtr display, IntPtr error)
    {
        grabFailed = true;
        return 0;
    }

    /// <summary>
    /// XRecord's callback, on the keys' thread inside <see cref="Xlib.XRecordProcessReplies"/>: a key event as the wire has
    /// it (its type, its code, and its state, the modifiers held, at byte 28). Nothing may escape into Xlib.
    /// </summary>
    [UnmanagedCallersOnly]
    static void OnRecord(IntPtr closure, IntPtr intercepted)
    {
        try
        {
            // XRecordInterceptData: id_base, server_time and client_seq (longs), category and client_swapped (ints), data, data_len.
            var category = Marshal.ReadInt32(intercepted, 24);
            var data = Marshal.ReadIntPtr(intercepted, 32);
            var length = Marshal.ReadInt64(intercepted, 40) * 4;
            if (category == Xlib.RecordFromServer && data != IntPtr.Zero && length >= 32)
            {
                var type = Marshal.ReadByte(data, 0) & 0x7f;
                var code = Marshal.ReadByte(data, 1);
                var state = (ushort)Marshal.ReadInt16(data, 28);
                if (type is Xlib.KeyPress or Xlib.KeyRelease)
                    current?.Handle(type == Xlib.KeyPress, code, state);
            }
        }
        catch
        {
            // A key missed is better than the record's thread gone.
        }
        finally
        {
            Xlib.XRecordFreeData(intercepted);
        }
    }

    /// <summary>One key going down or up, on the keys' thread: the owners whose key it is, Esc, a shortcut typed over a held key, and every key for those showing them.</summary>
    void Handle(bool down, int x11Code, uint state)
    {
        var repeat = down && !this.pressed.Add(x11Code);
        // A key held repeats as a release and a press again: a release while X still has the key down is one of those.
        if (!down && this.IsDown(x11Code))
            return;
        if (!down)
            this.pressed.Remove(x11Code);
        if (repeat)
            return;

        var code = LinuxKeys.FromX11Code(x11Code);
        var held = LinuxKeys.FromX11Mask(state);
        lock (this.gate)
        {
            var mine = this.watchers.Where(w => w.Value.IsFor(code, down, held)).ToList();
            foreach (var (owner, watcher) in mine.Where(w => w.Value.Held != down))
            {
                watcher.Held = down;
                this.Raise(owner, down ? GlobalKeyEvent.Down : GlobalKeyEvent.Up);
            }

            if (down && code == LinuxKeys.EscapeCode)
            {
                foreach (var owner in this.watchers.Keys)
                    this.Raise(owner, GlobalKeyEvent.Escape);
            }
            else if (down)
            {
                foreach (var (owner, _) in this.watchers.Where(w => w.Value.Held && w.Value.Code != code))
                    this.Raise(owner, GlobalKeyEvent.OtherKey);
            }

            var stroke = down && mine.Count == 0 && this.listeners.Count > 0 ? LinuxKeys.Stroke(code, held) : null;
            if (stroke != null)
                this.dispatcher.Dispatch(() => this.Typed?.Invoke(this, stroke));
        }
    }

    /// <summary>X has the key down now (a round trip on the control connection, made only for a key-up).</summary>
    bool IsDown(int x11Code)
    {
        if (this.control == IntPtr.Zero)
            return false;
        Xlib.XQueryKeymap(this.control, this.keymap);
        return (this.keymap[x11Code / 8] & (1 << (x11Code % 8))) != 0;
    }

    void Raise(string owner, GlobalKeyEvent e) => this.dispatcher.Dispatch(() => this.Changed?.Invoke(this, new GlobalKeyEventArgs(owner, e)));
}

using System.Runtime.InteropServices;
using AppKit;
using Shiny;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// Dictation's key, anywhere: an event tap on the session's key and modifier events, on the main run loop. A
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
    static extern IntPtr CFRunLoopGetMain();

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

    /// <summary>The watcher running now, for the unmanaged callback.</summary>
    static MacGlobalKey? current;

    readonly IRemoteInput input;
    IntPtr tap;
    IntPtr source;
    Key watched;
    bool held;

    public MacGlobalKey(IRemoteInput input) => this.input = input;

    public event EventHandler<GlobalKeyEvent>? Changed;

    public IReadOnlyList<string> Bindings { get; } = ["RightOption", "RightCommand", "RightControl", "RightShift", "Fn", "F13", "F14", "F15", "F16", "F17", "F18", "F19"];

    public bool IsTrusted => this.input.IsTrusted;

    public void RequestTrust() => this.input.RequestTrust();

    public bool IsWatching => this.tap != IntPtr.Zero;

    public unsafe bool Watch(string binding)
    {
        if (!Keys.TryGetValue(binding, out var key))
            key = Keys["RightOption"];
        this.watched = key;
        this.held = false;
        if (this.tap != IntPtr.Zero)
            return true;
        if (!this.IsTrusted)
            return false;

        current = this;
        var mask = (1UL << (int)KeyDown) | (1UL << (int)KeyUp) | (1UL << (int)FlagsChanged);
        this.tap = CGEventTapCreate(SessionEventTap, HeadInsertEventTap, TapOptionDefault, mask, &OnEvent, IntPtr.Zero);
        if (this.tap == IntPtr.Zero)
            return false;
        this.source = CFMachPortCreateRunLoopSource(IntPtr.Zero, this.tap, 0);
        using var common = new Foundation.NSString("kCFRunLoopCommonModes");
        CFRunLoopAddSource(CFRunLoopGetMain(), this.source, common.Handle);
        CGEventTapEnable(this.tap, true);
        return true;
    }

    public void Stop()
    {
        if (this.tap == IntPtr.Zero)
            return;
        CGEventTapEnable(this.tap, false);
        using var common = new Foundation.NSString("kCFRunLoopCommonModes");
        CFRunLoopRemoveSource(CFRunLoopGetMain(), this.source, common.Handle);
        CFMachPortInvalidate(this.tap);
        CFRelease(this.source);
        CFRelease(this.tap);
        this.tap = IntPtr.Zero;
        this.source = IntPtr.Zero;
        this.held = false;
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
        var key = this.watched;
        if (key.IsModifier && type == FlagsChanged && code == key.Code)
        {
            var down = (CGEventGetFlags(evt) & key.Flag) != 0;
            if (down != this.held)
            {
                this.held = down;
                this.Raise(down ? GlobalKeyEvent.Down : GlobalKeyEvent.Up);
            }
            return evt;
        }

        if (!key.IsModifier && code == key.Code && type is KeyDown or KeyUp)
        {
            var repeat = CGEventGetIntegerValueField(evt, AutorepeatField) != 0;
            if (!repeat)
            {
                this.held = type == KeyDown;
                this.Raise(this.held ? GlobalKeyEvent.Down : GlobalKeyEvent.Up);
            }
            return IntPtr.Zero;
        }

        if (type == KeyDown && code == EscapeKey)
            this.Raise(GlobalKeyEvent.Escape);
        else if (type == KeyDown && this.held)
            this.Raise(GlobalKeyEvent.OtherKey);
        return evt;
    }

    /// <summary>Handed on after the tap returns, so the tap itself stays quick.</summary>
    void Raise(GlobalKeyEvent e) => NSApplication.SharedApplication.BeginInvokeOnMainThread(() => this.Changed?.Invoke(this, e));
}

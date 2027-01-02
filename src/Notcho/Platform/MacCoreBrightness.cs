using System.Runtime.InteropServices;
using Foundation;
using Notcho.Platform;
using ObjCRuntime;

namespace Notcho.MacOS;

/// <summary>
/// The keyboard's backlight through CoreBrightness's <c>KeyboardBrightnessClient</c> (private, as the keyboard's own
/// brightness keys use it): the first keyboard with a light, read and set by its id. Looked up at run time and messaged
/// through <c>objc_msgSend</c>; where the class isn't there, it isn't supported.
/// </summary>
[Singleton]
sealed class MacKeyboardLight : IKeyboardLight
{
    readonly IntPtr client;
    readonly ulong keyboard;

    public MacKeyboardLight()
    {
        if (!MacCoreBrightness.Loaded)
            return;
        var type = MacCoreBrightness.ClassNamed("KeyboardBrightnessClient");
        if (type == IntPtr.Zero)
            return;
        this.client = MacCoreBrightness.Send(MacCoreBrightness.Send(type, Selector.GetHandle("alloc")), Selector.GetHandle("init"));
        var ids = MacCoreBrightness.Send(this.client, Selector.GetHandle("copyKeyboardBacklightIDs"));
        using var list = Runtime.GetNSObject<NSArray>(ids, owns: true);
        var first = list == null || list.Count == 0 ? null : list.GetItem<NSNumber>(0);
        if (first != null)
            this.keyboard = first.UInt64Value;
    }

    public bool IsSupported => this.client != IntPtr.Zero && this.keyboard != 0;

    public double? Level => this.IsSupported ? Math.Clamp(BrightnessFor(this.client, Selector.GetHandle("brightnessForKeyboard:"), this.keyboard), 0, 1) : null;

    public void SetLevel(double level)
    {
        if (!this.IsSupported)
            return;
        // Automatic dimming would undo it in a moment, as it does when the keys are pressed.
        EnableAuto(this.client, Selector.GetHandle("enableAutoBrightness:forKeyboard:"), false, this.keyboard);
        SetBrightness(this.client, Selector.GetHandle("setBrightness:forKeyboard:"), (float)Math.Clamp(level, 0, 1), this.keyboard);
    }

    [DllImport(MacCoreBrightness.ObjCLib, EntryPoint = "objc_msgSend")]
    static extern float BrightnessFor(IntPtr receiver, IntPtr selector, ulong keyboard);

    [DllImport(MacCoreBrightness.ObjCLib, EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.I1)]
    static extern bool SetBrightness(IntPtr receiver, IntPtr selector, float level, ulong keyboard);

    [DllImport(MacCoreBrightness.ObjCLib, EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.I1)]
    static extern bool EnableAuto(IntPtr receiver, IntPtr selector, [MarshalAs(UnmanagedType.I1)] bool on, ulong keyboard);
}

/// <summary>
/// Night Shift through CoreBrightness's <c>CBBlueLightClient</c> (private, as Control Centre's switch uses it): its
/// status read into the framework's own struct, and <c>setEnabled:</c>, which lasts until the schedule next changes it.
/// </summary>
[Singleton]
sealed unsafe class MacNightShift : INightShift
{
    readonly IntPtr client;

    public MacNightShift()
    {
        if (!MacCoreBrightness.Loaded)
            return;
        var type = MacCoreBrightness.ClassNamed("CBBlueLightClient");
        if (type != IntPtr.Zero)
            this.client = MacCoreBrightness.Send(MacCoreBrightness.Send(type, Selector.GetHandle("alloc")), Selector.GetHandle("init"));
    }

    public bool IsSupported => this.client != IntPtr.Zero && GetBool(this.client, Selector.GetHandle("supported"));

    public bool IsOn
    {
        get
        {
            if (this.client == IntPtr.Zero)
                return false;
            var status = default(Status);
            return GetStatus(this.client, Selector.GetHandle("getBlueLightStatus:"), &status) && status.Enabled != 0;
        }
    }

    public void Set(bool on)
    {
        if (this.client != IntPtr.Zero)
            SetEnabled(this.client, Selector.GetHandle("setEnabled:"), on);
    }

    /// <summary>The framework's status, 40 bytes: whether it's warm now, switched on, its schedule, and whether it's there.</summary>
    [StructLayout(LayoutKind.Sequential)]
    struct Status
    {
        public byte Active;
        public byte Enabled;
        public byte SunSchedulePermitted;
        public int Mode;
        public int FromHour, FromMinute, ToHour, ToMinute;
        public ulong DisableFlags;
        public byte Available;
    }

    [DllImport(MacCoreBrightness.ObjCLib, EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.I1)]
    static extern bool GetBool(IntPtr receiver, IntPtr selector);

    [DllImport(MacCoreBrightness.ObjCLib, EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.I1)]
    static extern bool GetStatus(IntPtr receiver, IntPtr selector, Status* status);

    [DllImport(MacCoreBrightness.ObjCLib, EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.I1)]
    static extern bool SetEnabled(IntPtr receiver, IntPtr selector, [MarshalAs(UnmanagedType.I1)] bool on);
}

/// <summary>CoreBrightness, loaded once so its classes can be looked up by name.</summary>
static class MacCoreBrightness
{
    public const string ObjCLib = "/usr/lib/libobjc.dylib";

    public static readonly bool Loaded = NativeLibrary.TryLoad("/System/Library/PrivateFrameworks/CoreBrightness.framework/CoreBrightness", out _);

    [DllImport(ObjCLib, EntryPoint = "objc_msgSend")]
    public static extern IntPtr Send(IntPtr receiver, IntPtr selector);

    /// <summary>
    /// A class by name, asked of the runtime: never <c>Class.GetHandle</c> with a constant, which a release build links
    /// as a direct reference to the class, and a private one isn't there to link.
    /// </summary>
    public static IntPtr ClassNamed(string name) => objc_getClass(name);

    [DllImport(ObjCLib, CharSet = CharSet.Ansi)]
    static extern IntPtr objc_getClass(string name);
}

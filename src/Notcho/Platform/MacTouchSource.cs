using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Foundation;
using Microsoft.Extensions.Logging;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// Every finger on this Mac's trackpads and Magic Mice, through MultitouchSupport (a private framework, as SkyLight is
/// elsewhere in Notcho): its device list, each device started with a contact callback that runs on the framework's own
/// thread. It takes nothing from the system and asks for no permission: the pointer and clicks carry on as ever. Devices
/// plugged in while it reads are found by looking at the list again every few seconds. Holding the pointer still unhooks
/// it from the mouse (<c>CGAssociateMouseAndMouseCursorPosition</c>, as Keyboard and Mouse does), never moving it.
/// </summary>
/// <remarks>
/// The contact's layout (96 bytes) and the families are the framework's as they've been for years and as macOS 27 still
/// has them (its list and a trackpad's size read here); untried with a finger on a pad. A Magic Mouse is family 112 or 113.
/// </remarks>
[Singleton]
sealed unsafe class MacTouchSource : ITouchSource, IDisposable
{
    const string MultitouchLib = "/System/Library/PrivateFrameworks/MultitouchSupport.framework/MultitouchSupport";
    const string CoreFoundationLib = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    const string CoreGraphicsLib = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";

    static readonly TimeSpan LookAgain = TimeSpan.FromSeconds(3);

    // What's reading now, for the callback, which has no context of its own.
    static MacTouchSource? reading;

    readonly ILogger logger;
    readonly object gate = new();
    readonly Dictionary<IntPtr, Pad> pads = new();
    readonly List<IntPtr> lists = [];
    readonly bool loads;
    readonly MacScrollHold scrolls = new();
    Action<TouchFrame>? handler;
    Timer? looking;
    int watchers;

    public MacTouchSource(ILogger<MacTouchSource> logger)
    {
        this.logger = logger;
        this.loads = NativeLibrary.TryLoad(MultitouchLib, out _);
    }

    public bool IsSupported => this.loads;

    public bool ReadsMagicMouse => this.loads;

    public bool TapsClick
    {
        get
        {
            // The built-in and Bluetooth trackpads keep Tap to click apart; either on counts.
            foreach (var suite in new[] { "com.apple.AppleMultitouchTrackpad", "com.apple.driver.AppleBluetoothMultitouch.trackpad" })
            {
                using var defaults = new NSUserDefaults(suite, NSUserDefaultsType.SuiteName);
                if (defaults.BoolForKey("Clicking"))
                    return true;
            }
            return false;
        }
    }

    public TouchModifiers Modifiers
    {
        get
        {
            var flags = CGEventSourceFlagsState(HidSystemState);
            var fine = (flags & ShiftFlag) != 0 && (flags & OptionFlag) != 0;
            var gate = (flags & FnFlag) != 0 || (flags & ControlFlag) != 0;
            return (fine ? TouchModifiers.Fine : TouchModifiers.None) | (gate ? TouchModifiers.Gate : TouchModifiers.None);
        }
    }

    public IDisposable Watch(Action<TouchFrame> frame)
    {
        lock (this.gate)
        {
            this.handler = frame;
            if (this.watchers++ == 0)
            {
                reading = this;
                this.Look();
                this.looking = new Timer(_ => this.Look(), null, LookAgain, LookAgain);
            }
        }
        return new Watching(this);
    }

    public void HoldPointer(bool hold) => CGAssociateMouseAndMouseCursorPosition(!hold);

    public void HoldScroll(bool hold) => this.scrolls.Hold(hold);

    public void Dispose()
    {
        lock (this.gate)
        {
            this.watchers = 0;
            this.StopAll();
        }
    }

    void Release()
    {
        lock (this.gate)
        {
            if (--this.watchers > 0)
                return;
            this.StopAll();
        }
        // Never left holding the pointer or the scrolls by a slide that was under way.
        CGAssociateMouseAndMouseCursorPosition(true);
        this.scrolls.Hold(false);
    }

    void StopAll()
    {
        this.looking?.Dispose();
        this.looking = null;
        foreach (var device in this.pads.Keys)
        {
            MTUnregisterContactFrameCallback(device, &OnContacts);
            MTDeviceStop(device);
        }
        this.pads.Clear();
        foreach (var list in this.lists)
            CFRelease(list);
        this.lists.Clear();
        this.handler = null;
        reading = null;
    }

    /// <summary>Starts every device not read yet: at first, and every few seconds for one plugged in.</summary>
    void Look()
    {
        lock (this.gate)
        {
            if (this.watchers == 0)
                return;
            try
            {
                var list = MTDeviceCreateList();
                if (list == IntPtr.Zero)
                    return;
                var known = this.pads.Values.Select(p => p.DeviceId).ToHashSet();
                var count = CFArrayGetCount(list);
                var fresh = Enumerable.Range(0, (int)count).Select(i => CFArrayGetValueAtIndex(list, i)).Select(device => (Device: device, Id: IdOf(device))).Where(d => !known.Contains(d.Id)).ToList();
                foreach (var (device, id) in fresh)
                {
                    int family = 0, width = 0, height = 0;
                    MTDeviceGetFamilyID(device, &family);
                    MTDeviceGetSensorSurfaceDimensions(device, &width, &height);
                    var kind = family is 112 or 113 ? TouchPadKind.MagicMouse : TouchPadKind.Trackpad;
                    this.pads[device] = new Pad(id, id.ToString("x"), kind, height > 0 ? (double)width / height : 1.6, width / 100.0);
                    MTRegisterContactFrameCallback(device, &OnContacts);
                    MTDeviceStart(device, 0);
                }
                var added = fresh.Count > 0;
                // A list whose devices are read is kept, as they're its; one that added nothing goes.
                if (added)
                    this.lists.Add(list);
                else
                    CFRelease(list);
            }
            catch (Exception ex)
            {
                this.logger.LogWarning(ex, "Couldn't read the trackpads");
            }
        }
    }

    static ulong IdOf(IntPtr device)
    {
        ulong id = 0;
        MTDeviceGetDeviceID(device, &id);
        return id;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static int OnContacts(IntPtr device, Contact* touches, int count, double time, int frame)
    {
        try
        {
            var source = reading;
            if (source == null)
                return 0;
            Pad? pad;
            Action<TouchFrame>? handler;
            lock (source.gate)
            {
                source.pads.TryGetValue(device, out pad);
                handler = source.handler;
            }
            if (pad == null || handler == null)
                return 0;
            var contacts = new List<TouchContact>(count);
            for (var i = 0; i < count; i++)
            {
                var touch = touches[i];
                // 4 and 5 are on the pad, 6 and 7 lifting; hovering and out of range aren't touches.
                if (touch.State is >= 4 and <= 7)
                    contacts.Add(new TouchContact(touch.Identifier, touch.X, touch.Y, touch.MajorAxis, touch.State <= 5));
            }
            handler(new TouchFrame(pad.Name, pad.Kind, pad.Aspect, TimeSpan.FromSeconds(time), contacts));
        }
        catch (Exception)
        {
            // Nothing may escape into the framework's thread.
        }
        return 0;
    }

    sealed record Pad(ulong DeviceId, string Name, TouchPadKind Kind, double Aspect, double WidthMm);

    sealed class Watching(MacTouchSource source) : IDisposable
    {
        int done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref this.done, 1) == 0)
                source.Release();
        }
    }

    /// <summary>One finger as the framework hands it over.</summary>
    [StructLayout(LayoutKind.Sequential)]
    struct Contact
    {
        public int Frame;
        public double Timestamp;
        public int Identifier;
        public int State;
        public int FingerId;
        public int HandId;
        public float X;
        public float Y;
        public float VelocityX;
        public float VelocityY;
        public float Size;
        public int Zero1;
        public float Angle;
        public float MajorAxis;
        public float MinorAxis;
        public float AbsoluteX;
        public float AbsoluteY;
        public float AbsoluteVelocityX;
        public float AbsoluteVelocityY;
        public int Zero2;
        public int Zero3;
        public float Density;
    }

    const int HidSystemState = 1;
    const ulong ShiftFlag = 0x20000;
    const ulong ControlFlag = 0x40000;
    const ulong OptionFlag = 0x80000;
    const ulong FnFlag = 0x800000;

    [DllImport(MultitouchLib)]
    static extern IntPtr MTDeviceCreateList();

    [DllImport(MultitouchLib)]
    static extern void MTRegisterContactFrameCallback(IntPtr device, delegate* unmanaged[Cdecl]<IntPtr, Contact*, int, double, int, int> callback);

    [DllImport(MultitouchLib)]
    static extern void MTUnregisterContactFrameCallback(IntPtr device, delegate* unmanaged[Cdecl]<IntPtr, Contact*, int, double, int, int> callback);

    [DllImport(MultitouchLib)]
    static extern int MTDeviceStart(IntPtr device, int mode);

    [DllImport(MultitouchLib)]
    static extern int MTDeviceStop(IntPtr device);

    [DllImport(MultitouchLib)]
    static extern int MTDeviceGetFamilyID(IntPtr device, int* family);

    [DllImport(MultitouchLib)]
    static extern int MTDeviceGetDeviceID(IntPtr device, ulong* id);

    [DllImport(MultitouchLib)]
    static extern int MTDeviceGetSensorSurfaceDimensions(IntPtr device, int* width, int* height);

    [DllImport(CoreFoundationLib)]
    static extern nint CFArrayGetCount(IntPtr array);

    [DllImport(CoreFoundationLib)]
    static extern IntPtr CFArrayGetValueAtIndex(IntPtr array, nint index);

    [DllImport(CoreFoundationLib)]
    static extern void CFRelease(IntPtr value);

    [DllImport(CoreGraphicsLib)]
    static extern ulong CGEventSourceFlagsState(int state);

    [DllImport(CoreGraphicsLib)]
    static extern int CGAssociateMouseAndMouseCursorPosition([MarshalAs(UnmanagedType.I1)] bool connected);
}

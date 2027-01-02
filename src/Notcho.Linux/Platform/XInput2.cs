using System.Runtime.InteropServices;

namespace Notcho.Linux;

/// <summary>
/// The XInput2 calls, and the Xlib ones for grabbing and moving the pointer, behind <see cref="X11InputCapture"/>: raw
/// events from every device (the person's own keyboard and mouse told from XTest's by the slave device they came from),
/// the pointer and keyboard grabbed for the Keyboard and Mouse feature, and XFixes to hide the pointer meanwhile. On
/// display connections of the capture's own, never GTK's. Each library is loaded only when one of its calls is first made.
/// </summary>
static unsafe class XInput2
{
    const string X11Library = "libX11.so.6";
    const string XiLibrary = "libXi.so.6";
    const string XfixesLibrary = "libXfixes.so.3";

    /// <summary>Xlib's event type for an extension's event carrying data of its own (every XInput2 event).</summary>
    public const int GenericEvent = 35;
    public const int RawKeyPress = 13;
    public const int RawKeyRelease = 14;
    public const int RawButtonPress = 15;
    public const int RawButtonRelease = 16;
    public const int RawMotion = 17;
    public const int AllDevices = 0;
    public const int AllMasterDevices = 1;
    /// <summary>XIDeviceInfo's use for a slave pointer and keyboard, and a floating slave.</summary>
    public const int SlavePointer = 3;
    public const int SlaveKeyboard = 4;
    public const int FloatingSlave = 5;
    /// <summary>XIValuatorClassInfo's type, and its mode for a device that says where it is rather than how far it moved.</summary>
    public const int ValuatorClass = 2;
    public const int ModeAbsolute = 1;
    public const int GrabModeAsync = 1;
    public const int GrabSuccess = 0;
    /// <summary>The size of Xlib's XEvent union, which XNextEvent fills.</summary>
    public const int EventSize = 192;

    [StructLayout(LayoutKind.Sequential)]
    public struct EventMask
    {
        public int DeviceId;
        public int MaskLength;
        public byte* Mask;
    }

    /// <summary>Xlib's XGenericEventCookie, the start of a generic event once its data is fetched.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct Cookie
    {
        public int Type;
        public ulong Serial;
        public int SendEvent;
        public IntPtr Display;
        public int Extension;
        public int EvType;
        public uint CookieId;
        public IntPtr Data;
    }

    /// <summary>XIRawEvent: what a device did, before the server applied anything to it.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct RawEvent
    {
        public int Type;
        public ulong Serial;
        public int SendEvent;
        public IntPtr Display;
        public int Extension;
        public int EvType;
        public ulong Time;
        public int DeviceId;
        public int SourceId;
        public int Detail;
        public int Flags;
        public int MaskLength;
        public byte* Mask;
        public double* Values;
        public double* RawValues;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DeviceInfo
    {
        public int DeviceId;
        public IntPtr Name;
        public int Use;
        public int Attachment;
        public int Enabled;
        public int ClassCount;
        public IntPtr* Classes;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct ValuatorClassInfo
    {
        public int Type;
        public int SourceId;
        public int Number;
        public ulong Label;
        public double Min;
        public double Max;
        public double Value;
        public int Resolution;
        public int Mode;
    }

    [DllImport(X11Library)]
    public static extern int XQueryExtension(IntPtr display, string name, out int opcode, out int firstEvent, out int firstError);

    [DllImport(X11Library)]
    public static extern int XGetEventData(IntPtr display, Cookie* cookie);

    [DllImport(X11Library)]
    public static extern void XFreeEventData(IntPtr display, Cookie* cookie);

    [DllImport(X11Library)]
    public static extern int XGrabPointer(IntPtr display, ulong window, int ownerEvents, uint eventMask, int pointerMode, int keyboardMode, ulong confineTo, ulong cursor, ulong time);

    [DllImport(X11Library)]
    public static extern int XUngrabPointer(IntPtr display, ulong time);

    [DllImport(X11Library)]
    public static extern int XGrabKeyboard(IntPtr display, ulong window, int ownerEvents, int pointerMode, int keyboardMode, ulong time);

    [DllImport(X11Library)]
    public static extern int XUngrabKeyboard(IntPtr display, ulong time);

    [DllImport(X11Library)]
    public static extern int XWarpPointer(IntPtr display, ulong source, ulong destination, int sourceX, int sourceY, uint sourceWidth, uint sourceHeight, int x, int y);

    [DllImport(X11Library)]
    public static extern int XQueryPointer(IntPtr display, ulong window, out ulong root, out ulong child, out int rootX, out int rootY, out int x, out int y, out uint mask);

    [DllImport(XiLibrary)]
    public static extern int XIQueryVersion(IntPtr display, ref int major, ref int minor);

    [DllImport(XiLibrary)]
    public static extern int XISelectEvents(IntPtr display, ulong window, EventMask* masks, int count);

    [DllImport(XiLibrary)]
    public static extern DeviceInfo* XIQueryDevice(IntPtr display, int deviceId, out int count);

    [DllImport(XiLibrary)]
    public static extern void XIFreeDeviceInfo(DeviceInfo* info);

    [DllImport(XfixesLibrary)]
    public static extern void XFixesHideCursor(IntPtr display, ulong window);

    [DllImport(XfixesLibrary)]
    public static extern void XFixesShowCursor(IntPtr display, ulong window);

    /// <summary>XInput2's major opcode on this display, once it's 2.2 or later; null where there's none (or no libXi).</summary>
    public static int? Opcode(IntPtr display)
    {
        try
        {
            if (XQueryExtension(display, "XInputExtension", out var opcode, out _, out _) == 0)
                return null;
            int major = 2, minor = 2;
            return XIQueryVersion(display, ref major, ref minor) == 0 && (major > 2 || major == 2 && minor >= 2) ? opcode : null;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    /// <summary>The display has XInput2 2.2 and XTest, and the libraries are there.</summary>
    public static bool IsThere()
    {
        try
        {
            var display = Xlib.XOpenDisplay(null);
            if (display == IntPtr.Zero)
                return false;
            try
            {
                return Opcode(display) != null && Xlib.XTestQueryExtension(display, out _, out _, out _, out _) != 0;
            }
            finally
            {
                Xlib.XCloseDisplay(display);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    /// <summary>What's known of a slave device: whether it's XTest's (so what it does is Notcho's or another tool's posting) and whether it says where it is.</summary>
    public readonly record struct Device(bool IsXTest, bool IsAbsolute);

    /// <summary>Every slave device by its id.</summary>
    public static Dictionary<int, Device> Devices(IntPtr display)
    {
        var found = new Dictionary<int, Device>();
        var info = XIQueryDevice(display, AllDevices, out var count);
        if (info == null)
            return found;
        try
        {
            for (var i = 0; i < count; i++)
            {
                var device = info[i];
                if (device.Use is SlavePointer or SlaveKeyboard or FloatingSlave)
                    found[device.DeviceId] = new Device(Notcho.Platform.X11InputRules.IsXTest(Marshal.PtrToStringUTF8(device.Name) ?? ""), IsAbsolute(device));
            }
        }
        finally
        {
            XIFreeDeviceInfo(info);
        }
        return found;
    }

    /// <summary>The device's x or y valuator says where it is (a tablet, a virtual machine's pointer) rather than how far it went.</summary>
    static bool IsAbsolute(DeviceInfo device)
    {
        var absolute = false;
        for (var c = 0; c < device.ClassCount; c++)
        {
            var valuator = (ValuatorClassInfo*)device.Classes[c];
            absolute |= valuator->Type == ValuatorClass && valuator->Number < 2 && valuator->Mode == ModeAbsolute;
        }
        return absolute;
    }

    /// <summary>
    /// The first two valuators a raw event carries (the pointer's x and y), in the order the mask gives them: how far a
    /// relative device moved, where an absolute one is. Null for each the event doesn't carry.
    /// </summary>
    public static (double? X, double? Y) XY(RawEvent* e, bool raw)
    {
        var values = raw ? e->RawValues : e->Values;
        double? x = null;
        double? y = null;
        var index = 0;
        var bits = Math.Min(e->MaskLength * 8, 64);
        for (var bit = 0; bit < bits; bit++)
        {
            if ((e->Mask[bit >> 3] & (1 << (bit & 7))) != 0)
            {
                if (bit == 0)
                    x = values[index];
                else if (bit == 1)
                    y = values[index];
                index++;
            }
        }
        return (x, y);
    }
}

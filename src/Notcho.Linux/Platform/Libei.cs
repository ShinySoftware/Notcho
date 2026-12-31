using System.Runtime.InteropServices;

namespace Notcho.Linux;

/// <summary>
/// The libei calls behind <see cref="PortalInputCapture"/>: the input the desktop hands over while the InputCapture portal
/// has captured it comes as an EIS stream on a socket the portal gives (<c>ConnectToEIS</c>), which libei reads as a
/// receiver. Only what a receiver needs, from libei 1.x's <c>libei.h</c>; the library is loaded as it's first called, and
/// <see cref="IsThere"/> asks first.
/// </summary>
static class Libei
{
    const string Library = "libei.so.1";

    public const int Connect = 1;
    public const int Disconnect = 2;
    public const int SeatAdded = 3;
    public const int DeviceAdded = 5;
    public const int DeviceRemoved = 6;
    public const int Frame = 100;
    public const int StartEmulating = 200;
    public const int StopEmulating = 201;
    public const int PointerMotion = 300;
    public const int PointerMotionAbsolute = 400;
    public const int Button = 500;
    public const int ScrollDelta = 600;
    public const int ScrollDiscrete = 603;
    public const int KeyboardKey = 700;

    public const int CapPointer = 1 << 0;
    public const int CapPointerAbsolute = 1 << 1;
    public const int CapKeyboard = 1 << 2;
    public const int CapScroll = 1 << 4;
    public const int CapButton = 1 << 5;

    /// <summary>A notch of a wheel, as libei counts discrete scrolling.</summary>
    public const double Notch = 120;

    /// <summary>libei is installed.</summary>
    public static bool IsThere()
    {
        if (!NativeLibrary.TryLoad(Library, out var handle))
            return false;
        NativeLibrary.Free(handle);
        return true;
    }

    [DllImport(Library)]
    public static extern IntPtr ei_new_receiver(IntPtr userData);

    [DllImport(Library)]
    public static extern IntPtr ei_unref(IntPtr ei);

    [DllImport(Library)]
    public static extern void ei_configure_name(IntPtr ei, string name);

    /// <summary>Takes the descriptor over, closing it when the context goes.</summary>
    [DllImport(Library)]
    public static extern int ei_setup_backend_fd(IntPtr ei, int fd);

    [DllImport(Library)]
    public static extern int ei_get_fd(IntPtr ei);

    [DllImport(Library)]
    public static extern void ei_dispatch(IntPtr ei);

    [DllImport(Library)]
    public static extern IntPtr ei_get_event(IntPtr ei);

    [DllImport(Library)]
    public static extern IntPtr ei_event_unref(IntPtr ev);

    [DllImport(Library)]
    public static extern int ei_event_get_type(IntPtr ev);

    [DllImport(Library)]
    public static extern IntPtr ei_event_get_seat(IntPtr ev);

    /// <summary>
    /// Variadic in C, ended by a NULL: called with every capability wanted and a zero, which on Linux's calling conventions
    /// goes as an ordinary call does (integers in registers).
    /// </summary>
    [DllImport(Library)]
    public static extern void ei_seat_bind_capabilities(IntPtr seat, nint a, nint b, nint c, nint d, nint end);

    [DllImport(Library)]
    public static extern double ei_event_pointer_get_dx(IntPtr ev);

    [DllImport(Library)]
    public static extern double ei_event_pointer_get_dy(IntPtr ev);

    [DllImport(Library)]
    public static extern uint ei_event_button_get_button(IntPtr ev);

    [DllImport(Library)]
    [return: MarshalAs(UnmanagedType.U1)]
    public static extern bool ei_event_button_get_is_press(IntPtr ev);

    [DllImport(Library)]
    public static extern double ei_event_scroll_get_dx(IntPtr ev);

    [DllImport(Library)]
    public static extern double ei_event_scroll_get_dy(IntPtr ev);

    [DllImport(Library)]
    public static extern int ei_event_scroll_get_discrete_dx(IntPtr ev);

    [DllImport(Library)]
    public static extern int ei_event_scroll_get_discrete_dy(IntPtr ev);

    [DllImport(Library)]
    public static extern uint ei_event_keyboard_get_key(IntPtr ev);

    [DllImport(Library)]
    [return: MarshalAs(UnmanagedType.U1)]
    public static extern bool ei_event_keyboard_get_key_is_press(IntPtr ev);
}

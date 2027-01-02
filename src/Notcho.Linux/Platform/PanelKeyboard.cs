using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

namespace Notcho.Linux;

/// <summary>
/// Keeps the notch's window from taking the keyboard on X11 (XWayland included) except while a text box in it may be typed
/// in, and hands the keyboard back after, so the panel can be typed in as it is on a Mac.
/// </summary>
/// <remarks>
/// <para>
/// GTK 4 gives every X11 window the input hint and <c>WM_TAKE_FOCUS</c>, and takes the focus whenever the window manager
/// offers it, so a click on the notch took the keyboard from the app the person was in, which Snap and pasted snippets act
/// on. The notch's window is made ICCCM's "no input" kind instead (the input hint off and <c>WM_TAKE_FOCUS</c> taken out of
/// its protocols): clicks and scrolls still reach it, the keyboard doesn't. GTK writes the hint again each time the window
/// is shown, so it's set again on every map. While typing is allowed (<see cref="Allow"/>, only while the pointer is on the
/// box or it's being typed in, as <c>PanelMenu.LetType</c> asks) both are put back, so a click gives it the keyboard; once
/// no view in it is allowed any more they go again, and if the notch still has the keyboard then, it's given back to the
/// window that had it before (<c>_NET_ACTIVE_WINDOW</c>, as an app asks, with the X server's time).
/// </para>
/// <para>
/// <see cref="Take"/> is GTK's present, which the window manager weighs against focus stealing: granted after a click on the
/// nacho or the panel, possibly refused after a shortcut (the last input was the app in front's), and then the box takes
/// the keyboard at the first click in it.
/// </para>
/// <para>Native Wayland gives an app no way to hand the keyboard back, so there the panel isn't typed in (<see cref="WindowBackend.IsX11"/>).</para>
/// </remarks>
static partial class PanelKeyboard
{
    const string Xlib = "libX11.so.6";
    const string GtkLibrary = "libgtk-4.so.1";
    const long InputHint = 1;
    const int ClientMessage = 33;
    const long SubstructureRedirectMask = 1L << 20;
    const long SubstructureNotifyMask = 1L << 19;
    const int XaWindow = 33;
    /// <summary>_NET_ACTIVE_WINDOW's source: an application asking.</summary>
    const long FromApplication = 1;
    /// <summary>How long after the notch loses the keyboard the window manager has said which window has it.</summary>
    const uint ActiveSettlesMs = 150;
    const int IdlePriority = 200;

    /// <summary>
    /// A window typing may be allowed in: whether it's the notch's (kept from the keyboard otherwise), whether typing is
    /// allowed now, the X window to give the keyboard back to, and whether its focus is followed yet.
    /// </summary>
    sealed class WindowState
    {
        public bool Guarded;
        public bool Typing;
        public ulong Previous;
        public bool Watched;
    }

    static readonly ConditionalWeakTable<Gtk.Window, WindowState> States = new();

    /// <summary>
    /// The window each view allowed typing in and what to call when it loses the keyboard, by view: a view switching typing
    /// off from Unloaded may no longer have a window to find it by.
    /// </summary>
    static readonly Dictionary<View, (Gtk.Window Window, Action? Lost)> TypingViews = [];

    static WindowState StateOf(Gtk.Window native) => States.GetValue(native, _ => new WindowState());

    /// <summary>The notch's window is kept from the keyboard as soon as it exists, found by the title Shiny's notch service gives it.</summary>
    public static MauiAppBuilder Register(MauiAppBuilder builder)
    {
        if (!WindowBackend.IsX11)
            return builder;
        WindowHandler.Mapper.AppendToMapping(nameof(IWindow.Title), (handler, window) =>
        {
            if (window.Title == NotchWindowCorners.NotchTitle && handler.PlatformView is Gtk.Window native)
                Guard(native);
        });
        return builder;
    }

    /// <summary>
    /// Keeps another of Notcho's windows from the keyboard as the notch's is (a side's shelf, which is clicked in but never
    /// typed in): ICCCM's "no input" kind, set again on every map.
    /// </summary>
    public static void KeepFromKeyboard(Gtk.Window native) => Guard(native);

    static void Guard(Gtk.Window native)
    {
        var state = StateOf(native);
        if (state.Guarded)
            return;
        state.Guarded = true;
        Watch(native, state);
        native.OnMap += (_, _) => Apply(native, state);
        if (native.GetMapped())
            Apply(native, state);
    }

    /// <summary>Allows the window holding <paramref name="view"/> to take the keyboard, or stops it once no other view in it is.</summary>
    public static void Allow(View view, bool allow, Action? lost)
    {
        if (!WindowBackend.IsX11)
            return;
        if (!allow)
        {
            if (TypingViews.Remove(view, out var entry))
                End(entry.Window);
            return;
        }

        if (view.Window?.Handler?.PlatformView is not Gtk.Window native)
            return;
        var moved = TypingViews.Remove(view, out var old) && old.Window != native;
        TypingViews[view] = (native, lost);
        Begin(native);
        // Moved to another window: the one before keeps the keyboard only for views still in it.
        if (moved)
            End(old.Window);
    }

    /// <summary>Asks for the keyboard for the box's window (see the remarks for when it's refused), and focuses the box.</summary>
    public static void Take(View textBox)
    {
        if (WindowBackend.IsX11 && textBox.Window?.Handler?.PlatformView is Gtk.Window { } native && !native.GetIsActive())
            native.Present();
        textBox.Focus();
    }

    static void Begin(Gtk.Window native)
    {
        var state = StateOf(native);
        Watch(native, state);
        if (state.Typing)
            return;
        state.Typing = true;
        if (X11.Handles(native) is { } h)
        {
            var active = ActiveWindow(h.Display);
            state.Previous = active == h.Window ? 0 : active;
        }
        Apply(native, state);
    }

    /// <summary>
    /// The notch goes back to never taking the keyboard once no view in it is allowed typing, and the keyboard goes back to
    /// the window that had it, unless the person has already gone elsewhere (the notch hasn't got it any more).
    /// </summary>
    static void End(Gtk.Window native)
    {
        var stillTyping = TypingViews.Values.Any(v => v.Window == native);
        var state = StateOf(native);
        if (stillTyping || !state.Typing)
            return;
        state.Typing = false;
        Apply(native, state);
        if (native.GetIsActive() && state.Previous != 0)
            Activate(native, state.Previous);
    }

    /// <summary>
    /// Follows the window losing the keyboard: each view in it is told, as a text box isn't always, and the window the
    /// person went to is the one to give it back to next time.
    /// </summary>
    static void Watch(Gtk.Window native, WindowState state)
    {
        if (state.Watched)
            return;
        state.Watched = true;
        native.OnNotify += (_, args) =>
        {
            if (args.Pspec.GetName() == "is-active" && !native.GetIsActive())
                Lost(native, state);
        };
    }

    static void Lost(Gtk.Window native, WindowState state)
    {
        var lost = TypingViews.Values.Where(v => v.Window == native && v.Lost != null).Select(v => v.Lost!).ToList();
        lost.ForEach(l => l());
        GLib.Functions.TimeoutAdd(IdlePriority, ActiveSettlesMs, () =>
        {
            if (X11.Handles(native) is { } h)
            {
                var active = ActiveWindow(h.Display);
                if (active != 0 && active != h.Window)
                    state.Previous = active;
            }
            return false;
        });
    }

    /// <summary>
    /// The notch's window takes the keyboard (the input hint and <c>WM_TAKE_FOCUS</c>) only while typing is allowed in it;
    /// every other window is left as GTK made it.
    /// </summary>
    static void Apply(Gtk.Window native, WindowState state)
    {
        if (!state.Guarded || X11.Handles(native) is not { } h)
            return;
        var accept = state.Typing;
        SetInputHint(h.Display, h.Window, accept);
        SetTakeFocus(h.Display, h.Window, accept);
        XFlush(h.Display);
    }

    /// <summary>The input hint in the window's WM_HINTS, the rest of them as GTK set them: flags at 0, input at 8 (Xutil.h, LP64).</summary>
    static void SetInputHint(IntPtr display, ulong window, bool accept)
    {
        var hints = XGetWMHints(display, window);
        if (hints == IntPtr.Zero)
            hints = XAllocWMHints();
        if (hints == IntPtr.Zero)
            return;
        Marshal.WriteInt64(hints, 0, Marshal.ReadInt64(hints, 0) | InputHint);
        Marshal.WriteInt32(hints, 8, accept ? 1 : 0);
        XSetWMHints(display, window, hints);
        XFree(hints);
    }

    /// <summary>WM_TAKE_FOCUS in the window's WM_PROTOCOLS or out of it, the other protocols left as GTK set them.</summary>
    static void SetTakeFocus(IntPtr display, ulong window, bool accept)
    {
        var takeFocus = (ulong)XInternAtom(display, "WM_TAKE_FOCUS", false);
        var protocols = new List<ulong>();
        if (XGetWMProtocols(display, window, out var list, out var count) != 0 && list != IntPtr.Zero)
        {
            protocols.AddRange(Enumerable.Range(0, count).Select(i => (ulong)Marshal.ReadInt64(list, i * 8)));
            XFree(list);
        }
        var has = protocols.Contains(takeFocus);
        if (has == accept)
            return;
        var wanted = accept ? protocols.Append(takeFocus).ToArray() : protocols.Where(p => p != takeFocus).ToArray();
        XSetWMProtocols(display, window, wanted, wanted.Length);
    }

    /// <summary>The window with the keyboard, as the window manager says (EWMH's _NET_ACTIVE_WINDOW), or 0.</summary>
    static ulong ActiveWindow(IntPtr display)
    {
        var atom = XInternAtom(display, "_NET_ACTIVE_WINDOW", false);
        var read = XGetWindowProperty(display, XDefaultRootWindow(display), atom, 0, 1, false, (IntPtr)XaWindow, out _, out var format, out var items, out _, out var data);
        if (read != 0 || data == IntPtr.Zero)
            return 0;
        // A 32-bit property comes back as longs, 8 bytes each here.
        var window = format == 32 && items > 0 ? (ulong)Marshal.ReadInt64(data) : 0;
        XFree(data);
        return window;
    }

    /// <summary>Asks the window manager to give <paramref name="window"/> the keyboard, as an app does, with the server's time now.</summary>
    static void Activate(Gtk.Window native, ulong window)
    {
        if (X11.Handles(native) is not { } h || native.GetSurface() is not { } surface)
            return;
        var time = gdk_x11_get_server_time(surface.Handle.DangerousGetHandle());
        var e = new XClientMessageEvent
        {
            Type = ClientMessage,
            SendEvent = 1,
            Display = h.Display,
            Window = window,
            MessageType = XInternAtom(h.Display, "_NET_ACTIVE_WINDOW", false),
            Format = 32,
            L0 = FromApplication,
            L1 = time,
            L2 = (long)h.Window
        };
        XSendEvent(h.Display, XDefaultRootWindow(h.Display), false, SubstructureRedirectMask | SubstructureNotifyMask, ref e);
        XFlush(h.Display);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct XClientMessageEvent
    {
        public int Type;
        public ulong Serial;
        public int SendEvent;
        public IntPtr Display;
        public ulong Window;
        public IntPtr MessageType;
        public int Format;
        public long L0;
        public long L1;
        public long L2;
        public long L3;
        public long L4;
        // XSendEvent copies a whole XEvent (24 longs): without these it reads past the end of the struct.
        public long Pad0, Pad1, Pad2, Pad3, Pad4, Pad5, Pad6, Pad7, Pad8, Pad9, Pad10;
    }

    [LibraryImport(GtkLibrary)]
    private static partial uint gdk_x11_get_server_time(IntPtr surface);

    [LibraryImport(Xlib, StringMarshalling = StringMarshalling.Utf8)]
    private static partial IntPtr XInternAtom(IntPtr display, string name, [MarshalAs(UnmanagedType.Bool)] bool onlyIfExists);

    [LibraryImport(Xlib)]
    private static partial IntPtr XGetWMHints(IntPtr display, ulong window);

    [LibraryImport(Xlib)]
    private static partial IntPtr XAllocWMHints();

    [LibraryImport(Xlib)]
    private static partial int XSetWMHints(IntPtr display, ulong window, IntPtr hints);

    [LibraryImport(Xlib)]
    private static partial int XGetWMProtocols(IntPtr display, ulong window, out IntPtr protocols, out int count);

    [LibraryImport(Xlib)]
    private static partial int XSetWMProtocols(IntPtr display, ulong window, ulong[] protocols, int count);

    [LibraryImport(Xlib)]
    private static partial int XGetWindowProperty(IntPtr display, ulong window, IntPtr property, long offset, long length,
        [MarshalAs(UnmanagedType.Bool)] bool delete, IntPtr type, out IntPtr actualType, out int actualFormat, out ulong items,
        out ulong bytesAfter, out IntPtr data);

    [LibraryImport(Xlib)]
    private static partial ulong XDefaultRootWindow(IntPtr display);

    [LibraryImport(Xlib)]
    private static partial int XSendEvent(IntPtr display, ulong window, [MarshalAs(UnmanagedType.Bool)] bool propagate, long mask, ref XClientMessageEvent e);

    [LibraryImport(Xlib)]
    private static partial int XFree(IntPtr data);

    [LibraryImport(Xlib)]
    private static partial int XFlush(IntPtr display);
}

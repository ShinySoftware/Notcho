using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Notcho.Linux;

/// <summary>
/// Which display server GTK draws this head's windows on. Under Wayland an app can neither place its own window nor
/// keep it above the others (GNOME has no layer shell), so the notch would land wherever the compositor put it, as an
/// ordinary window. A Wayland session that runs XWayland (every GNOME session does) has GTK draw through it instead,
/// where the notch is pinned to the top of its display, kept above other windows and shown on every workspace, and
/// the edge light and desktop widgets can be placed too. Only this process's windows change: the session is still
/// Wayland for everything else (<see cref="X11.IsWaylandSession"/>: the displays' modes, what Notcho starts).
/// </summary>
static class WindowBackend
{
    const string GtkLibrary = "libgtk-4.so.1";

    /// <summary>Set to 1 to keep GTK on Wayland itself, with the notch wherever the compositor puts it.</summary>
    public const string StayOnWaylandVariable = "NOTCHO_WAYLAND";

    [DllImport(GtkLibrary)]
    static extern void gdk_set_allowed_backends(string backends);

    /// <summary>
    /// True when GTK's windows are on X11: in an X11 session, or in a Wayland session through XWayland once
    /// <see cref="PreferXWayland"/> has asked for it.
    /// </summary>
    public static bool IsX11 { get; private set; } = !X11.IsWaylandSession;

    /// <summary>
    /// Asks GTK for its X11 backend in a Wayland session that has XWayland, unless the person picked a backend
    /// themselves (GDK_BACKEND) or asked to stay on Wayland (<see cref="StayOnWaylandVariable"/>). Called first thing
    /// in Main, before GTK opens its display.
    /// </summary>
    public static void PreferXWayland()
    {
        var wanted = X11.IsWaylandSession
            && !String.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"))
            && String.IsNullOrEmpty(Environment.GetEnvironmentVariable("GDK_BACKEND"))
            && Environment.GetEnvironmentVariable(StayOnWaylandVariable) != "1";
        if (!wanted)
            return;

        try
        {
            gdk_set_allowed_backends("x11");
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return;
        }
        IsX11 = true;
        TellNotchPackage();
    }

    /// <summary>
    /// Shiny's notch window decides once, from the environment, whether it is on Wayland, and places itself only on
    /// X11. It is shown the session as X11 while it decides, then the environment is put back, so the programs Notcho
    /// starts still run on Wayland. Only .NET's own view of the environment changes here; GTK reads the real one.
    /// </summary>
    static void TellNotchPackage()
    {
        var type = Type.GetType("Shiny.Maui.Controls.Desktop.QuickEntry.QuickEntryPlatform, Shiny.Maui.Controls.Desktop");
        if (type == null)
            return;

        var waylandDisplay = Environment.GetEnvironmentVariable("WAYLAND_DISPLAY");
        var sessionType = Environment.GetEnvironmentVariable("XDG_SESSION_TYPE");
        try
        {
            Environment.SetEnvironmentVariable("WAYLAND_DISPLAY", null);
            Environment.SetEnvironmentVariable("XDG_SESSION_TYPE", "x11");
            RuntimeHelpers.RunClassConstructor(type.TypeHandle);
        }
        finally
        {
            Environment.SetEnvironmentVariable("WAYLAND_DISPLAY", waylandDisplay);
            Environment.SetEnvironmentVariable("XDG_SESSION_TYPE", sessionType);
        }
    }
}

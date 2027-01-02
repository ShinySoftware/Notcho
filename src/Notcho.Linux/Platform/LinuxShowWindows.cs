using Shiny;
using Notcho.Platform;

namespace Notcho.Linux;

/// <summary>
/// The windows of Notcho's own slide show, the audience view's invite and the teleprompter screen: GTK windows put full
/// screen on a monitor of their choosing (<c>gtk_window_fullscreen_on_monitor</c>, which X11 and Wayland both honour),
/// or ordinary windows to share in a call.
/// </summary>
/// <remarks>
/// Displays go by their connector (<c>HDMI-1</c>), as the decorations and the rest of the Linux head name them. A window
/// can't be placed under Wayland, so <see cref="Windowed"/> sizes it and leaves where it goes to the desktop. Keys come
/// from a key controller on each window, sent on to whichever of the show, the invite or the teleprompter it belongs to.
/// </remarks>
[Singleton]
sealed class LinuxShowWindows : IShowWindows
{
    /// <summary>Which of the three each configured window is, by its GTK window.</summary>
    readonly Dictionary<Gtk.Window, ShowWindowRole> roles = [];
    Func<string, bool>? showKey;
    Func<string, bool>? inviteKey;
    Func<string, bool>? prompterKey;
    /// <summary>Kept: GDK reports changes to the monitor list only while something holds it.</summary>
    Gio.ListModel? monitors;

    public event EventHandler? DisplaysChanged
    {
        add
        {
            this.displaysChanged += value;
            if (this.monitors == null && Gdk.Display.GetDefault() is { } display)
            {
                this.monitors = display.GetMonitors();
                this.monitors.OnItemsChanged += (_, _) => this.displaysChanged?.Invoke(this, EventArgs.Empty);
            }
        }
        remove => this.displaysChanged -= value;
    }

    EventHandler? displaysChanged;

    public IReadOnlyList<ShowDisplay> Displays
    {
        get
        {
            if (Gdk.Display.GetDefault() is not { } display)
                return [];
            var all = Monitors(display);
            var primary = X11.PrimaryMonitor(display);
            return all
                .OrderByDescending(m => primary != IntPtr.Zero && m.Handle.DangerousGetHandle() == primary)
                .Select(Describe)
                .ToList();
        }
    }

    public void Configure(Window window, ShowWindowRole role)
    {
        if (window.Handler?.PlatformView is not Gtk.Window native)
            return;
        if (!this.roles.ContainsKey(native))
        {
            var keys = Gtk.EventControllerKey.New();
            // Before the window's children: a scroller inside takes the arrows, Home and End for itself otherwise.
            keys.SetPropagationPhase(Gtk.PropagationPhase.Capture);
            keys.OnKeyPressed += (_, args) => this.OnKey(native, args.Keyval, args.State);
            native.AddController(keys);
            native.OnCloseRequest += (_, _) =>
            {
                this.roles.Remove(native);
                return false;
            };
        }
        this.roles[native] = role;
    }

    public void FullScreen(Window window, string displayId)
    {
        if (window.Handler?.PlatformView is not Gtk.Window native || Gdk.Display.GetDefault() is not { } display)
            return;
        var monitor = Monitor(display, displayId);
        native.SetDecorated(false);
        native.SetVisible(true);
        if (monitor != null)
            native.FullscreenOnMonitor(monitor);
        else
            native.Fullscreen();
        native.Present();
    }

    public void Windowed(Window window, string? displayId, Size size)
    {
        if (window.Handler?.PlatformView is not Gtk.Window native)
            return;
        native.Unfullscreen();
        native.SetDecorated(true);
        native.SetDefaultSize((int)size.Width, (int)size.Height);
        native.SetVisible(true);
        native.Present();
    }

    public void Present(Window window)
    {
        if (window.Handler?.PlatformView is not Gtk.Window native)
            return;
        native.SetVisible(true);
        native.Present();
    }

    public IDisposable BeginShow(Func<string, bool> key)
    {
        this.showKey = key;
        var awake = this.StayAwake("Slide show");
        return new Session(() =>
        {
            this.showKey = null;
            awake();
            this.Forget(ShowWindowRole.Audience, ShowWindowRole.Presenter);
        });
    }

    public IDisposable BeginInvite(Func<string, bool> key)
    {
        this.inviteKey = key;
        return new Session(() =>
        {
            this.inviteKey = null;
            this.Forget(ShowWindowRole.Invite);
        });
    }

    public IDisposable BeginPrompter(Func<string, bool> key)
    {
        this.prompterKey = key;
        var awake = this.StayAwake("Teleprompter");
        return new Session(() =>
        {
            this.prompterKey = null;
            awake();
            this.Forget(ShowWindowRole.Prompter);
        });
    }

    /// <summary>
    /// A key in one of the windows: the teleprompter gets it with its modifiers, named as <see cref="IPlatformUi.TrackKeys"/>
    /// names them; the show and the invite get it bare, and never with Ctrl or Super held, which stay the desktop's.
    /// </summary>
    bool OnKey(Gtk.Window window, uint keyval, Gdk.ModifierType state)
    {
        if (!this.roles.TryGetValue(window, out var role) || KeyName(keyval) is not { } name)
            return false;
        if (role == ShowWindowRole.Prompter)
            return this.prompterKey is { } prompter && prompter(Modified(name, state));
        if ((state & (Gdk.ModifierType.ControlMask | Gdk.ModifierType.SuperMask)) != 0)
            return false;
        var handler = role == ShowWindowRole.Invite ? this.inviteKey : this.showKey;
        if (handler == null)
            return false;
        handler(name);
        return true;
    }

    /// <summary>Ctrl is Linux's primary modifier, so it's named "Primary+", as the notch's keys name it.</summary>
    internal static string Modified(string name, Gdk.ModifierType state)
        => ((state & Gdk.ModifierType.AltMask) != 0 ? "Alt+" : "")
            + ((state & Gdk.ModifierType.ControlMask) != 0 ? "Primary+" : "")
            + ((state & Gdk.ModifierType.ShiftMask) != 0 ? "Shift+" : "")
            + name;

    internal static string? KeyName(uint keyval) => keyval switch
    {
        0xff51 => "Left",
        0xff52 => "Up",
        0xff53 => "Right",
        0xff54 => "Down",
        0x20 => "Space",
        0xff0d or 0xff8d => "Return",
        0xff1b => "Escape",
        0xff08 => "Backspace",
        0xff55 => "PageUp",
        0xff56 => "PageDown",
        0xff50 => "Home",
        0xff57 => "End",
        _ => Typed(keyval)
    };

    static string? Typed(uint keyval)
    {
        var code = Gdk.Functions.KeyvalToUnicode(keyval);
        return code is > 0x20 and < 0x110000 && code is not (>= 0xd800 and <= 0xdfff)
            ? Char.ConvertFromUtf32((int)code).ToLowerInvariant()
            : null;
    }

    /// <summary>Keeps the display from blanking for as long as a show or the teleprompter runs; the action ends it.</summary>
    Action StayAwake(string reason)
    {
        var window = this.roles.Keys.FirstOrDefault();
        var application = window?.GetApplication();
        if (window == null || application == null)
            return () => { };
        var cookie = application.Inhibit(window, Gtk.ApplicationInhibitFlags.Idle, reason);
        return () =>
        {
            if (cookie != 0)
                application.Uninhibit(cookie);
        };
    }

    void Forget(params ShowWindowRole[] which)
    {
        foreach (var window in this.roles.Where(r => which.Contains(r.Value)).Select(r => r.Key).ToList())
            this.roles.Remove(window);
    }

    static List<Gdk.Monitor> Monitors(Gdk.Display display)
    {
        var list = display.GetMonitors();
        return Enumerable.Range(0, (int)list.GetNItems())
            .Select(i => list.GetObject((uint)i))
            .OfType<Gdk.Monitor>()
            .ToList();
    }

    static Gdk.Monitor? Monitor(Gdk.Display display, string id)
        => Monitors(display).FirstOrDefault(m => (m.GetConnector() ?? "") == id);

    static ShowDisplay Describe(Gdk.Monitor monitor)
    {
        monitor.GetGeometry(out var area);
        var id = monitor.GetConnector() ?? "";
        var name = monitor.GetDescription() is { Length: > 0 } description ? description
            : monitor.GetModel() is { Length: > 0 } model ? model
            : id;
        return new ShowDisplay(id, name, IsPanel(id), new Rect(area.X, area.Y, area.Width, area.Height));
    }

    /// <summary>A laptop's own panel, by its connector's type.</summary>
    static bool IsPanel(string connector)
        => connector.StartsWith("eDP", StringComparison.OrdinalIgnoreCase)
           || connector.StartsWith("LVDS", StringComparison.OrdinalIgnoreCase)
           || connector.StartsWith("DSI", StringComparison.OrdinalIgnoreCase);

    sealed class Session(Action end) : IDisposable
    {
        bool ended;

        public void Dispose()
        {
            if (this.ended)
                return;
            this.ended = true;
            end();
        }
    }
}

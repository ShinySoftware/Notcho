using System.Globalization;
using System.Runtime.InteropServices;
using Notcho.Platform;

namespace Notcho.Linux;

/// <summary>
/// The Assistant's highlight on X11: a border round the window it's working in (or the display), and a pill over its top
/// saying what it's doing with Stop (and Now while it waits). Two undecorated GTK windows kept above everything, on every
/// workspace and out of the taskbar and pager, never given the focus: the border's input region empty, so every click
/// goes through it to the app, the pill's buttons taking clicks but never the keyboard. Drawn as the Mac's is (thin and
/// dimmed while only looking, amber while waiting, grey while paused), with GTK's own CSS over a transparent window.
/// </summary>
/// <remarks>
/// Registered only off Wayland (see MauiProgram), as the edge light is: Wayland lets no app keep a window over the others
/// or place its own. A window manager without a compositor draws the border's window black where it should be clear,
/// as it does the edge light's. Unlike the Mac's and Windows', the highlight is seen in the Screen's own pictures, as the
/// portal's screenshot can't leave a window out.
/// </remarks>
sealed class LinuxAgentHighlight : IAgentHighlight
{
    /// <summary>Room round the target for the line, in the desktop's points.</summary>
    const int Margin = 6;
    const int PillHeight = 30;
    const int WindowCorner = 10;
    const int IdlePriority = 200;

    Gtk.Window? border;
    Gtk.Box? frame;
    Gtk.Window? pill;
    Gtk.Label? caption;
    Gtk.Button? stop;
    Gtk.Button? go;
    Gtk.CssProvider? css;
    (int X, int Y) borderAt;
    (int X, int Y) pillAt;

    public event EventHandler? StopPressed;
    public event EventHandler? GoPressed;

    public void Show(HighlightTarget target, HighlightState state, Color colour, string caption, string stop, string? go = null) => Post(() =>
    {
        var display = Gdk.Display.GetDefault();
        if (display == null)
            return;
        this.css ??= AddCss(display);
        this.css.LoadFromString(Css(target, state, colour));

        var box = target.Frame;
        this.borderAt = ((int)Math.Round(box.X) - Margin, (int)Math.Round(box.Y) - Margin);
        this.border ??= this.MakeBorder();
        this.frame!.SetSizeRequest(Math.Max(1, (int)Math.Round(box.Width) + Margin * 2), Math.Max(1, (int)Math.Round(box.Height) + Margin * 2));
        if (!this.border.GetVisible())
            this.border.SetVisible(true);
        X11.Move(this.border, new Point(this.borderAt.X, this.borderAt.Y));

        this.pill ??= this.MakePill();
        this.caption!.SetText(caption);
        this.stop!.SetLabel(stop);
        this.go!.SetLabel(go ?? "");
        this.go.SetVisible(go != null);
        if (!this.pill.GetVisible())
            this.pill.SetVisible(true);
        this.PlacePill(box);
    });

    public void Hide() => Post(() =>
    {
        this.border?.SetVisible(false);
        this.pill?.SetVisible(false);
    });

    /// <summary>
    /// The pill over the target's top, centred: inside the window's top edge when there's no room above it (a window
    /// against the top of the display), as the Mac's is. Placed once GTK has measured it for its words.
    /// </summary>
    void PlacePill(CaptureRect box)
    {
        if (this.pill is not { } pill)
            return;
        var natural = 0;
        if (pill.GetChild() is { } row)
            row.Measure(Gtk.Orientation.Horizontal, -1, out _, out natural, out _, out _);
        var width = Math.Max(natural, 120);
        var above = (int)Math.Round(box.Y) - 8 - PillHeight;
        var y = above >= 0 ? above : (int)Math.Round(box.Y) + 8;
        this.pillAt = ((int)Math.Round(box.X + box.Width / 2) - width / 2, y);
        X11.Move(pill, new Point(this.pillAt.X, this.pillAt.Y));
    }

    Gtk.Window MakeBorder()
    {
        this.frame = Gtk.Box.New(Gtk.Orientation.Vertical, 0);
        this.frame.AddCssClass("notcho-agent-line");
        this.frame.SetCanTarget(false);
        var window = Window("Notcho Assistant", "notcho-agent-border");
        window.SetCanTarget(false);
        window.SetChild(this.frame);
        window.Realize();
        X11.NoFocusOnMap(window);
        ClickThrough(window);
        window.OnMap += (_, _) =>
        {
            ClickThrough(window);
            X11.KeepAbove(window);
            X11.Move(window, new Point(this.borderAt.X, this.borderAt.Y));
        };
        return window;
    }

    Gtk.Window MakePill()
    {
        this.caption = Gtk.Label.New("");
        this.caption.AddCssClass("notcho-agent-caption");
        this.caption.SetEllipsize(Pango.EllipsizeMode.End);
        this.caption.SetMaxWidthChars(48);
        this.stop = Button("notcho-agent-stop", () => this.StopPressed?.Invoke(this, EventArgs.Empty));
        this.go = Button("notcho-agent-go", () => this.GoPressed?.Invoke(this, EventArgs.Empty));

        var row = Gtk.Box.New(Gtk.Orientation.Horizontal, 8);
        row.AddCssClass("notcho-agent-pill");
        row.SetSizeRequest(-1, PillHeight);
        row.Append(this.caption);
        row.Append(this.stop);
        row.Append(this.go);

        var window = Window("Notcho Assistant", "notcho-agent-pill-window");
        window.SetChild(row);
        window.Realize();
        X11.NoFocusOnMap(window);
        window.OnMap += (_, _) =>
        {
            X11.KeepAbove(window);
            X11.Move(window, new Point(this.pillAt.X, this.pillAt.Y));
        };
        return window;
    }

    static Gtk.Window Window(string title, string cssClass)
    {
        var window = Gtk.Window.New();
        window.SetTitle(title);
        window.SetDecorated(false);
        window.SetResizable(false);
        window.SetFocusable(false);
        window.AddCssClass(cssClass);
        return window;
    }

    /// <summary>A button that's pressed with the pointer only: it never takes the keyboard from the app being worked in.</summary>
    static Gtk.Button Button(string cssClass, Action pressed)
    {
        var button = Gtk.Button.New();
        button.AddCssClass(cssClass);
        button.SetFocusOnClick(false);
        button.SetCanFocus(false);
        button.OnClicked += (_, _) => pressed();
        return button;
    }

    /// <summary>The look for the state: the line's width, opacity and colour, the pill in the same colour.</summary>
    internal static string Css(HighlightTarget target, HighlightState state, Color colour)
    {
        var (width, opacity) = state switch
        {
            HighlightState.Looking => (2, 0.7),
            HighlightState.Acting => (3, 1.0),
            _ => (3, 0.9)
        };
        var (red, green, blue) = state switch
        {
            HighlightState.Waiting => (1.0, 0.72, 0.1),
            HighlightState.Paused => (0.6, 0.6, 0.62),
            _ => ((double)colour.Red, (double)colour.Green, (double)colour.Blue)
        };
        var tint = Rgba(red, green, blue, 1);
        var inset = Margin - width / 2;
        var corner = target.IsWindow ? WindowCorner : 0;
        return string.Join('\n',
            "window.notcho-agent-border, window.notcho-agent-border > *, window.notcho-agent-pill-window { background: transparent; box-shadow: none; }",
            $".notcho-agent-line {{ margin: {inset}px; border: {width}px solid {tint}; border-radius: {corner}px; opacity: {Number(opacity)}; box-shadow: 0 0 {width * 3}px {tint}; }}",
            $".notcho-agent-pill {{ background: {Rgba(0.12, 0.12, 0.13, 0.92)}; border: 1px solid {Rgba(1, 1, 1, 0.14)}; border-radius: {PillHeight / 2}px; padding: 0 6px 0 14px; }}",
            ".notcho-agent-caption { color: white; font-weight: 600; }",
            $".notcho-agent-stop, .notcho-agent-go {{ min-height: 22px; padding: 0 10px; border-radius: 11px; color: white; background: {Rgba(1, 1, 1, 0.16)}; }}",
            $".notcho-agent-go {{ background: {tint}; color: black; }}");
    }

    static string Rgba(double red, double green, double blue, double alpha) =>
        $"rgba({(int)Math.Round(red * 255)}, {(int)Math.Round(green * 255)}, {(int)Math.Round(blue * 255)}, {Number(alpha)})";

    static string Number(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    static Gtk.CssProvider AddCss(Gdk.Display display)
    {
        var provider = Gtk.CssProvider.New();
        Gtk.StyleContext.AddProviderForDisplay(display, provider, 800);
        return provider;
    }

    /// <summary>On GTK's main thread, which is the only one GTK can be used from.</summary>
    static void Post(Action action) => GLib.Functions.IdleAdd(IdlePriority, () =>
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            // Thrown in a GLib callback it would take the app down: the highlight just doesn't change.
            System.Diagnostics.Debug.WriteLine($"Assistant highlight: {ex}");
        }
        return false;
    });

    /// <summary>An empty input region: the pointer goes to whatever is underneath, as the edge light's does.</summary>
    static void ClickThrough(Gtk.Window window)
    {
        var surface = window.GetSurface()?.Handle.DangerousGetHandle() ?? IntPtr.Zero;
        if (surface == IntPtr.Zero)
            return;
        var region = Native.cairo_region_create();
        if (region == IntPtr.Zero)
            return;
        Native.gdk_surface_set_input_region(surface, region);
        Native.cairo_region_destroy(region);
    }

    static class Native
    {
        [DllImport("libgtk-4.so.1")]
        public static extern void gdk_surface_set_input_region(IntPtr surface, IntPtr region);

        [DllImport("libcairo.so.2")]
        public static extern IntPtr cairo_region_create();

        [DllImport("libcairo.so.2")]
        public static extern void cairo_region_destroy(IntPtr region);
    }
}

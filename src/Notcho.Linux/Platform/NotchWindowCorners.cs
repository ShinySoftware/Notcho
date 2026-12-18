using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;
using Notcho.Views;

namespace Notcho.Linux;

/// <summary>
/// Keeps the notch's bottom corners round while it opens and closes. GTK can't animate a window's frame, so the notch
/// window is resized step by step over content already at its full size, and the window's straight edges cut that off
/// square until the last step. The window's content is cut to the closed notch's corners instead: the same as it has
/// when closed, and inside the open panel's larger ones, so nothing changes at rest.
/// </summary>
static class NotchWindowCorners
{
    /// <summary>The title Shiny's notch service gives its window, which is all that tells it from Notcho's others.</summary>
    public const string NotchTitle = "Notch";

    /// <summary>The notch's window, once it's open: found by its title, as nothing else marks it.</summary>
    public static Gtk.Window? Find()
    {
        var toplevels = Gtk.Window.GetToplevels();
        return Enumerable.Range(0, (int)toplevels.GetNItems())
            .Select(i => toplevels.GetObject((uint)i))
            .OfType<Gtk.Window>()
            .FirstOrDefault(w => w.GetTitle() == NotchTitle);
    }

    const string CssClass = "notcho-notch-corners";

    static Gtk.CssProvider? styles;

    public static MauiAppBuilder Register(MauiAppBuilder builder)
    {
        WindowHandler.Mapper.AppendToMapping(nameof(IWindow.Title), (handler, window) =>
        {
            if (window.Title == NotchTitle && handler.PlatformView is Gtk.Window native)
                Round(native);
        });
        return builder;
    }

    static void Round(Gtk.Window native)
    {
        if (native.GetChild() is not { } root)
            return;

        if (styles == null)
        {
            styles = Gtk.CssProvider.New();
            styles.LoadFromString(FormattableString.Invariant($".{CssClass} {{ border-radius: 0 0 {PeekView.CornerRadius}px {PeekView.CornerRadius}px; }}"));
            Gtk.StyleContext.AddProviderForDisplay(native.GetDisplay(), styles, Gtk.Constants.STYLE_PROVIDER_PRIORITY_APPLICATION);
        }
        root.AddCssClass(CssClass);
        root.SetOverflow(Gtk.Overflow.Hidden);
    }
}

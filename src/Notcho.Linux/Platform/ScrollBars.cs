using Microsoft.Maui.Platforms.Linux.Gtk4.Handlers;

namespace Notcho.Linux;

/// <summary>
/// Scroll bars hidden without turning scrolling off. GTK's "never" policy, which the platform gives
/// <see cref="ScrollBarVisibility.Never"/>, doesn't just hide the bar: it stops the scroller scrolling that way at all,
/// so Settings' sidebar and every other list that hides its bar couldn't be scrolled. GTK's "external" policy hides
/// the bar and still scrolls with the wheel, the touchpad and the keyboard, which is what Never means on macOS and
/// Windows.
/// </summary>
static class ScrollBars
{
    public static MauiAppBuilder Register(MauiAppBuilder builder)
    {
        ScrollViewHandler.Mapper.AppendToMapping(nameof(IScrollView.VerticalScrollBarVisibility), (handler, view) => Apply(handler, view));
        ScrollViewHandler.Mapper.AppendToMapping(nameof(IScrollView.HorizontalScrollBarVisibility), (handler, view) => Apply(handler, view));
        ScrollViewHandler.Mapper.AppendToMapping(nameof(IScrollView.Orientation), (handler, view) => Apply(handler, view));
        return builder;
    }

    /// <summary>
    /// Sets the policy of each direction the view scrolls in that hides its bar to external. A direction it doesn't
    /// scroll in keeps never, so a vertical list's content still has to fit across.
    /// </summary>
    static void Apply(IElementHandler handler, IScrollView view)
    {
        if (handler.PlatformView is not Gtk.ScrolledWindow scroller)
            return;

        var across = view.Orientation is ScrollOrientation.Horizontal or ScrollOrientation.Both;
        var down = view.Orientation is ScrollOrientation.Vertical or ScrollOrientation.Both;
        scroller.GetPolicy(out var horizontal, out var vertical);
        scroller.SetPolicy(
            across && view.HorizontalScrollBarVisibility == ScrollBarVisibility.Never ? Gtk.PolicyType.External : horizontal,
            down && view.VerticalScrollBarVisibility == ScrollBarVisibility.Never ? Gtk.PolicyType.External : vertical);
    }
}

using AppKit;
using Microsoft.Maui.Platforms.MacOS.Handlers;

namespace Notcho.MacOS;

/// <summary>
/// Scroll bars hidden when a scroll view says <see cref="ScrollBarVisibility.Never"/>. The AppKit head maps the
/// scroll bar visibilities before the orientation, and its orientation mapping gives the scroll view a scroller in
/// every direction it scrolls, so Never was always undone. With overlay scrollers that only showed while scrolling,
/// but with scroll bars always shown (a Mac with a mouse) every horizontal chip strip that overflows, such as the
/// Code inbox's filters, had a scroller drawn over its chips, and vertical lists that hide theirs (Settings' sidebar,
/// the teleprompter) had one too. Applied again after each of the three, so the last word is always the view's own.
/// </summary>
static class MacScrollBars
{
    public static MauiAppBuilder Register(MauiAppBuilder builder)
    {
        ScrollViewHandler.Mapper.AppendToMapping(nameof(IScrollView.VerticalScrollBarVisibility), (handler, view) => Apply(handler, view));
        ScrollViewHandler.Mapper.AppendToMapping(nameof(IScrollView.HorizontalScrollBarVisibility), (handler, view) => Apply(handler, view));
        ScrollViewHandler.Mapper.AppendToMapping(nameof(IScrollView.Orientation), (handler, view) => Apply(handler, view));
        return builder;
    }

    /// <summary>
    /// Gives the scroll view a scroller only in a direction it scrolls in and doesn't hide the bar. Without a scroller
    /// it still scrolls with the wheel, the trackpad and the keyboard, which is what Never means.
    /// </summary>
    static void Apply(IElementHandler handler, IScrollView view)
    {
        if (handler.PlatformView is not NSScrollView scroller)
            return;

        var across = view.Orientation is ScrollOrientation.Horizontal or ScrollOrientation.Both;
        var down = view.Orientation is ScrollOrientation.Vertical or ScrollOrientation.Both;
        scroller.HasHorizontalScroller = across && view.HorizontalScrollBarVisibility != ScrollBarVisibility.Never;
        scroller.HasVerticalScroller = down && view.VerticalScrollBarVisibility != ScrollBarVisibility.Never;
    }
}

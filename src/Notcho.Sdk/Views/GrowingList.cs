using System.Runtime.CompilerServices;

namespace Notcho.Views;

/// <summary>
/// What a tab can show more of when the panel is dragged taller: a list that scrolls (News, Tasks, Stocks),
/// or more rows or items than it shows at its own size (Processes, Calendar, Clipboard). Dragging the panel's
/// handle on such a tab grows it, up to everything there is to show; a tab without one keeps its natural
/// height and has no handle, since more room would only be empty space.
/// </summary>
/// <remarks>
/// A tab has one, registered against its root view: the one the panel shows. A tab built again starts at its
/// own size, and the panel grows the new one to the height it keeps.
/// </remarks>
public sealed class GrowingList
{
    static readonly ConditionalWeakTable<View, GrowingList> lists = new();

    readonly Func<double> maxExtra;
    readonly Func<double, double> grow;

    GrowingList(Func<double> maxExtra, Func<double, double> grow)
    {
        this.maxExtra = maxExtra;
        this.grow = grow;
    }

    /// <summary>A scrolling list of <paramref name="content"/>, <paramref name="height"/> tall until grown, belonging to <paramref name="tab"/>.</summary>
    public static ScrollView Attach(View tab, View content, double height)
    {
        // Clear of a scroll bar that's always shown, so nothing at the end of a row is hidden under it.
        if (Ui.Platform?.ScrollBarRoom is > 0 and var room)
            content.Margin = new Thickness(content.Margin.Left, content.Margin.Top, content.Margin.Right + room, content.Margin.Bottom);
        var scroll = new ScrollView { Content = content, HeightRequest = height };
        double Hidden()
        {
            var width = scroll.Width > 0 ? scroll.Width : Ui.ContentWidth;
            var full = content.Measure(width, Double.PositiveInfinity).Height;
            return Math.Ceiling(full - height);
        }
        Attach(tab, Hidden, extra =>
        {
            scroll.HeightRequest = height + extra;
            return extra;
        });
        return scroll;
    }

    /// <summary>
    /// Something of <paramref name="tab"/>'s that grows by showing more: <paramref name="maxExtra"/> says how much
    /// taller it can usefully get, and <paramref name="grow"/> makes it up to that much taller than its own size
    /// and says how much taller it got, which can be less when it grows a whole row at a time.
    /// </summary>
    public static void Attach(View tab, Func<double> maxExtra, Func<double, double> grow)
        => lists.AddOrUpdate(tab, new GrowingList(maxExtra, grow));

    /// <summary>The growing list of a tab, if it has one.</summary>
    public static GrowingList? Of(View? tab) => tab != null && lists.TryGetValue(tab, out var list) ? list : null;

    /// <summary>How much taller than its own size it is now.</summary>
    public double Extra { get; private set; }

    /// <summary>The most it can usefully grow: the height of what doesn't show at its own size.</summary>
    public double MaxExtra => Math.Max(0, this.maxExtra());

    /// <summary>Makes it this much taller than its own size, never more than what it has to show needs.</summary>
    public void Grow(double extra) => this.Extra = this.grow(Math.Clamp(extra, 0, this.MaxExtra));
}

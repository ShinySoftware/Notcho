using System.Runtime.CompilerServices;

namespace Notcho.Views;

/// <summary>
/// What a tab fits to the panel's height, which is the same on every tab: a list that scrolls (News, Tasks, Stocks), or more
/// rows or items than it shows at its own size (Processes, Calendar, Clipboard). It grows into the room there is, up to
/// everything there is to show, and a list that scrolls gets shorter where there's less. A tab without one keeps its
/// natural height, and one still too tall scrolls whole: a list in it then opens to its full length, so there's never a
/// scroller within a scroller.
/// </summary>
/// <remarks>
/// A tab has one, registered against its root view: the one the panel shows. A tab built again starts at its
/// own size, and the panel fits the new one.
/// </remarks>
public sealed class GrowingList
{
    static readonly ConditionalWeakTable<View, GrowingList> lists = new();

    /// <summary>As short as a list that scrolls gets: a few rows of it.</summary>
    const double ShortestList = 120;

    readonly Func<double> maxExtra;
    /// <summary>The most it can be shorter than its own size: 0 or less.</summary>
    readonly double leastExtra;
    /// <summary>It scrolls by itself, so where the tab has to scroll it shows everything instead.</summary>
    readonly bool scrolls;
    readonly Func<double, double> grow;

    GrowingList(Func<double> maxExtra, Func<double, double> grow, double leastExtra, bool scrolls)
    {
        this.scrolls = scrolls;
        this.leastExtra = leastExtra;
        this.maxExtra = maxExtra;
        this.grow = grow;
    }

    /// <summary>A scrolling list of <paramref name="content"/>, <paramref name="height"/> tall until it's fitted, belonging to <paramref name="tab"/>.</summary>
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
        lists.AddOrUpdate(tab, new GrowingList(Hidden, extra =>
        {
            scroll.HeightRequest = height + extra;
            return extra;
        }, Math.Min(0, ShortestList - height), scrolls: true));
        return scroll;
    }

    /// <summary>
    /// Something of <paramref name="tab"/>'s that grows by showing more: <paramref name="maxExtra"/> says how much
    /// taller it can usefully get, and <paramref name="grow"/> makes it up to that much taller than its own size
    /// and says how much taller it got, which can be less when it grows a whole row at a time.
    /// </summary>
    /// <param name="scrolls">What it doesn't show is scrolled to, down: in a panel too short for the tab it shows everything, and the panel scrolls.</param>
    /// <param name="least">The most it can be made shorter than its own size, 0 or less: for something drawn smaller in a short panel.</param>
    public static void Attach(View tab, Func<double> maxExtra, Func<double, double> grow, bool scrolls = false, double least = 0)
        => lists.AddOrUpdate(tab, new GrowingList(maxExtra, grow, least, scrolls));

    /// <summary>Gives <paramref name="to"/> the growing list of <paramref name="from"/>: a tab shown inside another view (a part under its host's switch).</summary>
    public static void Carry(View from, View to)
    {
        if (lists.TryGetValue(from, out var list))
            lists.AddOrUpdate(to, list);
    }

    /// <summary>The growing list of a tab, if it has one.</summary>
    public static GrowingList? Of(View? tab) => tab != null && lists.TryGetValue(tab, out var list) ? list : null;

    /// <summary>How much taller than its own size it is now, or shorter when it's less than 0.</summary>
    public double Extra { get; private set; }

    /// <summary>The most it can usefully grow: the height of what doesn't show at its own size.</summary>
    public double MaxExtra => Math.Max(0, this.maxExtra());

    /// <summary>
    /// Makes it this much taller than its own size, never more than what it has to show needs; or shorter, a list that
    /// scrolls. Where even its shortest is too tall for the panel, which then scrolls the tab, such a list shows everything.
    /// </summary>
    public void Grow(double extra)
        => this.Extra = this.grow(this.scrolls && extra < this.leastExtra ? this.MaxExtra : Math.Clamp(extra, this.leastExtra, this.MaxExtra));
}

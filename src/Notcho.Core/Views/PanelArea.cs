using Microsoft.Maui.Layouts;

namespace Notcho.Views;

/// <summary>
/// The open panel's middle: the list of tabs down the side and, beside it, the open tab with the controls under it, or what
/// a search found in their place. It's as tall as the tab, but never shorter than the list asks to be, so going from tab to
/// tab the panel mostly stays the size it is. A longer list scrolls rather than making the panel taller.
/// </summary>
/// <remarks>
/// A layout of its own because a Grid's row would take the whole length of the list, scrolling or not, for its height. The
/// sums are <see cref="Arrangement"/>, tested.
/// </remarks>
sealed class PanelArea : Layout
{
    public const double SideWidth = 168;
    public const double Gap = 14;
    public const double Spacing = 10;

    View? side;
    View? found;
    View? tab;
    View? controls;
    double sideHeight;
    bool showsSide = true;
    bool searching;
    bool fillsTab;

    public View? Side { get => this.side; set => this.Swap(ref this.side, value); }

    /// <summary>What the search found.</summary>
    public View? Found { get => this.found; set => this.Swap(ref this.found, value); }

    public View? Tab { get => this.tab; set => this.Swap(ref this.tab, value); }

    public View? Controls { get => this.controls; set => this.Swap(ref this.controls, value); }

    /// <summary>How tall the list asks to be; the tab can make it taller.</summary>
    public double SideHeight
    {
        get => this.sideHeight;
        set
        {
            this.sideHeight = value;
            this.InvalidateMeasure();
        }
    }

    /// <summary>The list is beside the tab. Not for one with the panel to itself (the Teleprompter), until it's asked for.</summary>
    public bool ShowsSide
    {
        get => this.showsSide;
        set
        {
            this.showsSide = value;
            this.ShowParts();
        }
    }

    /// <summary>What the search found shows, in place of the tab and the controls.</summary>
    public bool Searching
    {
        get => this.searching;
        set
        {
            this.searching = value;
            this.ShowParts();
        }
    }

    /// <summary>The tab takes all the height there is, rather than its own (the Teleprompter's, at a height it was dragged to).</summary>
    public bool FillsTab
    {
        get => this.fillsTab;
        set
        {
            this.fillsTab = value;
            this.InvalidateMeasure();
        }
    }

    void Swap(ref View? part, View? now)
    {
        if (ReferenceEquals(part, now))
            return;
        if (part != null)
            this.Children.Remove(part);
        part = now;
        if (now != null)
            this.Children.Add(now);
        this.ShowParts();
    }

    void ShowParts()
    {
        Show(this.side, this.showsSide);
        Show(this.found, this.searching);
        Show(this.tab, !this.searching);
        Show(this.controls, !this.searching);
        this.InvalidateMeasure();

        static void Show(View? part, bool shows)
        {
            if (part != null)
                part.IsVisible = shows;
        }
    }

    protected override ILayoutManager CreateLayoutManager() => new Manager(this);

    /// <summary>Where each part goes in the area.</summary>
    /// <param name="Size">The area's own size.</param>
    internal readonly record struct Arrangement(Size Size, Rect Side, Rect Main, Rect Controls)
    {
        /// <param name="width">The room across.</param>
        /// <param name="side">The height the list asks for, or null when it isn't showing.</param>
        /// <param name="main">The height of the tab, or of what the search found.</param>
        /// <param name="controls">The controls' height, or 0 when they aren't showing.</param>
        /// <param name="given">The height it has to be, or null for its own.</param>
        /// <param name="fills">The tab takes the height left, rather than its own.</param>
        public static Arrangement Of(double width, double? side, double main, double controls, double? given, bool fills)
        {
            var under = controls > 0 ? controls + Spacing : 0;
            var height = given ?? Math.Max(main + under, side ?? 0);
            var left = side == null ? 0 : SideWidth + Gap;
            var room = Math.Max(0, height - under);
            return new Arrangement(
                new Size(width, height),
                side == null ? Rect.Zero : new Rect(0, 0, SideWidth, height),
                new Rect(left, 0, Math.Max(0, width - left), fills ? room : Math.Min(main, room)),
                controls > 0 ? new Rect(left, height - controls, Math.Max(0, width - left), controls) : Rect.Zero);
        }
    }

    sealed class Manager(PanelArea area) : ILayoutManager
    {
        View? Main => area.searching ? area.found : area.tab;

        View? Controls => area.searching ? null : area.controls;

        double? SideHeight => area.showsSide && area.side != null ? area.sideHeight : null;

        double MainWidth(double width) => Math.Max(0, width - (this.SideHeight == null ? 0 : SideWidth + Gap));

        public Size Measure(double widthConstraint, double heightConstraint)
        {
            var across = this.MainWidth(widthConstraint);
            var controls = ((IView?)this.Controls)?.Measure(across, Double.PositiveInfinity).Height ?? 0;
            // Filled, the tab has what it's given to lay itself out in; otherwise it says how tall it is.
            var fills = area.fillsTab && !Double.IsInfinity(heightConstraint);
            var room = fills ? Math.Max(0, heightConstraint - (controls > 0 ? controls + Spacing : 0)) : Double.PositiveInfinity;
            var main = ((IView?)this.Main)?.Measure(across, room).Height ?? 0;
            var size = Arrangement.Of(widthConstraint, this.SideHeight, main, controls, null, fills).Size;
            if (this.SideHeight != null)
                ((IView?)area.side)?.Measure(SideWidth, size.Height);
            return new Size(size.Width, Math.Min(size.Height, heightConstraint));
        }

        public Size ArrangeChildren(Rect bounds)
        {
            var main = (IView?)this.Main;
            var controls = (IView?)this.Controls;
            var places = Arrangement.Of(bounds.Width, this.SideHeight, main?.DesiredSize.Height ?? 0, controls?.DesiredSize.Height ?? 0, bounds.Height, area.fillsTab);
            if (this.SideHeight != null)
                ((IView?)area.side)?.Arrange(places.Side.Offset(bounds.Location));
            main?.Arrange(places.Main.Offset(bounds.Location));
            controls?.Arrange(places.Controls.Offset(bounds.Location));
            return bounds.Size;
        }
    }
}

using Microsoft.Maui.Layouts;
using Notcho.Services;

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
    /// <summary>Where the list of tabs is.</summary>
    public enum SidePlace
    {
        /// <summary>Beside the tab, taking room of its own.</summary>
        Beside,
        /// <summary>Folded away.</summary>
        Hidden,
        /// <summary>Slid out over the tab, until something's picked.</summary>
        Over
    }

    public const double SideWidth = 168;
    public const double Gap = 14;
    public const double Spacing = 10;

    View? side;
    View? found;
    View? tab;
    View? controls;
    double sideHeight;
    SidePlace place = SidePlace.Beside;
    /// <summary>How much of the tab shows through under the list slid out over it.</summary>
    const double Dimmed = 0.35;
    /// <summary>Over the tab while the list is slid out over it: a press there puts the list away, and never reaches the tab.</summary>
    readonly BoxView shade = new() { Color = Colors.Transparent, IsVisible = false, ZIndex = 1 };
    bool searching;
    bool fillsTab;

    public PanelArea()
    {
        var press = new TapGestureRecognizer();
        press.Tapped += (_, _) =>
        {
            Breadcrumbs.Tapped("panel.shade");
            this.ShadePressed?.Invoke();
        };
        this.shade.GestureRecognizers.Add(press);
        this.Children.Add(this.shade);
    }

    /// <summary>The tab was pressed beside the list slid out over it.</summary>
    public Action? ShadePressed { get; set; }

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

    /// <summary>Where the list is. Never beside a tab with the panel to itself (the Teleprompter).</summary>
    public SidePlace Place
    {
        get => this.place;
        set
        {
            this.place = value;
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
        // Under the shade, and the list over it: ZIndex says what's drawn over what, but the AppKit head gives a click to
        // whichever was added last, so one on the list slid out over a tab went to the tab.
        if (now != null && ReferenceEquals(now, this.side))
            this.Children.Add(now);
        else if (now != null)
            this.Children.Insert(0, now);
        this.ShowParts();
    }

    void ShowParts()
    {
        Show(this.side, this.place != SidePlace.Hidden);
        Show(this.shade, this.place == SidePlace.Over);
        Show(this.found, this.searching);
        Show(this.tab, !this.searching);
        Show(this.controls, !this.searching);
        foreach (var under in new[] { this.tab, this.controls, this.found }.OfType<View>())
            under.Opacity = this.place == SidePlace.Over ? Dimmed : 1;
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
        /// <param name="over">The list is over the tab, which has the whole width.</param>
        /// <param name="main">The height of the tab, or of what the search found.</param>
        /// <param name="controls">The controls' height, or 0 when they aren't showing.</param>
        /// <param name="given">The height it has to be, or null for its own.</param>
        /// <param name="fills">The tab takes the height left, rather than its own.</param>
        public static Arrangement Of(double width, double? side, double main, double controls, double? given, bool fills, bool over = false)
        {
            var under = controls > 0 ? controls + Spacing : 0;
            var height = given ?? Math.Max(main + under, side ?? 0);
            var left = side == null || over ? 0 : SideWidth + Gap;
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

        bool Over => area.place == SidePlace.Over;

        double? SideHeight => area.place != SidePlace.Hidden && area.side != null ? area.sideHeight : null;

        double MainWidth(double width) => Math.Max(0, width - (this.SideHeight == null || this.Over ? 0 : SideWidth + Gap));

        public Size Measure(double widthConstraint, double heightConstraint)
        {
            var across = this.MainWidth(widthConstraint);
            var controls = ((IView?)this.Controls)?.Measure(across, Double.PositiveInfinity).Height ?? 0;
            // Filled, the tab has what it's given to lay itself out in; otherwise it says how tall it is.
            var fills = area.fillsTab && !Double.IsInfinity(heightConstraint);
            var room = fills ? Math.Max(0, heightConstraint - (controls > 0 ? controls + Spacing : 0)) : Double.PositiveInfinity;
            var main = ((IView?)this.Main)?.Measure(across, room).Height ?? 0;
            var size = Arrangement.Of(widthConstraint, this.SideHeight, main, controls, null, fills, this.Over).Size;
            if (this.SideHeight != null)
                ((IView?)area.side)?.Measure(SideWidth, size.Height);
            if (this.Over)
                ((IView)area.shade).Measure(size.Width, size.Height);
            return new Size(size.Width, Math.Min(size.Height, heightConstraint));
        }

        public Size ArrangeChildren(Rect bounds)
        {
            var main = (IView?)this.Main;
            var controls = (IView?)this.Controls;
            var places = Arrangement.Of(bounds.Width, this.SideHeight, main?.DesiredSize.Height ?? 0, controls?.DesiredSize.Height ?? 0, bounds.Height, area.fillsTab, this.Over);
            if (this.SideHeight != null)
                ((IView?)area.side)?.Arrange(places.Side.Offset(bounds.Location));
            if (this.Over)
                ((IView)area.shade).Arrange(bounds);
            main?.Arrange(places.Main.Offset(bounds.Location));
            controls?.Arrange(places.Controls.Offset(bounds.Location));
            return bounds.Size;
        }
    }
}

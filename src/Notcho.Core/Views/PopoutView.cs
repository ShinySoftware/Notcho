using Microsoft.Maui.Controls.Shapes;
using Notcho.Chips;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// What drops down from one part of the notch: that part's own popout, or its tab, joined to the notch above it as the open
/// panel is to its neck. Only the content, without the panel's strip, sliders and handle, which belong to the notch.
/// </summary>
sealed class PopoutView : Grid, ILiveView, IDisposable
{
    /// <summary>The bottom corners, the open panel's.</summary>
    public const double CornerRadius = 22;

    readonly Grid card = new() { Padding = new Thickness(Ui.PanelPadding / 2, 12, Ui.PanelPadding / 2, 14) };
    readonly Border surface;
    readonly Border leftFlare = Flare.Make(FlareCorner.UnderLeft, 0);
    readonly Border rightFlare = Flare.Make(FlareCorner.UnderRight, 0);

    public PopoutView()
    {
        this.surface = new Border { StrokeThickness = 0, HorizontalOptions = LayoutOptions.Start, Content = this.card };
        this.Children.Add(this.surface);
        this.Children.Add(this.leftFlare);
        this.Children.Add(this.rightFlare);
    }

    public View Body { get; private set; } = null!;

    /// <summary>
    /// What a part's own popout was built from (<see cref="NotchItem.Key"/>), so it's built again only when that changes.
    /// Null while it's a tab, which is built again when the tab's services say so.
    /// </summary>
    public string? OwnKey { get; private set; }

    /// <summary>Shows something else in place, as <see cref="PanelView"/> switches tabs: the popout reshapes to it.</summary>
    public void Show(View body, double width, string? ownKey)
    {
        this.surface.WidthRequest = width;
        this.card.Children.Clear();
        this.Body = body;
        this.OwnKey = ownKey;
        this.card.Children.Add(body);
    }

    /// <summary>
    /// The clear room beside it for the curve onto the notch on a side, which its window reaches out by. None on Windows,
    /// whose windows can't be see-through there.
    /// </summary>
    public static double Room(double over) => over < 0 && !OperatingSystem.IsWindows() ? PopoutJoin.CurveOf(over) : 0;

    /// <summary>
    /// Shapes it to the notch (or the solid plate) above: square where it's under it, rounded where it reaches past. Null
    /// under an island, which it floats below: every corner rounded.
    /// </summary>
    public void Join(PopoutJoin? above)
    {
        if (above is not { } join)
        {
            this.WidthRequest = this.surface.WidthRequest;
            this.surface.Margin = new Thickness(0);
            this.surface.StrokeShape = new RoundRectangle { CornerRadius = CornerRadius };
            Ui.Paint(this.surface, Ui.OpenFill);
            Flare.Size(this.leftFlare, FlareCorner.UnderLeft, 0);
            Flare.Size(this.rightFlare, FlareCorner.UnderRight, 0);
            return;
        }
        var (left, right) = (Room(join.Left), Room(join.Right));
        // Said outright, so its window opens at the right width before any of it is laid out.
        this.WidthRequest = left + this.surface.WidthRequest + right;
        this.surface.Margin = new Thickness(left, 0, right, 0);
        this.surface.StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(PopoutJoin.PopoutCorner(join.Left), PopoutJoin.PopoutCorner(join.Right), CornerRadius, CornerRadius) };
        Ui.Paint(this.surface, Ui.OpenFill);
        Flare.Size(this.leftFlare, FlareCorner.UnderLeft, left);
        Flare.Size(this.rightFlare, FlareCorner.UnderRight, right);
    }

    public void Tick() => (this.Body as ILiveView)?.Tick();

    public void Dispose() => (this.Body as IDisposable)?.Dispose();
}

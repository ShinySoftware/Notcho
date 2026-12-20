using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Layouts;
using Notcho.Chips;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>What the top plate is built from. Frames are in the display's points; <paramref name="Plate"/> is the window's.</summary>
/// <param name="Notch">The notch's black, which nothing here is drawn over: its window is in front.</param>
/// <param name="ToLeftEdge">The plate reaches the display's left edge, where its corner is square.</param>
sealed record TopPlateContent(
    TopPlateStyle Style,
    Rect Plate,
    Rect Notch,
    IReadOnlyList<PlacedWidget> Widgets,
    IReadOnlyDictionary<string, NotchItem> Items,
    bool ToLeftEdge,
    bool ToRightEdge,
    Action<NotchItem> Pressed,
    Action<NotchItem> Rested,
    Action<bool> PointerChanged);

/// <summary>
/// The wide part of the top plate: the widgets either side of the notch, over one black shape that carries on from it
/// (solid) or in a pill each side (islands). The notch is in a window of its own in front, so it's never part of this.
/// </summary>
sealed class TopPlateView : AbsoluteLayout, ILiveView
{
    const double CornerRadius = 12;

    readonly TopPlateContent c;
    readonly PeekKit kit;
    readonly List<(Border Piece, bool Right)> pieces = [];
    PopoutJoin? join;
    bool open;

    public TopPlateView(TopPlateContent content)
    {
        this.c = content;
        // A part's own buttons act where they are: nothing here opens on a hover.
        this.kit = new PeekKit(() => this.ButtonPressedAt = Environment.TickCount64, clickToOpen: true);
        this.BackgroundColor = Colors.Transparent;

        if (content.Style == TopPlateStyle.Solid)
        {
            this.AddPiece(false, content.Plate.X, content.Notch.X + TopPlateLayout.Dip);
            this.AddPiece(true, content.Notch.Right - TopPlateLayout.Dip, content.Plate.Right);
        }
        else
        {
            foreach (var right in new[] { false, true })
            {
                if (TopPlateLayout.Island(content.Widgets.Where(w => w.Right == right).ToList()) is { } island)
                {
                    var pill = new Border { StrokeThickness = 0, InputTransparent = true, StrokeShape = new RoundRectangle { CornerRadius = island.Height / 2 } };
                    this.Put(pill, island);
                    this.pieces.Add((pill, right));
                }
            }
        }

        foreach (var widget in content.Widgets)
            this.AddWidget(content.Items[widget.Id], widget);
        foreach (var (end, right) in new[] { (this.LeftEnd, false), (this.RightEnd, true) }.Where(e => e.Item1 != null))
        {
            var grip = new BoxView { Color = Ui.Secondary, CornerRadius = 1.5, Opacity = 0, InputTransparent = true };
            this.Put(grip, new Rect(right ? end!.Value - 5 : end!.Value + 2, content.Notch.Y + 12, 3, content.Notch.Height - 24));
            this.grips.Add((grip, right));
        }
        this.Paint();
        Ui.Platform.TrackHover(this, content.PointerChanged);
    }

    readonly List<(BoxView View, bool Right)> grips = [];

    /// <summary>Where what's drawn ends on the left, in the display's points: the plate, or its island; null with nothing there.</summary>
    public double? LeftEnd => this.c.Plate.X >= this.c.Notch.X ? null
        : this.c.Style == TopPlateStyle.Solid ? this.c.Plate.X : TopPlateLayout.Island(this.c.Widgets.Where(w => !w.Right).ToList())?.X;

    public double? RightEnd => this.c.Plate.Right <= this.c.Notch.Right ? null
        : this.c.Style == TopPlateStyle.Solid ? this.c.Plate.Right : TopPlateLayout.Island(this.c.Widgets.Where(w => w.Right).ToList())?.Right;

    /// <summary>Shows the grip at the end the pointer is on (true the right), or neither.</summary>
    public void ShowGrip(bool? right)
    {
        foreach (var grip in this.grips)
            grip.View.Opacity = grip.Right == right ? 1 : 0;
    }

    /// <summary>When a button inside a widget was last clicked, which the widget's own click then leaves alone.</summary>
    long ButtonPressedAt { get; set; }

    void AddPiece(bool right, double from, double to)
    {
        if (to - from <= TopPlateLayout.Dip)
            return;
        var piece = new Border { StrokeThickness = 0, InputTransparent = true };
        this.Put(piece, new Rect(from, this.c.Plate.Y, to - from, this.c.Plate.Height - TopPlateLayout.Dip));
        this.pieces.Add((piece, right));
    }

    void Put(View view, Rect frame)
    {
        this.SetLayoutBounds(view, new Rect(frame.X - this.c.Plate.X, frame.Y - this.c.Plate.Y, frame.Width, frame.Height));
        this.SetLayoutFlags(view, AbsoluteLayoutFlags.None);
        if (!this.Children.Contains(view))
            this.Children.Add(view);
    }

    void AddWidget(NotchItem item, PlacedWidget placed)
    {
        if (item.Widget(this.kit, placed.Size) is not { } part)
            return;
        part.View.VerticalOptions = LayoutOptions.Center;
        part.View.HorizontalOptions = LayoutOptions.Center;
        var button = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 7 },
            BackgroundColor = Colors.Transparent,
            Padding = 0,
            Content = part.View,
            AutomationId = $"TopPlate-{item.Id}"
        };
        ToolTipProperties.SetText(button, item.Name);
        SemanticProperties.SetDescription(button, item.Name);
        button.Pressable(() => this.Dispatcher.Dispatch(() =>
        {
            // The click may be a button's inside it, heard before or after: it's had its turn by now.
            if (Environment.TickCount64 - this.ButtonPressedAt > 300)
                this.c.Pressed(item);
        }));
        Ui.Platform.TrackHover(button, over =>
        {
            if (over)
                this.c.Rested(item);
        });
        // Centred on the notch's own parts rather than on the shallower plate, so everything along the top is in one line.
        var inset = TopPlateLayout.Dip + 2;
        this.Put(button, new Rect(placed.Frame.X, placed.Frame.Y + inset, placed.Frame.Width, placed.Frame.Height - inset * 2));
    }

    /// <summary>How wide a widget is drawn at a size, its own room either side included; null when it has none at that size.</summary>
    public static double? WidthOf(NotchItem item, WidgetSize size)
        => item.Widget(new PeekKit(() => { }, clickToOpen: true), size) is { } part ? Math.Ceiling(part.Width) + WidgetPadding * 2 : null;

    /// <summary>Either side of a widget, inside its highlight.</summary>
    const double WidgetPadding = 6;

    /// <summary>
    /// Something's open under it: a solid plate is as deep as the notch then, so the two and what hangs from them are one
    /// shape, in the open notch's fill. Null <paramref name="hanging"/> for the notch's own panel, or nothing.
    /// </summary>
    public void SetOpen(bool isOpen, PopoutJoin? hanging)
    {
        if (isOpen == this.open && hanging == this.join)
            return;
        this.open = isOpen;
        this.join = hanging;
        this.Paint();
    }

    void Paint()
    {
        foreach (var (piece, right) in this.pieces)
        {
            if (this.c.Style == TopPlateStyle.Solid)
            {
                var was = this.GetLayoutBounds(piece);
                this.SetLayoutBounds(piece, new Rect(was.X, was.Y, was.Width, this.c.Plate.Height - (this.open ? 0 : TopPlateLayout.Dip)));
                var atEdge = right ? this.c.ToRightEdge : this.c.ToLeftEdge;
                var over = right ? this.join?.Right : this.join?.Left;
                var corner = atEdge ? 0 : over is { } o ? PopoutJoin.NotchCorner(o) : CornerRadius;
                piece.StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(0, 0, right ? 0 : corner, right ? corner : 0) };
            }
            Ui.Paint(piece, this.open && this.c.Style == TopPlateStyle.Solid ? Ui.OpenFill.TopOnly() : Ui.ClosedFill);
        }
    }

    public bool TicksEverySecond => this.kit.Ticks.Count > 0;

    public void Tick()
    {
        foreach (var tick in this.kit.Ticks.Concat(this.kit.Follows))
            tick();
    }
}

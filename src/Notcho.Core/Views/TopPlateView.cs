using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Layouts;
using Notcho.Chips;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>What the top plate is built from. Frames are in the display's points; <paramref name="Plate"/> is the window's.</summary>
/// <param name="Notch">The notch's black, which nothing here is drawn over: its window is in front.</param>
/// <param name="Dress">What it wears along its bottom edge, or each island's (see <see cref="INotchDressing.PlateDress"/>).</param>
/// <param name="ToLeftEdge">The plate reaches the display's left edge, where its corner is square.</param>
/// <param name="HoldsNotch">It draws the closed notch itself, in its middle (see <see cref="TopPlateLayout.HoldsNotch"/>).</param>
/// <param name="NotchPointer">The pointer came onto the notch it holds, or left it.</param>
/// <param name="NotchTapped">The notch it holds was clicked, not one of its parts.</param>
sealed record TopPlateContent(
    TopPlateStyle Style,
    Rect Plate,
    Rect Notch,
    IReadOnlyList<PlacedWidget> Widgets,
    IReadOnlyDictionary<string, NotchItem> Items,
    bool ToLeftEdge,
    bool ToRightEdge,
    IDrawable? Dress,
    Action<NotchItem> Pressed,
    Action<NotchItem> Rested,
    Action<bool> PointerChanged,
    bool HoldsNotch,
    Action<bool> NotchPointer,
    Action NotchTapped);

/// <summary>The closed notch a plate holds: its view (null for just the camera), its black, in the display's points, and how far the view reaches past that black either side.</summary>
sealed record HeldNotch(View? Closed, Rect Black, Thickness Overhang);

/// <summary>
/// The wide part of the top plate: the widgets either side of the notch, over one black shape that carries on from it
/// (solid) or in a pill each side (islands). The notch is in a window of its own in front, so it's never part of this,
/// except when the plate is solid and the whole width: then it holds the closed notch in its middle, one surface across the
/// top, and the notch's own window is only for the open panel.
/// </summary>
sealed class TopPlateView : AbsoluteLayout, ILiveView
{
    const double CornerRadius = 12;

    readonly TopPlateContent c;
    readonly PeekKit kit;
    readonly List<(Border Piece, bool Right)> pieces = [];
    readonly List<View> trims = [];
    PopoutJoin? join;
    bool open;

    /// <summary>Where the closed notch is drawn while the plate holds it: the black's own size, so only that hovers and clicks.</summary>
    readonly Grid? notchSlot;

    public TopPlateView(TopPlateContent content, HeldNotch? held = null)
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
            foreach (var (island, right) in TopPlateLayout.Islands(content.Widgets))
            {
                var pill = new Border { StrokeThickness = 0, InputTransparent = true, StrokeShape = new RoundRectangle { CornerRadius = island.Height / 2 } };
                this.Put(pill, island);
                this.pieces.Add((pill, right));
                this.AddTrim(island, new CornerRadius(island.Height / 2));
            }
        }

        if (content.HoldsNotch)
            this.notchSlot = this.AddNotch(held);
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
        : this.c.Style == TopPlateStyle.Solid ? this.c.Plate.X : TopPlateLayout.Islands(this.c.Widgets).Where(i => !i.Right).Select(i => (double?)i.Frame.X).Min();

    public double? RightEnd => this.c.Plate.Right <= this.c.Notch.Right ? null
        : this.c.Style == TopPlateStyle.Solid ? this.c.Plate.Right : TopPlateLayout.Islands(this.c.Widgets).Where(i => i.Right).Select(i => (double?)i.Frame.Right).Max();

    /// <summary>The pieces drawn, in the window's points, with their corners: for a head that cuts its window to them.</summary>
    public IReadOnlyList<(Rect Frame, CornerRadius Corners)> Shapes => this.pieces
        .Select(p => (this.GetLayoutBounds(p.Piece), p.Piece.StrokeShape is RoundRectangle round ? round.CornerRadius : new CornerRadius(0)))
        .Concat(this.notchSlot is { } slot ? [(this.GetLayoutBounds(slot), new CornerRadius(0, 0, TopPlateLayout.Dip, TopPlateLayout.Dip))] : [])
        .ToList();

    /// <summary>
    /// The closed notch in the plate's middle: a slot the size of its black, which hovers and clicks as the notch's own window
    /// does, holding the notch's view. The view reaches past the slot by its clear room either side, which is left out of
    /// the slot's hover and clicks, so the widgets beside it keep theirs. With just the camera, the slot is the camera's.
    /// </summary>
    Grid AddNotch(HeldNotch? held)
    {
        // All but clear: the window server passes clicks on clear pixels to the window below.
        var slot = new Grid { BackgroundColor = Colors.Black.WithAlpha(0.02f), AutomationId = "TopPlate-notch" };
        if (held?.Closed is { } closed)
        {
            // Off the plate it was on before this one was built: a view has one parent.
            if (closed.Parent is Layout before)
                before.Children.Remove(closed);
            closed.Margin = held.Overhang;
            slot.Children.Add(closed);
        }
        slot.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(this.c.NotchTapped) });
        Ui.Platform.TrackHover(slot, this.c.NotchPointer);
        this.Put(slot, held?.Black is { Width: > 0 } black ? black : this.c.Notch);
        return slot;
    }

    /// <summary>The pieces changed shape (deeper while something hangs from a solid plate).</summary>
    public event Action? Reshaped;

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
        var frame = new Rect(from, this.c.Plate.Y, to - from, this.c.Plate.Height - TopPlateLayout.Dip);
        this.Put(piece, frame);
        this.pieces.Add((piece, right));
        var corner = (right ? this.c.ToRightEdge : this.c.ToLeftEdge) ? 0 : CornerRadius;
        this.AddTrim(frame, new CornerRadius(0, 0, right ? 0 : corner, right ? corner : 0));
    }

    /// <summary>What a piece wears, kept to its shape and drawn once, under the widgets. Never a click.</summary>
    void AddTrim(Rect frame, CornerRadius corners)
    {
        if (this.c.Dress is not { } dress)
            return;
        var trim = new GraphicsView { Drawable = new PeekView.Clipped(dress, corners), BackgroundColor = Colors.Transparent, InputTransparent = true };
        this.Put(trim, frame);
        this.trims.Add(trim);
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
        // Off a solid plate while something hangs from it: the trim would cut across the two, as the notch's own would.
        foreach (var trim in this.trims)
            trim.IsVisible = !this.open || this.c.Style != TopPlateStyle.Solid;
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
        this.Reshaped?.Invoke();
    }

    public bool TicksEverySecond => this.kit.Ticks.Count > 0;

    public void Tick()
    {
        foreach (var tick in this.kit.Ticks.Concat(this.kit.Follows))
            tick();
    }
}

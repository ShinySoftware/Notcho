using Microsoft.Maui.Controls.Shapes;
using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>Content laid out as wings either side of the camera, black over only the width each wants.</summary>
interface IWinged
{
    Wings Wings { get; }
}

/// <summary>
/// The collapsed notch: a "wing" either side of the camera, at the camera's height. In order from the left
/// edge round to the right: what's playing (the artwork and its bars, in the artwork's colour), any music
/// buttons asked for, any system readings turned on in Settings, a cup while keeping awake, and last the
/// countdown, a meeting that's about to start, or the weather. They're split across the camera so the two wings come out as even as
/// they can (see <see cref="Balance"/>).
/// </summary>
/// <remarks>
/// Each wing is the width asked for in Settings or what its content needs (or lately has, see <see cref="SteadyWings"/>), whichever is more - so a wing
/// asked for at 0 with nothing in it is just the camera. With the widths locked, both wings take the
/// wider of the two, keeping the camera centred.
/// <para>
/// The notch window is always centred on the camera, so uneven wings can't come from the window's width.
/// Instead the window is as wide as the wider wing on both sides, the notch's own surface is clear (see
/// <c>ConfigurePeek</c>), and the black is drawn here, over just the wings asked for.
/// </para>
/// </remarks>
sealed class PeekView : Grid, ILiveView, IWinged
{
    readonly Border black;
    /// <summary>What the parts update every second, in place: a recording's length, a reading.</summary>
    readonly IReadOnlyList<Action> ticks;
    /// <summary>What the parts update whenever the clock ticks: a meeting's minutes to go.</summary>
    readonly IReadOnlyList<Action> follows;

    const double WingSpacing = PeekKit.WingSpacing;
    /// <summary>Kept clear between a wing's content and the camera.</summary>
    const double CameraGap = 6;
    /// <summary>
    /// Kept clear between a wing's content and the middle with no camera there, so the two wings read as one
    /// row, spaced like the parts within a wing.
    /// </summary>
    const double MiddleGap = WingSpacing / 2;
    /// <summary>Between a wing's content and the notch's outer edge (the notch itself has no padding).</summary>
    public const double EdgeGap = 12;
    /// <summary>The black's bottom corners.</summary>
    public const double CornerRadius = 12;

    PeekView(double cutoutWidth, double leftWidth, double rightWidth, double minWidth, double height, View? left, View? right, PeekKit kit, IDrawable? dress, Color? attention)
    {
        this.ticks = kit.Ticks;
        this.follows = kit.Follows;
        // What the first-run tour points at as "the notch".
        Tours.SetName(this, "notch.closed");

        this.HeightRequest = height;
        this.Wings = Lay(this, cutoutWidth, leftWidth, rightWidth, minWidth, out this.black);
        var (leftInset, rightInset, _) = this.Wings;

        // Something wrong (a site down): the black washed and outlined in its colour, under any dress and the parts.
        if (attention != null)
        {
            var washed = new GraphicsView
            {
                Drawable = new Clipped(new AttentionWash(attention)),
                BackgroundColor = Colors.Transparent,
                InputTransparent = true,
                Margin = this.black.Margin
            };
            this.Children.Add(washed.At(columnSpan: 3));
        }

        // What the notch wears (a hat's trim, melted cheese), over the black and under the parts, drawn once.
        if (dress != null)
        {
            var dressed = new GraphicsView
            {
                Drawable = new Clipped(dress),
                BackgroundColor = Colors.Transparent,
                InputTransparent = true,
                Margin = this.black.Margin
            };
            this.Children.Add(dressed.At(columnSpan: 3));
        }

        if (left != null)
        {
            left.Margin = new Thickness(leftInset + EdgeGap, 0, 0, 0);
            this.Children.Add(left.At(column: 0));
        }
        if (right != null)
        {
            right.Margin = new Thickness(0, 0, rightInset + EdgeGap, 0);
            this.Children.Add(right.At(column: 2));
        }
    }

    public Wings Wings { get; }

    /// <summary>Hung above the open panel (see <see cref="PanelView"/>): the black runs on into it, so it has no bottom corners.</summary>
    public void JoinPanel()
    {
        this.black.StrokeShape = new RoundRectangle { CornerRadius = 0 };
        Ui.Paint(this.black, Ui.OpenFill.TopOnly());
    }

    /// <summary>
    /// Lays out a grid of wings either side of the camera: both columns as wide as the wider wing, so the
    /// window stays centred on the camera, and the notch's black drawn over only the width each wing wants.
    /// Returns where the black is: how far in from each column's outer edge its wing's black starts (where
    /// content should begin), and the whole width.
    /// </summary>
    /// <param name="cutoutWidth">The camera's width; 0 on a display without one, where the wings meet.</param>
    /// <param name="minWidth">
    /// The narrowest the black may be. Any shortfall widens the middle, where the camera is (or would be),
    /// so the wings' content stays at the outer edges.
    /// </param>
    /// <param name="black">The black, for a caller that reshapes it later.</param>
    public static Wings Lay(Grid grid, double cutoutWidth, double leftWidth, double rightWidth, double minWidth, out Border black)
    {
        var wing = Math.Max(leftWidth, rightWidth);
        var middle = Math.Max(Math.Max(cutoutWidth, 0), minWidth - leftWidth - rightWidth);
        grid.ColumnDefinitions =
        [
            new ColumnDefinition(wing),
            new ColumnDefinition(middle),
            new ColumnDefinition(wing)
        ];

        var leftInset = wing - leftWidth;
        var rightInset = wing - rightWidth;
        black = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = new CornerRadius(0, 0, CornerRadius, CornerRadius) },
            Margin = new Thickness(leftInset, 0, rightInset, 0),
            InputTransparent = true
        };
        Ui.Paint(black, Ui.ClosedFill);
        grid.Children.Add(black.At(columnSpan: 3));
        return new Wings(leftInset, rightInset, wing + middle + wing);
    }

    /// <summary>Shows system readings or a recording's length, so it wants ticking every second.</summary>
    public bool TicksEverySecond => this.ticks.Count > 0;

    /// <summary>
    /// Null when there is nothing worth peeking at, so the notch can disappear into the camera - unless
    /// <paramref name="preview"/>, when an empty one is shown: so a size being changed in Settings can be seen,
    /// or on a display without a camera notch, where the black stand-in is all there is to hover.
    /// </summary>
    /// <param name="minWidth">The narrowest the notch may be (see <see cref="Lay"/>); 0 around a real camera.</param>
    /// <param name="items">The items to show, in their order along the notch: those turned on, and those always shown.</param>
    /// <param name="clickToOpen">The notch opens on a click: only then do parts carry buttons (the music ones).</param>
    /// <param name="pressed">A button on a part was clicked, before it acts - so the notch can tell it from a click on itself.</param>
    /// <param name="partPressed">A part was clicked (the share's badge opens Share).</param>
    /// <param name="dress">What the notch wears over its black (see <see cref="INotchDressing"/>), or null.</param>
    /// <param name="attention">The colour something wrong washes the notch in (see <see cref="INotchAttention"/>), or null.</param>
    /// <param name="openMenu">The menu button at the right wing's outer edge, always the last thing there, was clicked; null for no button.</param>
    /// <param name="hold">Makes the widths the wings' parts need into steady ones (see <see cref="SteadyWings"/>); null keeps them as they are.</param>
    public static PeekView? Create(double cutoutWidth, double leftWish, double rightWish, bool locked, double minWidth, double height, bool preview, IReadOnlyList<NotchItem> items, bool clickToOpen, Action pressed, Action<NotchItem> partPressed, IDrawable? dress = null, Color? attention = null, Action? openMenu = null, Func<double, double, (double Left, double Right)>? hold = null)
    {
        var kit = new PeekKit(pressed, clickToOpen);
        // Every part with its width, in order from the left wing's outer edge round to the right wing's.
        var parts = new List<(View View, double Width)>();
        foreach (var item in items.Where(i => i.RightEndPriority == null))
        {
            if (item.Peek(kit) is { } part)
                parts.Add((Opens(part.View, item, partPressed), part.Width));
        }

        // The countdown, a meeting or the weather always ends the right wing, at its outer edge: the most urgent with something to say.
        var rightEnd = items.Where(i => i.RightEndPriority != null).OrderByDescending(i => i.RightEndPriority)
            .Select(i => (Item: i, Part: i.Peek(kit)))
            .FirstOrDefault(p => p.Part != null);
        var end = rightEnd.Part is { } right ? new PeekPart(Opens(right.View, rightEnd.Item, partPressed), right.Width) : null;
        // The menu's button is past even that, and stays with it on the right however the parts are split.
        if (openMenu != null)
            end = WithMenu(end, openMenu);
        if (end != null)
            parts.Add((end.View, end.Width));

        if (parts.Count == 0 && !preview)
            return null;

        var split = Balance(parts.Select(p => p.Width).ToList(), end != null);
        var left = Wing(parts.Take(split).ToList(), LayoutOptions.Start, out var leftContent);
        var rightWing = Wing(parts.Skip(split).ToList(), LayoutOptions.End, out var rightContent);
        var innerGap = cutoutWidth > 0 ? CameraGap : MiddleGap;
        var leftNeeds = left != null ? Math.Ceiling(EdgeGap + leftContent + innerGap) : 0;
        var rightNeeds = rightWing != null ? Math.Ceiling(innerGap + rightContent + EdgeGap) : 0;

        if (hold != null)
            (leftNeeds, rightNeeds) = hold(leftNeeds, rightNeeds);
        var (leftWidth, rightWidth) = Widths(leftWish, rightWish, locked, leftNeeds, rightNeeds);
        return new PeekView(cutoutWidth, leftWidth, rightWidth, minWidth, height, left, rightWing, kit, dress, attention);
    }

    /// <summary>
    /// A part that opens its own tab when clicked. It sits on the notch, whose click opens the last tab;
    /// the controller decides which click wins, and only acts on it when the notch opens on a click.
    /// </summary>
    static Border Opens(View part, NotchItem item, Action<NotchItem> pressed)
    {
        var border = new Border
        {
            StrokeThickness = 0,
            BackgroundColor = Colors.Transparent,
            Padding = 0,
            VerticalOptions = LayoutOptions.Center,
            Content = part
        };
        border.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(() =>
        {
            Breadcrumbs.Tapped("notch.item", ("item", item.Id));
            pressed(item);
        }) });
        return border;
    }

    /// <summary>The strings, in the language Notcho shows.</summary>
    static readonly PeekViewLocalized L = new(Strings.For<PeekView>());

    /// <summary>The nacho's size, and the button round it, which is as tall as the notch: easier to hit than the nacho alone.</summary>
    const double NachoSize = 16;
    const double MenuWidth = 24;

    /// <summary>The right end with the menu's button after it, as one part, so they're never split across the camera.</summary>
    static PeekPart WithMenu(PeekPart? end, Action openMenu)
    {
        var button = new Border
        {
            AutomationId = "notch-menu",
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 6 },
            BackgroundColor = Colors.Transparent,
            Padding = 0,
            WidthRequest = MenuWidth,
            HeightRequest = MenuWidth,
            VerticalOptions = LayoutOptions.Center,
            Content = new GraphicsView
            {
                Drawable = new Nacho(),
                WidthRequest = NachoSize,
                HeightRequest = NachoSize,
                BackgroundColor = Colors.Transparent,
                InputTransparent = true,
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center
            }
        }.Pressable(openMenu);
        SemanticProperties.SetDescription(button, L.Menu);
        ToolTipProperties.SetText(button, L.Menu);
        if (end == null)
            return new PeekPart(button, MenuWidth);
        var row = new HorizontalStackLayout { Spacing = WingSpacing, VerticalOptions = LayoutOptions.Center, Children = { end.View, button } };
        return new PeekPart(row, end.Width + WingSpacing + MenuWidth);
    }

    /// <summary>The menu button's nacho: a chip with its toppings, drawn to whatever size it's given.</summary>
    sealed class Nacho : IDrawable
    {
        public void Draw(ICanvas canvas, RectF dirtyRect)
        {
            canvas.SaveState();
            canvas.Translate(dirtyRect.X, dirtyRect.Y);
            canvas.Scale(dirtyRect.Width / 22, dirtyRect.Height / 22);
            using var chip = new PathF();
            chip.MoveTo(2, 4.5f);
            chip.QuadTo(11, 0.5f, 20, 4.5f);
            chip.LineTo(12.7f, 19.5f);
            chip.QuadTo(11, 21.8f, 9.3f, 19.5f);
            chip.Close();
            canvas.FillColor = Color.FromArgb("#FFC53D");
            canvas.FillPath(chip);
            canvas.FillColor = Color.FromArgb("#C4472B");
            canvas.FillCircle(7.6f, 7.4f, 1.7f);
            canvas.FillCircle(10.8f, 14, 1.6f);
            canvas.FillColor = Color.FromArgb("#3C7A3F");
            canvas.FillCircle(13.8f, 9, 1.7f);
            canvas.RestoreState();
        }
    }

    /// <summary>
    /// How many of the parts go in the left wing, the rest going right: whichever split leaves the wider wing
    /// narrowest, so neither side is crowded while the other sits empty. A tie keeps more on the left, where
    /// the parts start.
    /// </summary>
    /// <param name="keepLast">The last part (the countdown, a meeting or the weather) stays on the right.</param>
    public static int Balance(IReadOnlyList<double> widths, bool keepLast)
    {
        double Side(int from, int to) => to <= from ? 0 : widths.Skip(from).Take(to - from).Sum() + WingSpacing * (to - from - 1);

        var most = keepLast ? widths.Count - 1 : widths.Count;
        var best = most;
        var bestWidest = double.MaxValue;
        for (var split = most; split >= 0; split--)
        {
            var widest = Math.Max(Side(0, split), Side(split, widths.Count));
            if (widest < bestWidest)
            {
                best = split;
                bestWidest = widest;
            }
        }
        return best;
    }

    /// <summary>A wing's parts in a row, or null with none; <paramref name="width"/> is what they take up.</summary>
    static HorizontalStackLayout? Wing(IReadOnlyList<(View View, double Width)> parts, LayoutOptions align, out double width)
    {
        width = parts.Sum(p => p.Width) + WingSpacing * Math.Max(0, parts.Count - 1);
        if (parts.Count == 0)
            return null;

        var row = new HorizontalStackLayout { Spacing = WingSpacing, VerticalOptions = LayoutOptions.Center, HorizontalOptions = align };
        foreach (var part in parts)
            row.Add(part.View);
        return row;
    }

    /// <summary>The wings' widths: each the wish or its content's need, whichever is more; locked, the wider for both.</summary>
    public static (double Left, double Right) Widths(double leftWish, double rightWish, bool locked, double leftNeeds, double rightNeeds)
    {
        var left = Math.Max(leftWish, leftNeeds);
        var right = Math.Max(rightWish, rightNeeds);
        return locked ? (Math.Max(left, right), Math.Max(left, right)) : (left, right);
    }

    /// <summary>A dress kept to the black's shape: square at the top, its bottom corners rounded as the black's are.</summary>
    sealed class Clipped(IDrawable dress) : IDrawable
    {
        public void Draw(ICanvas canvas, RectF dirtyRect)
        {
            canvas.SaveState();
            using var path = new PathF();
            path.AppendRoundedRectangle(dirtyRect, 0, 0, (float)CornerRadius, (float)CornerRadius);
            canvas.ClipPath(path);
            dress.Draw(canvas, dirtyRect);
            canvas.RestoreState();
        }
    }

    /// <summary>
    /// Something wrong, at a glance: the colour deepening from the top edge (where the notch meets the menu bar, kept
    /// darker so the parts' white text still reads) to the bottom, and a line of it round the sides and bottom.
    /// </summary>
    sealed class AttentionWash(Color colour) : IDrawable
    {
        public void Draw(ICanvas canvas, RectF dirtyRect)
        {
            canvas.SetFillPaint(new LinearGradientPaint([new PaintGradientStop(0, colour.WithAlpha(0.3f)), new PaintGradientStop(1, colour.WithAlpha(0.6f))], new Point(0, 0), new Point(0, 1)), dirtyRect);
            canvas.FillRectangle(dirtyRect);
            canvas.StrokeColor = colour;
            canvas.StrokeSize = 3;
            using var edge = new PathF();
            edge.AppendRoundedRectangle(dirtyRect, 0, 0, (float)CornerRadius, (float)CornerRadius);
            canvas.DrawPath(edge);
        }
    }

    public void Tick()
    {
        foreach (var tick in this.ticks)
            tick();
        foreach (var follow in this.follows)
            follow();
    }
}

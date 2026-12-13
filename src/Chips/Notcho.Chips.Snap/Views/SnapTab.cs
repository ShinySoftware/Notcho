using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// The Snap tab: which window it snaps (the one in front before the notch opened) and the display it's on, with Restore
/// and the displays either side, then a tile for each layout, drawn as a little screen with the window's part filled in.
/// A click snaps the window, and the notch stays open to try another. When Accessibility isn't allowed yet, it says so
/// above the hint, with a way to allow it.
/// </summary>
/// <remarks>Built again whenever a window is snapped or Snap's settings change.</remarks>
sealed class SnapTab : VerticalStackLayout
{
    /// <summary>The layouts with a tile, in the order they're shown: halves, quarters, thirds, then the whole screen.</summary>
    static readonly IReadOnlyList<SnapLayout> Tiles = SnapGeometry.All.Where(SnapGeometry.IsPlace).ToList();

    /// <summary>Tiles to a row: two rows of eight.</summary>
    const int Columns = 8;

    readonly SnapService snap;
    readonly ChipTabHost host;
    readonly SnapTabLocalized l;
    readonly SnapNamesLocalized names;

    public SnapTab(SnapService snap, ChipTabHost host, SnapTabLocalized l, SnapNamesLocalized names)
    {
        this.snap = snap;
        this.host = host;
        this.l = l;
        this.names = names;
        this.Spacing = 10;

        // Found without Accessibility (the window list is enough), so the tab says which window it's for even before it can move it.
        this.Children.Add(this.Header(snap.FrontWindow()));
        this.Children.Add(this.Grid());
        if (!snap.IsTrusted)
            this.Children.Add(this.Warning());
        this.Children.Add(this.Footer());
    }

    /// <summary>The window snapped and its display, then Restore and the displays either side.</summary>
    View Header(SnapWindow? window)
    {
        var display = window == null ? null : this.snap.DisplayOf(window);
        var text = window switch
        {
            null => this.l.NoWindow,
            _ when display != null && this.snap.HasOtherDisplays => this.l.OnDisplayFormat(window.App, display.Name),
            _ => window.App
        };
        var label = Ui.Label(text, 12, bold: window != null, color: window != null ? Ui.Text : Ui.Secondary);
        label.LineBreakMode = LineBreakMode.TailTruncation;
        label.MaxLines = 1;
        label.VerticalOptions = LayoutOptions.Center;

        var buttons = new HorizontalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center };
        if (window != null && this.snap.CanRestore(window))
            buttons.Children.Add(this.Button(SnapLayout.Restore, "arrow.uturn.backward"));
        if (window != null && this.snap.HasOtherDisplays)
        {
            buttons.Children.Add(this.Button(SnapLayout.PreviousDisplay, "chevron.left"));
            buttons.Children.Add(this.Button(SnapLayout.NextDisplay, "chevron.right"));
        }
        return new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { label.At(column: 0), buttons.At(column: 1) }
        };
    }

    /// <summary>A small button for a layout that isn't a place on the screen: Restore, or a display either side.</summary>
    Border Button(SnapLayout layout, string symbol)
        => Ui.SymbolButton(symbol, () => this.snap.Snap(layout), 12, Ui.Text, this.Tooltip(layout), Ui.Raised, new Thickness(8, 5));

    Grid Grid()
    {
        var grid = new Grid { ColumnSpacing = 6, RowSpacing = 6 };
        for (var c = 0; c < Columns; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        for (var r = 0; r < (Tiles.Count + Columns - 1) / Columns; r++)
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (var i = 0; i < Tiles.Count; i++)
            grid.Children.Add(this.Tile(Tiles[i]).At(row: i / Columns, column: i % Columns));
        return grid;
    }

    /// <summary>A layout's tile: a little screen with its part filled in, its name and shortcut in the tooltip.</summary>
    Border Tile(SnapLayout layout)
    {
        var drawing = Drawing.View(new LayoutDrawable(layout, Ui.Blue, Ui.Secondary), 40, 26);
        drawing.HorizontalOptions = LayoutOptions.Center;
        var tile = new Border
        {
            AutomationId = $"Snap {layout}",
            StrokeThickness = 0,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 10 },
            BackgroundColor = Ui.Raised,
            Padding = new Thickness(4, 8),
            Content = drawing
        };
        var name = this.Tooltip(layout);
        ToolTipProperties.SetText(tile, name);
        SemanticProperties.SetDescription(tile, name);
        return tile.Pressable(() => this.snap.Snap(layout));
    }

    /// <summary>A layout's name, with its shortcut while the shortcuts are on.</summary>
    string Tooltip(SnapLayout layout)
    {
        var name = SnapNames.Of(layout, this.names);
        return this.snap.KeysOn && this.snap.ShortcutFor(layout) is { } shortcut
            ? $"{name} ({KeyShortcuts.Label(shortcut, OperatingSystem.IsMacOS())})"
            : name;
    }

    /// <summary>Accessibility isn't allowed yet: why it's needed, and the way to allow it.</summary>
    View Warning()
    {
        var label = Ui.Label(this.l.NeedsAccess, 11, color: Ui.Secondary);
        label.LineBreakMode = LineBreakMode.WordWrap;
        label.MaxLines = 3;
        label.VerticalOptions = LayoutOptions.Center;
        var icon = Ui.Symbol("lock.fill", 12, Ui.Orange);
        icon.VerticalOptions = LayoutOptions.Center;
        return new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children =
            {
                icon.At(column: 0),
                label.At(column: 1),
                Ui.Chip(this.l.Allow, () =>
                {
                    this.snap.RequestTrust();
                    // The system says nothing when it's allowed: look again in a moment, and watch the shortcuts and drags then.
                    this.Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(3), () =>
                    {
                        this.snap.Follow();
                        this.host.Rebuild();
                    });
                }, selected: true).At(column: 2)
            }
        };
    }

    /// <summary>What a click does, and the way to Settings for the shortcuts and dragging.</summary>
    View Footer()
    {
        var hint = Ui.Label(this.snap.KeysOn || this.snap.WantsDrags ? this.l.Hint : this.l.HintSettings, 11, color: Ui.Secondary);
        hint.LineBreakMode = LineBreakMode.WordWrap;
        hint.MaxLines = 3;
        hint.VerticalOptions = LayoutOptions.Center;
        var gear = Ui.SymbolButton("gearshape.fill", () => this.host.OpenSettings(), 13, Ui.Secondary, this.l.Settings, Ui.Raised, new Thickness(7, 5));
        return new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { hint.At(column: 0), gear.At(column: 1) }
        };
    }
}

/// <summary>
/// A layout drawn small: a screen's outline with the part a window takes filled in (for Centre, a window of its own size
/// in the middle), worked out by the same arithmetic as the snap itself.
/// </summary>
sealed class LayoutDrawable(SnapLayout layout, Color fill, Color outline) : IDrawable
{
    public void Draw(ICanvas canvas, RectF rect)
    {
        var screen = new RectF(rect.X + 1, rect.Y + 1, rect.Width - 2, rect.Height - 2);
        canvas.StrokeColor = outline;
        canvas.StrokeSize = 1.2f;
        canvas.DrawRoundedRectangle(screen, 4);

        var inside = new Rect(screen.X + 2.5, screen.Y + 2.5, screen.Width - 5, screen.Height - 5);
        var size = layout == SnapLayout.Centre ? new Size(inside.Width * 0.55, inside.Height * 0.6) : inside.Size;
        if (SnapGeometry.Frame(layout, inside, 1.5, size) is not { } part)
            return;
        canvas.FillColor = fill;
        canvas.FillRoundedRectangle(part, 2d);
    }
}

using Microsoft.Maui.Controls.Shapes;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>Where files dragged over the notch can go.</summary>
public enum DropTargetKind
{
    Tray,
    /// <summary>The Converter tab.</summary>
    Convert,
    /// <summary>Trust the apps (see <see cref="Platform.IFileActions.RemoveQuarantineAsync"/>).</summary>
    Trust
}

/// <summary>A drag over the notch: which targets it's offered besides the tray.</summary>
/// <param name="Convert">The Converter tab is shown, so the files can go there.</param>
/// <param name="App">An app is in the drag, so it can be trusted.</param>
public sealed record TrayDrag(bool Convert, bool App);

/// <summary>The shelf: a drop target when empty, otherwise the files as tiles with their actions.</summary>
/// <remarks>
/// While files are being dragged in, targets slide in beside the tray's: Convert (the Converter tab) and,
/// for an app, one to trust it. The drop lands on the window as a whole, so the controller asks
/// <see cref="TargetAt"/> where it fell.
/// </remarks>
sealed class TrayTab : VerticalStackLayout
{
    const int Columns = 6;
    const int MaxShown = 12;
    const double DropHeight = 112;

    readonly List<(DropTargetKind Kind, Border Target, Color Tint)> targets = [];
    readonly TrayTabLocalized l;

    public TrayTab(FileTrayService tray, TrayTabLocalized l, TrayDrag? drag = null)
    {
        this.l = l;
        this.Spacing = 10;
        var files = tray.Files;

        if (tray.Notice is { } notice)
            this.Children.Add(this.Notice(tray, notice));

        if (drag is { Convert: true } or { App: true })
        {
            this.targets.Add((DropTargetKind.Tray, DropTarget("tray.and.arrow.down.fill", Ui.Teal, l.AddToTray, l.AddToTrayDetail), Ui.Teal));
            if (drag.Convert)
                this.targets.Add((DropTargetKind.Convert, DropTarget("arrow.triangle.2.circlepath", Ui.Purple, l.Convert, l.ConvertDetail), Ui.Purple));
            if (drag.App)
                this.targets.Add((DropTargetKind.Trust, DropTarget("checkmark.shield.fill", Ui.Green, l.RemoveQuarantine, l.RemoveQuarantineDetail), Ui.Green));

            var row = new Grid { ColumnSpacing = 10 };
            for (var i = 0; i < this.targets.Count; i++)
            {
                row.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
                row.Children.Add(this.targets[i].Target.At(column: i));
            }
            // The others slide in beside the tray's.
            foreach (var (_, target, _) in this.targets.Skip(1))
            {
                target.Opacity = 0;
                target.TranslationX = 40;
                target.Loaded += (_, _) =>
                {
                    _ = target.FadeToAsync(1, 220, Easing.CubicOut);
                    _ = target.TranslateToAsync(0, 0, 220, Easing.CubicOut);
                };
            }
            this.Children.Add(row);
            this.DragMoved(new Point(-1, -1));
            return;
        }

        if (files.Count == 0)
        {
            this.Children.Add(new Border
            {
                Stroke = Ui.Separator,
                StrokeThickness = 1.5,
                StrokeDashArray = [5, 4],
                StrokeShape = new RoundRectangle { CornerRadius = Ui.CardRadius },
                BackgroundColor = Ui.Surface.WithAlpha(0.5f),
                HeightRequest = DropHeight,
                Content = new VerticalStackLayout
                {
                    Spacing = 6,
                    VerticalOptions = LayoutOptions.Center,
                    Children =
                    {
                        Centre(Ui.Symbol("tray.and.arrow.down.fill", 24, Ui.Teal)),
                        Ui.Label(l.DropFiles, 13, bold: true).Centered(),
                        Ui.Label(tray.Actions.ShareName is { } share ? l.DropThenShareFormat(share) : l.DropThen, 11, color: Ui.Secondary).Centered()
                    }
                }
            });
            return;
        }

        var grid = new Grid { ColumnSpacing = 8, RowSpacing = 8 };
        for (var c = 0; c < Columns; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));

        var shown = files.Take(MaxShown).ToList();
        for (var i = 0; i < shown.Count; i++)
        {
            if (i % Columns == 0)
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            grid.Children.Add(this.Tile(tray, shown[i]).At(row: i / Columns, column: i % Columns));
        }
        this.Children.Add(grid);

        var buttons = new HorizontalStackLayout { Spacing = 6 };
        buttons.Children.Add(Ui.Chip(l.Copy, () => tray.Actions.Copy(tray.Files), selected: true, symbol: "doc.on.doc.fill"));
        if (tray.Actions.ShareName is { } shareName)
            buttons.Children.Add(Ui.Chip(shareName, () => tray.Actions.Share(tray.Files), symbol: tray.Actions.ShareSymbol));
        buttons.Children.Add(Ui.Chip(l.Reveal, () => tray.Actions.Reveal(tray.Files), symbol: "folder.fill"));
        buttons.Children.Add(Ui.Chip(l.Clear, tray.Clear, tint: Ui.Red, symbol: "trash.fill"));

        var count = files.Count == 1 ? l.OneFile : l.FilesFormat(files.Count);
        var actions = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children =
            {
                Ui.Label(files.Count > MaxShown ? l.NotShownFormat(count, files.Count - MaxShown) : count, 11, color: Ui.Secondary).At(column: 0),
                buttons.At(column: 1)
            }
        };
        this.Children.Add(actions);
    }

    /// <summary>The target at <paramref name="point"/> in the window: the tray's when it's over none.</summary>
    public DropTargetKind TargetAt(Point point)
    {
        var over = this.targets.Where(t => WindowBounds(t.Target).Contains(point)).Select(t => (DropTargetKind?)t.Kind).FirstOrDefault();
        return over ?? DropTargetKind.Tray;
    }

    /// <summary>Lights up the target the drag is over.</summary>
    public void DragMoved(Point point)
    {
        var over = this.TargetAt(point);
        foreach (var (kind, target, tint) in this.targets)
            Light(target, tint, kind == over);
    }

    static void Light(Border target, Color tint, bool on)
    {
        target.Stroke = on ? tint : Ui.Separator;
        target.BackgroundColor = on ? tint.WithAlpha(0.14f) : Ui.Surface.WithAlpha(0.5f);
    }

    /// <summary>Where a view is in its window: its bounds offset by every parent's, up to the page.</summary>
    static Rect WindowBounds(VisualElement view)
    {
        double x = 0, y = 0;
        for (Element? e = view; e is VisualElement v and not Page; e = e.Parent)
        {
            x += v.X + v.TranslationX;
            y += v.Y + v.TranslationY;
        }
        return new Rect(x, y, view.Width, view.Height);
    }

    static Border DropTarget(string symbol, Color tint, string title, string detail)
    {
        var target = new Border
        {
            Stroke = Ui.Separator,
            StrokeThickness = 1.5,
            StrokeDashArray = [5, 4],
            StrokeShape = new RoundRectangle { CornerRadius = Ui.CardRadius },
            BackgroundColor = Ui.Surface.WithAlpha(0.5f),
            HeightRequest = DropHeight,
            Content = new VerticalStackLayout
            {
                Spacing = 6,
                VerticalOptions = LayoutOptions.Center,
                Children =
                {
                    Centre(Ui.Symbol(symbol, 24, tint)),
                    Ui.Label(title, 13, bold: true).Centered(),
                    Ui.Label(detail, 11, color: Ui.Secondary).Centered()
                }
            }
        };
        return target;
    }

    View Notice(FileTrayService tray, TrayNotice notice)
    {
        var (symbol, tint) = notice switch
        {
            { Working: true } => ("hourglass", Ui.Secondary),
            { Failed: true } => ("exclamationmark.triangle.fill", Ui.Orange),
            _ => ("checkmark.shield.fill", Ui.Green)
        };
        var message = Ui.Label(notice.Message, 12);
        message.MaxLines = 2;
        message.LineBreakMode = LineBreakMode.WordWrap;

        return Ui.Card(new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children =
            {
                Ui.Symbol(symbol, 13, tint).CenteredVertically().At(column: 0),
                message.At(column: 1),
                Ui.SymbolButton("xmark", tray.DismissNotice, 10, Ui.Tertiary, this.l.Dismiss, padding: new Thickness(3)).CenteredVertically().At(column: 2)
            }
        }, new Thickness(10, 8));
    }

    static View Centre(View view)
    {
        view.HorizontalOptions = LayoutOptions.Center;
        return view;
    }

    View Tile(FileTrayService tray, string path)
    {
        var icon = Ui.Platform.FileIcon(path, 64);
        var image = new Image
        {
            Source = icon == null ? null : ImageSource.FromStream(() => new MemoryStream(icon)),
            WidthRequest = 40,
            HeightRequest = 40,
            Aspect = Aspect.AspectFit,
            HorizontalOptions = LayoutOptions.Center
        };
        image.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(() => tray.Actions.Open(path)) });

        var name = Ui.Label(System.IO.Path.GetFileName(path), 10, color: Ui.Secondary, width: 60);
        name.HorizontalOptions = LayoutOptions.Center;
        name.HorizontalTextAlignment = TextAlignment.Center;
        name.LineBreakMode = LineBreakMode.MiddleTruncation;

        var actions = new HorizontalStackLayout
        {
            Spacing = 0,
            HorizontalOptions = LayoutOptions.Center,
            Children =
            {
                Ui.SymbolButton("doc.on.doc", () => tray.Actions.Copy([path]), 10, Ui.Secondary, this.l.Copy, padding: new Thickness(3)),
                Ui.SymbolButton("magnifyingglass", () => tray.Actions.Reveal([path]), 10, Ui.Secondary, this.l.RevealInFormat(tray.Actions.FileManagerName), padding: new Thickness(3)),
                Ui.SymbolButton("xmark", () => tray.Remove(path), 10, Ui.Tertiary, this.l.Remove, padding: new Thickness(3))
            }
        };

        var tile = Ui.Card(new VerticalStackLayout { Spacing = 3, Children = { image, name, actions } }, new Thickness(4, 8, 4, 4), radius: 12);
        FlyoutBase.SetContextFlyout(tile, this.Menu(tray, path));
        return tile;
    }

    /// <summary>The tile's right-click menu: its buttons, and more that have no room on it.</summary>
    MenuFlyout Menu(FileTrayService tray, string path)
    {
        static MenuFlyoutItem Item(string text, Action clicked)
            => new() { Text = text, Command = new Command(clicked) };

        var actions = tray.Actions;
        var menu = new MenuFlyout
        {
            Item(this.l.Open, () => actions.Open(path)),
            Item(this.l.Copy, () => actions.Copy([path])),
            Item(this.l.RevealInFormat(actions.FileManagerName), () => actions.Reveal([path]))
        };
        if (actions.ShareName is { } share)
            menu.Add(Item(share, () => actions.Share([path])));
        if (actions.CanRemoveQuarantine(path))
        {
            menu.Add(new MenuFlyoutSeparator());
            menu.Add(Item(this.l.RemoveQuarantineFlags, () => _ = tray.RemoveQuarantineAsync(path)));
        }
        menu.Add(new MenuFlyoutSeparator());
        menu.Add(Item(this.l.RemoveFromTray,
 () => tray.Remove(path)));
        return menu;
    }
}

using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// Every status item in the menu bar, by which side of the dividers it's on, each as it looks there: a click opens it, the
/// hidden ones too (shown for it, and hidden again later). Above them, buttons to show the hidden items or everything.
/// Asks for Accessibility, and to turn the dividers on, until both are.
/// </summary>
sealed class MenuBarTab : VerticalStackLayout
{
    const int Columns = 7;
    const double PictureHeight = 20;
    const double TileWidth = 64;

    readonly MenuBarService menuBar;
    readonly MenuBarSettings settings;
    readonly INotches notches;
    readonly MenuBarTabLocalized l;

    public MenuBarTab(MenuBarService menuBar, MenuBarSettings settings, INotches notches, MenuBarTabLocalized l)
    {
        this.menuBar = menuBar;
        this.settings = settings;
        this.notches = notches;
        this.l = l;
        this.Spacing = 10;

        if (!menuBar.IsTrusted)
        {
            this.Children.Add(TabParts.Empty("menubar.rectangle", Ui.Teal, l.Title, l.NeedsAccessibility, l.Allow, () =>
            {
                menuBar.RequestTrust();
                menuBar.Follow();
            }));
            return;
        }
        if (!menuBar.IsOn && !menuBar.IsOnPlate)
        {
            this.Children.Add(TabParts.Empty("menubar.rectangle", Ui.Teal, l.Title, l.TurnOnText, l.TurnOn, () =>
            {
                settings.MenuBarEnabled = true;
                menuBar.Follow();
            }));
            return;
        }

        // Nothing to show or hide without the dividers.
        if (menuBar.IsOn)
            this.Children.Add(this.Header());
        var items = menuBar.Items;
        this.AddSection(l.Hidden, items.Where(i => i.Section == MenuBarSection.Hidden).ToList());
        this.AddSection(l.AlwaysHidden, items.Where(i => i.Section == MenuBarSection.AlwaysHidden).ToList());
        this.AddSection(l.Shown, items.Where(i => i.Section == MenuBarSection.Shown).ToList());
        if (menuBar.IsOn && items.All(i => i.Section == MenuBarSection.Shown))
            this.Children.Add(TabParts.Message(l.HowToHide));
    }

    View Header()
    {
        var reveal = this.menuBar.Reveal;
        var strip = new HorizontalStackLayout
        {
            Spacing = 6,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                Ui.Chip(this.l.ShowHidden, this.menuBar.Toggle, reveal != MenuBarReveal.None, symbol: "eye"),
                Ui.Chip(this.l.ShowAll, this.menuBar.ToggleAll, reveal == MenuBarReveal.All, symbol: "eye.trianglebadge.exclamationmark")
            }
        };
        var gear = Ui.SymbolButton("gearshape.fill", () => this.notches.OpenSettings(MenuBarService.TabId), 13, Ui.Secondary, this.l.Settings, Ui.Raised, new Thickness(7, 5));
        return new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { strip.At(column: 0), gear.At(column: 1) }
        };
    }

    void AddSection(string title, IReadOnlyList<MenuBarExtra> items)
    {
        if (items.Count == 0)
            return;
        var grid = new Grid { ColumnSpacing = 4, RowSpacing = 6 };
        for (var c = 0; c < Columns; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        var rows = (items.Count + Columns - 1) / Columns;
        for (var r = 0; r < rows; r++)
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (var i = 0; i < items.Count; i++)
            grid.Children.Add(this.Tile(items[i]).At(row: i / Columns, column: i % Columns));

        this.Children.Add(Ui.Caption(title));
        this.Children.Add(Ui.Card(grid, new Thickness(8)));
    }

    /// <summary>A picture's width at <see cref="PictureHeight"/>, from its PNG header; a square when it can't be read.</summary>
    static double PictureWidth(byte[] png)
    {
        if (png.Length < 24)
            return PictureHeight;
        var width = (png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19];
        var height = (png[20] << 24) | (png[21] << 16) | (png[22] << 8) | png[23];
        return height <= 0 ? PictureHeight : Math.Min(TileWidth - 8, PictureHeight * width / height);
    }

    View Tile(MenuBarExtra item)
    {
        var picture = item.Picture is { } png
            ? new Image
            {
                Source = TabParts.FromBytes(png),
                HeightRequest = PictureHeight,
                // Sized from the picture itself: the AppKit head lays an image out at no width without one.
                WidthRequest = PictureWidth(png),
                Aspect = Aspect.AspectFit
            }
            : (View)Ui.Symbol("questionmark.square.dashed", PictureHeight * 0.8, Ui.Tertiary);
        picture.HorizontalOptions = LayoutOptions.Center;

        var missing = item.Id == this.menuBar.Missing;
        var name = Ui.Label(missing ? this.l.NoRoom : item.Label ?? item.AppName, 10, color: missing ? Ui.Orange : Ui.Secondary, width: TileWidth - 4);
        name.HorizontalTextAlignment = TextAlignment.Center;
        name.LineBreakMode = LineBreakMode.TailTruncation;
        name.MaxLines = 1;

        var tile = new Border
        {
            StrokeThickness = 0,
            BackgroundColor = Colors.Transparent,
            Padding = new Thickness(2, 4),
            // An item that's hidden reads fainter, as it's not in the menu bar now.
            Opacity = item.IsOnScreen ? 1 : 0.75,
            Content = new VerticalStackLayout { Spacing = 3, Children = { picture, name } }
        };
        var description = item.Label is { } label && label != item.AppName ? $"{item.AppName}: {label}" : item.AppName;
        SemanticProperties.SetDescription(tile, description);
        ToolTipProperties.SetText(tile, description);
        tile.AutomationId = $"MenuBarExtra {item.Id}";
        return tile.Pressable(() => _ = this.menuBar.OpenAsync(item.Id));
    }
}

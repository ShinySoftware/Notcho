using Microsoft.Maui.Controls.Shapes;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// All tabs: every tab that can be opened, as a tile in its group (see <see cref="NotchTabInfo.Groups"/>).
/// Click a tile to open the tab; its star puts it on the strip or takes it off. Opened from the button at
/// the end of the strip, so a strip of favourites never has to hold everything.
/// </summary>
/// <remarks>A star changes the settings, and the panel is built again from them: nothing here is redrawn in place.</remarks>
sealed class AllTabsView : VerticalStackLayout
{
    const int Columns = 7;
    const double TileHeight = 54;

    readonly AllTabsViewLocalized l;

    public AllTabsView(IReadOnlyList<NotchTabInfo> usable, IReadOnlyList<string> strip, Action<NotchTab> open, Action<NotchTab> toggle, AllTabsViewLocalized l)
    {
        this.l = l;
        this.Spacing = 9;
        var full = strip.Count >= AppSettings.MaxStripTabs;

        var hint = Ui.Label(l.Hint, 11, color: Ui.Secondary);
        var count = Ui.Label(full ? l.StripFullFormat(strip.Count, AppSettings.MaxStripTabs) : l.OnTheStripFormat(strip.Count, AppSettings.MaxStripTabs), 11, bold: true, color: full ? Ui.Orange : Ui.Secondary);
        count.HorizontalTextAlignment = TextAlignment.End;
        this.Children.Add(new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { hint.At(column: 0), count.At(column: 1) }
        });

        // Each group in its order; a tab no group names (one added later) goes in the last.
        var grouped = NotchTabInfo.Groups.SelectMany(g => g.Tabs).ToHashSet();
        var groups = NotchTabInfo.Groups
            .Select((g, i) => (g.Name, Tabs: usable
                .Where(t => g.Tabs.Contains(t.Tab) || (i == NotchTabInfo.Groups.Count - 1 && !grouped.Contains(t.Tab)))
                .OrderBy(t => g.Tabs.Contains(t.Tab) ? g.Tabs.ToList().IndexOf(t.Tab) : int.MaxValue)
                .ToList()))
            .Where(g => g.Tabs.Count > 0);

        foreach (var (name, tabs) in groups)
        {
            var heading = Ui.Label(name.ToUpper(), 9, bold: true, color: Ui.Secondary);
            var grid = new Grid { ColumnSpacing = 6, RowSpacing = 6 };
            for (var c = 0; c < Columns; c++)
                grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            for (var i = 0; i < tabs.Count; i++)
            {
                if (i % Columns == 0)
                    grid.RowDefinitions.Add(new RowDefinition(TileHeight));
                var on = strip.Contains(tabs[i].Tab.ToString());
                grid.Children.Add(this.Tile(tabs[i], on, full, open, toggle).At(row: i / Columns, column: i % Columns));
            }
            this.Children.Add(new VerticalStackLayout { Spacing = 4, Children = { heading, grid } });
        }
    }

    /// <summary>A tab's tile: its symbol and name, and in the corner a star, filled while it's on the strip.</summary>
    View Tile(NotchTabInfo info, bool on, bool full, Action<NotchTab> open, Action<NotchTab> toggle)
    {
        var tab = info.Tab;
        var symbol = Ui.Symbol(info.Symbol, 17, on ? Ui.Text : Ui.Secondary);
        symbol.HorizontalOptions = LayoutOptions.Center;
        var name = Ui.Label(info.Name, 10, color: Ui.Text).Centered();
        name.LineBreakMode = LineBreakMode.TailTruncation;
        var tile = new Border
        {
            AutomationId = $"all-{tab}",
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            // Favourites stand out: a lighter tile, a white symbol and a filled star.
            BackgroundColor = on ? Ui.Raised : Ui.Surface,
            Padding = new Thickness(4, 8, 4, 6),
            Content = new VerticalStackLayout { Spacing = 5, VerticalOptions = LayoutOptions.Center, Children = { symbol, name } }
        }.Pressable(() => open(tab));
        SemanticProperties.SetDescription(tile, this.l.OpenFormat(info.Name));

        // Off the strip and the strip's full: the star can't add it, so it's dimmed.
        var canAdd = on || !full;
        var star = Ui.SymbolButton(on ? "star.fill" : "star", () => toggle(tab), 10, on ? Ui.Yellow : Ui.Tertiary,
            on ? this.l.TakeOffFormat(info.Name) : this.l.PutOnFormat(info.Name), padding: new Thickness(4));
        star.HorizontalOptions = LayoutOptions.End;
        star.VerticalOptions = LayoutOptions.Start;
        if (!canAdd)
        {
            star.Opacity = 0.3;
            star.InputTransparent = true;
        }
        return new Grid { Children = { tile, star } };
    }
}

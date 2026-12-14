using Microsoft.Maui.Controls.Shapes;
using Shiny.Maui.Controls.QuickEntry;
using Notcho.Services;
using Notcho.Chips;

namespace Notcho.Views;

/// <summary>
/// All tabs: every tab that can be opened, as a tile in its group (see <see cref="TabGroup"/>).
/// Click a tile to open the tab; its star puts it on the strip or takes it off. Opened from the button at
/// the end of the strip, so a strip of favourites never has to hold everything.
/// </summary>
/// <remarks>
/// A star changes the settings, and the panel is built again from them: nothing here is redrawn in place, except the
/// search, which shows and hides tiles made up front (the AppKit head never realises views added to one on screen).
/// </remarks>
sealed class AllTabsView : VerticalStackLayout, IDisposable
{
    const int Columns = 7;
    const double TileHeight = 54;

    /// <summary>What's typed in the search: kept while a star builds the panel again, cleared once a tab is opened.</summary>
    static string query = "";

    /// <summary>The search changed: typed in the panel, or in the entry popup where the panel can't take the keyboard.</summary>
    static event Action? QueryChanged;

    static void Search(string text)
    {
        query = text;
        QueryChanged?.Invoke();
    }

    readonly AllTabsViewLocalized l;
    readonly IQuickEntryService? quickEntry;
    /// <summary>The search field in the panel, where it can take the keyboard; null where the popup is typed in instead.</summary>
    readonly Entry? search;
    readonly Action apply;

    /// <param name="keywordsOf">The other words a tab is found by (see <see cref="TabOptions.Keywords"/>), by its id.</param>
    /// <param name="quickEntry">The entry popup, for the search where the panel can't take the keyboard (Windows, Linux).</param>
    public AllTabsView(IReadOnlyList<NotchTabInfo> usable, IReadOnlyList<string> strip, Action<string> open, Action<string> toggle, Func<string, string> keywordsOf, IQuickEntryService? quickEntry, AllTabsViewLocalized l)
    {
        this.l = l;
        this.quickEntry = quickEntry;
        this.Spacing = 9;
        var full = strip.Count >= AppSettings.MaxStripTabs;
        // Opening a tab ends the search: the next All tabs starts on the groups again.
        void Open(string tab)
        {
            query = "";
            quickEntry?.Hide();
            open(tab);
        }

        var hint = Ui.Label(l.Hint, 11, color: Ui.Secondary);
        hint.VerticalOptions = LayoutOptions.Center;
        var count = Ui.Label(full ? l.StripFullFormat(strip.Count, AppSettings.MaxStripTabs) : l.OnTheStripFormat(strip.Count, AppSettings.MaxStripTabs), 11, bold: true, color: full ? Ui.Orange : Ui.Secondary);
        count.HorizontalTextAlignment = TextAlignment.End;
        count.VerticalOptions = LayoutOptions.Center;
        var firstResult = () => SettingsSearch.Find(this.Entries, query.Trim()).FirstOrDefault()?.Page;
        View searchView = Ui.Platform.CanTypeInPanel
            ? this.search = this.SearchField(firstResult, Open)
            : Ui.Chip(l.Search, () => this.ShowSearchPopup(firstResult, Open), symbol: "magnifyingglass");
        searchView.HorizontalOptions = LayoutOptions.Start;
        this.Children.Add(new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            ColumnSpacing = 10,
            Children = { searchView.At(column: 0), hint.At(column: 1), count.At(column: 2) }
        });

        // Each group in its order, each tab in its place in the group.
        var groups = Enum.GetValues<TabGroup>()
            .Select(g => (Name: HostTabs.GroupName(g), Tabs: usable.Where(t => t.Group == g).OrderBy(t => t.GroupOrder).ToList()))
            .Where(g => g.Tabs.Count > 0)
            .ToList();

        // One tile per tab, in one grid with the groups' headings: the search shows and moves these same tiles rather
        // than a second set. Two sets built every tile, star and hover twice each time All tabs opened, all before the
        // panel could show anything, which held up the click on the strip long enough to feel like it had missed.
        var board = new Grid { ColumnSpacing = 6, RowSpacing = 6 };
        for (var c = 0; c < Columns; c++)
            board.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        var sections = new List<(Label Heading, List<(string Id, View Tile)> Tiles)>();
        foreach (var (name, tabs) in groups)
        {
            var heading = Ui.Label(name.ToUpper(), 9, bold: true, color: Ui.Secondary);
            // The room above a group and a heading's closeness to its tiles, as when each group had a stack of its own.
            heading.Margin = new Thickness(0, sections.Count == 0 ? 0 : 3, 0, -2);
            board.Children.Add(heading.At(columnSpan: Columns));
            var tiles = tabs.Select(t => (t.Id, this.Tile(t, strip.Contains(t.Id), full, Open, toggle))).ToList();
            tiles.ForEach(t => board.Children.Add(t.Item2));
            sections.Add((heading, tiles));
        }
        var nothingFound = Ui.Label(l.NothingFound, 11, color: Ui.Secondary);
        board.Children.Add(nothingFound.At(columnSpan: Columns));
        this.Children.Add(board);

        this.Entries = groups.SelectMany(g => g.Tabs).Select(t => new SettingsSearchEntry(t.Name, t.Id, keywordsOf(t.Id))).ToList();

        // The groups under their headings, or only the tiles found, in the same order, row after row. Only the grid's
        // rows and the tiles' places change, never its children: the AppKit head never realises views added on screen.
        void Apply()
        {
            var searching = SettingsSearch.IsSearch(query);
            var found = SettingsSearch.Find(this.Entries, query.Trim()).Select(e => e.Page).ToHashSet();
            board.RowDefinitions.Clear();
            var column = Columns;

            int NewRow(GridLength height)
            {
                board.RowDefinitions.Add(new RowDefinition(height));
                return board.RowDefinitions.Count - 1;
            }

            foreach (var (heading, tiles) in sections)
            {
                heading.IsVisible = !searching;
                if (!searching)
                {
                    Grid.SetRow(heading, NewRow(GridLength.Auto));
                    column = Columns;
                }
                foreach (var (id, tile) in tiles)
                {
                    tile.IsVisible = !searching || found.Contains(id);
                    if (tile.IsVisible)
                    {
                        if (column == Columns)
                        {
                            NewRow(new GridLength(TileHeight));
                            column = 0;
                        }
                        Grid.SetRow(tile, board.RowDefinitions.Count - 1);
                        Grid.SetColumn(tile, column++);
                    }
                }
            }

            nothingFound.IsVisible = searching && found.Count == 0;
            if (nothingFound.IsVisible)
                Grid.SetRow(nothingFound, NewRow(GridLength.Auto));
        }
        this.apply = Apply;
        QueryChanged += this.apply;
        Apply();
    }

    /// <summary>What the search can find: every tab here, by its name and keywords.</summary>
    IReadOnlyList<SettingsSearchEntry> Entries { get; } = [];

    /// <summary>
    /// The search field. The notch takes the keyboard only while a text box asks (see <see cref="Notcho.Platform.IPlatformUi.AllowTyping"/>),
    /// so this one asks while it's showing, and gives it back when it goes.
    /// </summary>
    Entry SearchField(Func<string?> firstResult, Action<string> open)
    {
        var entry = this.NewSearchEntry(firstResult, open);
        entry.WidthRequest = 220;
        entry.Loaded += (_, _) => Ui.Platform.AllowTyping(entry, true, entry.Unfocus);
        entry.Unloaded += (_, _) => Ui.Platform.AllowTyping(entry, false);
        return entry;
    }

    /// <summary>Where the panel can't take the keyboard: the search typed in the entry popup, the tiles here following it.</summary>
    void ShowSearchPopup(Func<string?> firstResult, Action<string> open)
    {
        if (this.quickEntry is not { } popup)
            return;
        EntryWindow.Show(popup, 420, () => new VerticalStackLayout
        {
            Padding = 16,
            Children = { this.NewSearchEntry(firstResult, open) }
        });
    }

    /// <summary>A search field: each change filters the tiles, and Return opens the first one found.</summary>
    Entry NewSearchEntry(Func<string?> firstResult, Action<string> open)
    {
        var entry = new Entry
        {
            AutomationId = "all-tabs-search",
            Text = query,
            Placeholder = this.l.SearchPlaceholder,
            FontSize = 12,
            TextColor = Ui.Text,
            PlaceholderColor = Ui.Tertiary,
            ClearButtonVisibility = ClearButtonVisibility.WhileEditing,
            ReturnType = ReturnType.Search
        };
        entry.TextChanged += (_, e) => Search(e.NewTextValue ?? "");
        entry.Completed += (_, _) =>
        {
            var first = firstResult();
            if (first != null)
                open(first);
        };
        return entry;
    }

    /// <summary>As on Unloaded: the panel lets go of the keyboard when this is swapped out, and stops following the search.</summary>
    public void Dispose()
    {
        QueryChanged -= this.apply;
        if (this.search != null)
            Ui.Platform.AllowTyping(this.search, false);
    }

    /// <summary>A tab's tile: its symbol and name, and in the corner a star, filled while it's on the strip.</summary>
    View Tile(NotchTabInfo info, bool on, bool full, Action<string> open, Action<string> toggle)
    {
        var tab = info.Id;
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

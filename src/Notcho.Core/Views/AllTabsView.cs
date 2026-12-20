using Microsoft.Maui.Controls.Shapes;
using Shiny.Maui.Controls.QuickEntry;
using Notcho.Services;
using Notcho.Chips;

namespace Notcho.Views;

/// <summary>
/// All tabs: every tab that can be opened, as a tile in its group (see <see cref="TabGroup"/>).
/// Click a tile to open the tab; its star puts it on the strip or takes it off. Opened from the button at
/// the end of the strip, so a strip of favourites never has to hold everything. Above the groups, Recently used
/// holds the last few tabs opened (see <see cref="RecentTabList"/>), so the way back to one is a click, not a hunt;
/// it's left out while there are none, and while searching, where the groups' own tiles are found instead.
/// </summary>
/// <remarks>
/// A star changes the settings, and the tiles are restyled in place from them (<see cref="ShowStrip"/>) while the
/// panel swaps only its strip: building the whole panel again for every star was slow enough to make stars feel hard
/// to click. The search shows and hides the same tiles. Nothing is added once it's on screen: the AppKit head never
/// realises views added to one that is.
/// <para>
/// The tiles scroll, at most <see cref="BoardHeight"/> tall until the panel is dragged taller (see
/// <see cref="GrowingList"/>): with every tab there are more rows than the notch's window has room for on a laptop,
/// and the panel's bottom (the controls, the strip and the last rows) was cut off.
/// </para>
/// </remarks>
sealed class AllTabsView : VerticalStackLayout, IDisposable
{
    const int Columns = 7;
    const double TileHeight = 54;
    /// <summary>
    /// As tall as the tiles are until the panel is dragged taller: what's left of the notch's tallest window on a
    /// small display once the neck, the search, the controls, the strip and the handle have theirs.
    /// </summary>
    const double BoardHeight = 420;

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
    /// <summary>Each tile's parts that say whether it's on the strip, restyled when the strip changes.</summary>
    readonly List<TileParts> parts = [];
    /// <summary>How many are on the strip, of how many it holds.</summary>
    readonly Label count;

    /// <summary>A tile, its symbol and its star: what changes when the tab goes on or off the strip.</summary>
    sealed record TileParts(NotchTabInfo Info, Border Tile, Image Symbol, Border Star);

    /// <param name="leftOut">The tabs of widgets the top plate had no room for, above everything else.</param>
    /// <param name="recent">The tabs opened lately that can be opened here, most recent first (see <see cref="RecentTabList.Showing"/>).</param>
    /// <param name="keywordsOf">The other words a tab is found by (see <see cref="TabOptions.Keywords"/>), by its id.</param>
    /// <param name="quickEntry">The entry popup, for the search where the panel can't take the keyboard (Windows, Linux).</param>
    public AllTabsView(IReadOnlyList<NotchTabInfo> usable, IReadOnlyList<string> strip, IReadOnlyList<NotchTabInfo> leftOut, IReadOnlyList<NotchTabInfo> recent, Action<string> open, Action<string> toggle, Func<string, string> keywordsOf, IQuickEntryService? quickEntry, AllTabsViewLocalized l)
    {
        this.l = l;
        this.quickEntry = quickEntry;
        this.Spacing = 9;
        // Opening a tab ends the search: the next All tabs starts on the groups again.
        void Open(string tab)
        {
            query = "";
            quickEntry?.Hide();
            open(tab);
        }

        var hint = Ui.Label(l.Hint, 11, color: Ui.Secondary);
        hint.VerticalOptions = LayoutOptions.Center;
        var count = this.count = Ui.Label("", 11, bold: true);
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
        // Recently used first, then the groups. A recent tab's tile is a second one for the same tab, so the search,
        // which finds the groups' tiles, leaves this section out (Recent).
        var sections = new List<(Label Heading, List<(string Id, View Tile)> Tiles, bool Recent)>();
        // So are those the top plate had no room for.
        var shown = groups.Select(g => (g.Name, g.Tabs, Section: "all")).ToList();
        if (recent.Count > 0)
            shown.Insert(0, (l.RecentlyUsed, recent.ToList(), "recent"));
        if (leftOut.Count > 0)
            shown.Insert(0, (l.LeftOut, leftOut.ToList(), "left-out"));
        foreach (var (name, tabs, section) in shown)
        {
            var heading = Ui.Label(name.ToUpper(), 9, bold: true, color: Ui.Secondary);
            // The room above a group and a heading's closeness to its tiles, as when each group had a stack of its own.
            heading.Margin = new Thickness(0, sections.Count == 0 ? 0 : 3, 0, -2);
            board.Children.Add(heading.At(columnSpan: Columns));
            var tiles = tabs.Select(t => (t.Id, this.Tile(t, Open, toggle, section))).ToList();
            tiles.ForEach(t => board.Children.Add(t.Item2));
            sections.Add((heading, tiles, section != "all"));
        }
        var nothingFound = Ui.Label(l.NothingFound, 11, color: Ui.Secondary);
        board.Children.Add(nothingFound.At(columnSpan: Columns));
        var scroll = new ScrollView { Content = board };
        this.Children.Add(scroll);
        // How much taller than its own size the panel has made it (see GrowingList).
        var extra = 0.0;
        double Natural() => Math.Ceiling(board.Measure(scroll.Width > 0 ? scroll.Width : Ui.ContentWidth, Double.PositiveInfinity).Height);
        // No taller than the tiles showing, so a search that finds a few doesn't leave the room the rest took.
        // There's always a row, so nothing at all is the board not being able to say yet: swapped into an open popout, it's
        // loaded before its tiles are. It's the usual height until then.
        void Fit()
        {
            var natural = Natural();
            scroll.HeightRequest = natural > 0 ? Math.Min(natural, BoardHeight + extra) : BoardHeight + extra;
        }
        // Measured again once on screen, where the headings' labels can say how tall they are.
        scroll.Loaded += (_, _) =>
        {
            Fit();
            scroll.Dispatcher.Dispatch(Fit);
        };
        GrowingList.Attach(this, () => Natural() - BoardHeight, more =>
        {
            extra = more;
            Fit();
            return more;
        });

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

            foreach (var (heading, tiles, isRecent) in sections)
            {
                heading.IsVisible = !searching;
                if (!searching)
                {
                    Grid.SetRow(heading, NewRow(GridLength.Auto));
                    column = Columns;
                }
                foreach (var (id, tile) in tiles)
                {
                    tile.IsVisible = !searching || (!isRecent && found.Contains(id));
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
            Fit();
        }
        this.apply = Apply;
        QueryChanged += this.apply;
        Apply();
        this.ShowStrip(strip);
    }

    /// <summary>
    /// The strip as it is now, shown in place: each favourite's lighter tile, white symbol and filled star, the stars
    /// that can't add a tab while the strip is full dimmed, and the count.
    /// </summary>
    public void ShowStrip(IReadOnlyList<string> strip)
    {
        var full = strip.Count >= AppSettings.MaxStripTabs;
        this.count.Text = full ? this.l.StripFullFormat(strip.Count, AppSettings.MaxStripTabs) : this.l.OnTheStripFormat(strip.Count, AppSettings.MaxStripTabs);
        this.count.TextColor = full ? Ui.Orange : Ui.Secondary;
        foreach (var part in this.parts)
        {
            var on = strip.Contains(part.Info.Id);
            // Favourites stand out: a lighter tile, a white symbol and a filled star.
            part.Tile.BackgroundColor = on ? Ui.Raised : Ui.Surface;
            part.Symbol.SetSymbol(part.Info.Symbol, 17, on ? Ui.Text : Ui.Secondary);
            part.Star.SetSymbol(on ? "star.fill" : "star", 10, on ? Ui.Yellow : Ui.Tertiary);
            var hint = on ? this.l.TakeOffFormat(part.Info.Name) : this.l.PutOnFormat(part.Info.Name);
            SemanticProperties.SetDescription(part.Star, hint);
            ToolTipProperties.SetText(part.Star, hint);
            // Off the strip and the strip's full: the star can't add it, so it's dimmed.
            var canAdd = on || !full;
            part.Star.Opacity = canAdd ? 1 : 0.3;
            part.Star.InputTransparent = !canAdd;
        }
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

    /// <summary>
    /// Where the panel can't take the keyboard: the search typed in the entry popup, the tiles here following it. It's
    /// the prompt card every other popup uses: the popup's window is clear, so a bare field floated over the tiles
    /// with them showing through it.
    /// </summary>
    void ShowSearchPopup(Func<string?> firstResult, Action<string> open)
    {
        if (this.quickEntry is not { } popup)
            return;
        EntryWindow.Show(popup, 420, () => this.SearchPrompt(firstResult, open));
    }

    /// <summary>The popup's search: each change filters the tiles, and Return opens the first one found.</summary>
    PromptView SearchPrompt(Func<string?> firstResult, Action<string> open)
    {
        var prompt = new PromptView
        {
            AutomationId = "all-tabs-search",
            Text = query,
            Placeholder = this.l.SearchPlaceholder,
            IconContent = Ui.Symbol("magnifyingglass", 16, Ui.Secondary),
            ShowMicrophone = false,
            AccentColor = Ui.Blue,
            SurfaceColor = Ui.Surface,
            TextColor = Ui.Text,
            PlaceholderColor = Ui.Tertiary
        };
        prompt.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PromptView.Text))
                Search(prompt.Text ?? "");
        };
        prompt.Submitted += (_, _) =>
        {
            var first = firstResult();
            if (first != null)
                open(first);
        };
        return prompt;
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

    /// <summary>
    /// A tab's tile: its symbol and name, and in the corner a star, filled while it's on the strip. How it looks for
    /// the strip is <see cref="ShowStrip"/>'s.
    /// </summary>
    /// <param name="section">Where the tile is, for its automation id: "all" in its group, "recent" in Recently used, "left-out" with those the plate had no room for.</param>
    View Tile(NotchTabInfo info, Action<string> open, Action<string> toggle, string section)
    {
        var tab = info.Id;
        var symbol = Ui.Symbol(info.Symbol, 17, Ui.Secondary);
        symbol.HorizontalOptions = LayoutOptions.Center;
        var name = Ui.Label(info.Name, 10, color: Ui.Text).Centered();
        name.LineBreakMode = LineBreakMode.TailTruncation;
        var tile = new Border
        {
            AutomationId = $"{section}-{tab}",
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            BackgroundColor = Ui.Surface,
            Padding = new Thickness(4, 8, 4, 6),
            Content = new VerticalStackLayout { Spacing = 5, VerticalOptions = LayoutOptions.Center, Children = { symbol, name } }
        }.Pressable(() => open(tab));
        SemanticProperties.SetDescription(tile, this.l.OpenFormat(info.Name));

        var star = Ui.SymbolButton("star", () => toggle(tab), 10, Ui.Tertiary, this.l.PutOnFormat(info.Name), padding: new Thickness(4));
        star.HorizontalOptions = LayoutOptions.End;
        star.VerticalOptions = LayoutOptions.Start;
        this.parts.Add(new TileParts(info, tile, symbol, star));
        return new Grid { Children = { tile, star } };
    }
}

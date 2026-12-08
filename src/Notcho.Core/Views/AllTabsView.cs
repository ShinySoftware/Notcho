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
        var firstResult = () => SettingsSearch.Find(this.Entries, query).FirstOrDefault()?.Page;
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
                var on = strip.Contains(tabs[i].Id);
                grid.Children.Add(this.Tile(tabs[i], on, full, Open, toggle).At(row: i / Columns, column: i % Columns));
            }
            this.Children.Add(new VerticalStackLayout { Spacing = 4, Children = { heading, grid } });
        }

        // The search's results: every tab's tile again, in the same order, in one wrapping row, each shown while it matches.
        var ordered = groups.SelectMany(g => g.Tabs).ToList();
        var entries = ordered.ToDictionary(t => t.Id, t => new SettingsSearchEntry(t.Name, t.Id, keywordsOf(t.Id)));
        this.Entries = entries.Values.ToList();
        var results = new FlexLayout { Wrap = Microsoft.Maui.Layouts.FlexWrap.Wrap, AlignContent = Microsoft.Maui.Layouts.FlexAlignContent.Start };
        foreach (var info in ordered)
        {
            var tile = this.Tile(info, strip.Contains(info.Id), full, Open, toggle);
            tile.HeightRequest = TileHeight;
            tile.Margin = new Thickness(0, 0, 6, 6);
            tile.BindingContext = entries[info.Id];
            FlexLayout.SetBasis(tile, new Microsoft.Maui.Layouts.FlexBasis(1f / Columns, true));
            results.Children.Add(tile);
        }
        results.Children.Add(Ui.Label(l.NothingFound, 11, color: Ui.Secondary));
        this.Children.Add(results);

        var sections = this.Children.Skip(1).Where(v => v != results).OfType<View>().ToList();
        void Apply()
        {
            var searching = !String.IsNullOrWhiteSpace(query);
            var found = SettingsSearch.Find(entries.Values, query);
            sections.ForEach(v => v.IsVisible = !searching);
            foreach (var view in results.Children.OfType<View>())
                view.IsVisible = view.BindingContext is SettingsSearchEntry entry ? found.Contains(entry) : found.Count == 0;
            results.IsVisible = searching;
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

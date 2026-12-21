using Microsoft.Maui.Controls.Shapes;
using Shiny.Maui.Controls.QuickEntry;
using Notcho.Services;
using Notcho.Services.Deck;
using Notcho.Chips;

namespace Notcho.Views;

/// <summary>A tab as the menu lists it.</summary>
/// <param name="About">One line saying what it's for (see <see cref="TabOptions.About"/>).</param>
/// <param name="SettingsPage">Its chip's page in Settings, or null for one without.</param>
sealed record MenuTab(NotchTabInfo Info, string About, string Keywords, string? SettingsPage);

/// <summary>What the menu shows.</summary>
/// <param name="Strip">The favourites, which are the strip's tabs, by id.</param>
/// <param name="Recent">The tabs opened lately, most recent first, by id (see <see cref="RecentTabList.Showing"/>).</param>
/// <param name="Now">What's going on now, each as the closed notch shows it, built with <paramref name="Kit"/>.</param>
/// <param name="Actions">What the search can do at once.</param>
/// <param name="Pages">The features' pages in Settings, for the search.</param>
sealed record MenuContent(IReadOnlyList<MenuTab> Tabs, IReadOnlyList<string> Strip, IReadOnlyList<string> Recent, IReadOnlyList<(NotchItem Item, PeekPart Part)> Now, PeekKit Kit, IReadOnlyList<DeckAction> Actions, IReadOnlyList<AskPage> Pages);

/// <summary>What the menu does.</summary>
/// <param name="Toggle">Puts a tab on the strip or takes it off.</param>
/// <param name="OpenSettings">Opens Settings on a page, or as last left for an empty one.</param>
/// <param name="Do">Does an action the search found.</param>
sealed record MenuActions(Action<string> Open, Action<string> Toggle, Action<string> OpenSettings, Action<MenuResult> Do);

/// <summary>
/// All tabs, the notch's menu: everything Notcho can do, in one place, opened from the nacho on the closed notch, a
/// shortcut, or the end of the strip. At the top, a box to say what's wanted (<see cref="AskMenu"/>), which Return does;
/// under it what's going on now, the favourites by name, and every tab in its group (see <see cref="TabGroup"/>) with a
/// line saying what it's for, its settings and a star that makes it a favourite. The favourites are the strip's tabs:
/// one list, so there's one thing to look after.
/// </summary>
/// <remarks>
/// Nothing is added once it's on screen: the AppKit head never realises views added to one that is. So there's a row for
/// every tab, a slot for every favourite there could be and for every result the search can show, and picking a group,
/// typing or a star only shows, hides, moves and restyles them. Building the whole panel again for every star was slow
/// enough to make stars feel hard to click.
/// <para>
/// The list scrolls, <see cref="ListHeight"/> tall until the panel is dragged taller (see <see cref="GrowingList"/>):
/// with every tab there are more rows than the notch's window has room for on a laptop.
/// </para>
/// </remarks>
sealed class AllTabsView : VerticalStackLayout, ILiveView, IDisposable
{
    const int FavouriteColumns = 5;
    const double FavouriteHeight = 30;
    const double FavouriteSpacing = 6;
    /// <summary>The rows of favourites shown whole; with more, they scroll, half of the next one showing that there is one.</summary>
    const int FavouriteRows = 3;
    const double GroupsWidth = 128;
    const double GroupHeight = 32;
    const double RowHeight = 42;
    const double RowSpacing = 2;
    /// <summary>As tall as the list is until the panel is dragged taller: every group's button beside it, and a few rows.</summary>
    const double ListHeight = 6 * (GroupHeight + RowSpacing) + 4;
    /// <summary>The most of what's going on now that fits across.</summary>
    const int MaxNow = 3;
    /// <summary>The group that isn't one: the tabs opened lately.</summary>
    const string RecentGroup = "recent";

    /// <summary>What's typed in the search: kept while the panel is built again, cleared once something is opened or done.</summary>
    static string query = "";
    /// <summary>The group last looked at, by its key, kept for the next time the menu opens; null until one is picked.</summary>
    static string? group;

    /// <summary>The search changed: typed in the panel, or in the entry popup where the panel can't take the keyboard.</summary>
    static event Action? QueryChanged;

    static void Search(string text)
    {
        query = text;
        QueryChanged?.Invoke();
    }

    readonly AllTabsViewLocalized l;
    readonly MenuContent content;
    readonly MenuActions actions;
    readonly IQuickEntryService? quickEntry;
    readonly AskWords words;
    readonly IReadOnlyList<AskTab> askTabs;
    /// <summary>The search field in the panel, where it can take the keyboard; null where the popup is typed in instead.</summary>
    readonly Entry? search;
    readonly List<TabRow> rows = [];
    readonly List<ResultRow> resultRows = [];
    readonly List<FavouriteSlot> favourites = [];
    readonly List<(string Key, Border Button, Label Name)> groups = [];
    /// <summary>What shows only while nothing is searched for: what's going on, the favourites.</summary>
    readonly VerticalStackLayout browsing;
    readonly Grid favouritesGrid;
    readonly ScrollView favouritesScroll;
    readonly Label favouritesNote;
    readonly Grid lower;
    readonly VerticalStackLayout groupList;
    readonly Grid list;
    readonly ScrollView scroll;
    readonly Label nothingFound;
    /// <summary>What the search found, the likeliest first: the one Return does.</summary>
    IReadOnlyList<MenuResult> results = [];
    IReadOnlyList<string> strip = [];
    /// <summary>How much taller than its own size the panel has made the list (see <see cref="GrowingList"/>).</summary>
    double extra;

    /// <summary>A tab's row, and its parts that change with the strip and the search.</summary>
    sealed record TabRow(MenuTab Tab, View Row, Border Face, Border Star);

    /// <summary>A slot for an action or a page of Settings the search found.</summary>
    sealed class ResultRow
    {
        public required Border Face { get; init; }
        public required Image Symbol { get; init; }
        public required Label Title { get; init; }
        public required Label Detail { get; init; }
        public MenuResult? Shows { get; set; }
    }

    /// <summary>A slot for a favourite.</summary>
    sealed class FavouriteSlot
    {
        public required Border Tile { get; init; }
        public required Image Symbol { get; init; }
        public required Label Name { get; init; }
        public string? Tab { get; set; }
    }

    /// <param name="readyToType">The search takes the keyboard at once, rather than once it's clicked.</param>
    /// <param name="quickEntry">The entry popup, for the search where the panel can't take the keyboard (Windows, Linux).</param>
    public AllTabsView(MenuContent content, MenuActions actions, IQuickEntryService? quickEntry, AllTabsViewLocalized l, bool readyToType)
    {
        this.l = l;
        this.content = content;
        this.actions = actions;
        this.quickEntry = quickEntry;
        this.words = new AskWords(AskWords.Split(l.FillerWords), AskWords.Split(l.SettingsWords), AskWords.Split(l.HourWords), l.Settings, l.SettingsOfFormat);
        this.askTabs = content.Tabs.Select(t => new AskTab(t.Info.Id, t.Info.Name, t.Keywords, t.SettingsPage)).ToList();
        this.Spacing = 9;

        if (Ui.Platform.CanTypeInPanel)
        {
            this.search = this.SearchField(readyToType);
            this.Children.Add(this.search);
        }
        else
        {
            var button = Ui.Chip(l.SearchPlaceholder, this.ShowSearchPopup, symbol: "magnifyingglass", id: "all-tabs-search");
            button.HorizontalOptions = LayoutOptions.Fill;
            this.Children.Add(button);
        }

        this.browsing = new VerticalStackLayout { Spacing = 5 };
        if (content.Now.Count > 0)
        {
            this.browsing.Children.Add(Heading(l.Now));
            this.browsing.Children.Add(this.NowRow());
        }
        this.favouritesNote = Ui.Label("", 9, bold: true, color: Ui.Secondary);
        this.favouritesNote.HorizontalOptions = LayoutOptions.End;
        this.browsing.Children.Add(new Grid { Children = { Heading(l.Favourites), this.favouritesNote } });
        this.favouritesGrid = this.Favourites();
        this.favouritesScroll = new ScrollView { Content = this.favouritesGrid };
        this.browsing.Children.Add(this.favouritesScroll);
        this.browsing.Children.Add(Heading(l.Everything));
        this.Children.Add(this.browsing);

        this.list = new Grid { RowSpacing = RowSpacing };
        foreach (var tab in content.Tabs)
        {
            var row = this.Row(tab);
            this.rows.Add(row);
            this.list.Children.Add(row.Row);
        }
        for (var i = 0; i < AskMenu.MaxActions + AskMenu.MaxPages; i++)
        {
            var row = this.Result(i);
            this.resultRows.Add(row);
            this.list.Children.Add(row.Face);
        }
        this.nothingFound = Ui.Label(l.NothingFound, 12, color: Ui.Secondary);
        this.nothingFound.Margin = new Thickness(10, 8);
        this.list.Children.Add(this.nothingFound);
        this.scroll = new ScrollView { Content = this.list };

        this.groupList = this.Groups();
        this.lower = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GroupsWidth), new ColumnDefinition(GridLength.Star)],
            Children = { this.groupList.At(column: 0), this.scroll.At(column: 1) }
        };
        this.Children.Add(this.lower);
        GrowingList.Attach(this, () => this.Natural - ListHeight, more =>
        {
            this.extra = more;
            this.Fit();
            return more;
        });

        QueryChanged += this.Apply;
        this.ShowStrip(content.Strip);
        this.Apply();
    }

    static Label Heading(string text) => Ui.Label(text, 11, bold: true, color: Ui.Secondary);

    // ---------------------------------------------------------------------------------------------
    // Now and the favourites
    // ---------------------------------------------------------------------------------------------

    /// <summary>What's going on, each a pill with what the closed notch shows of it; a click goes to its tab.</summary>
    HorizontalStackLayout NowRow()
    {
        var row = new HorizontalStackLayout { Spacing = 6 };
        foreach (var (item, part) in this.content.Now.Take(MaxNow))
        {
            part.View.InputTransparent = true;
            // Named, as the closed notch's icon alone says nothing to someone who doesn't know it yet.
            var name = Ui.Label(item.Name, 12, bold: true, color: Ui.Secondary);
            name.VerticalOptions = LayoutOptions.Center;
            var pill = new Border
            {
                AutomationId = $"now-{item.Id}",
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 10 },
                BackgroundColor = Ui.Surface,
                HeightRequest = FavouriteHeight,
                Padding = new Thickness(10, 0),
                Content = new HorizontalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center, Children = { part.View, name } }
            }.Pressable(() =>
            {
                if (item.Tab is { } tab && this.content.Tabs.Any(t => t.Info.Id == tab))
                    this.Open(tab);
                else
                    item.PeekPressed();
            });
            SemanticProperties.SetDescription(pill, item.Name);
            ToolTipProperties.SetText(pill, item.Name);
            row.Children.Add(pill);
        }
        return row;
    }

    /// <summary>A slot for every favourite there could be, filled in by <see cref="ShowStrip"/>.</summary>
    Grid Favourites()
    {
        var grid = new Grid { ColumnSpacing = FavouriteSpacing, RowSpacing = FavouriteSpacing };
        for (var c = 0; c < FavouriteColumns; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        for (var i = 0; i < this.content.Tabs.Count; i++)
        {
            var symbol = Ui.Symbol("star", 13, Ui.Text);
            var name = Ui.Label("", 12, bold: true);
            name.LineBreakMode = LineBreakMode.TailTruncation;
            name.VerticalOptions = LayoutOptions.Center;
            var tile = new Border
            {
                AutomationId = $"favourite-{i}",
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 10 },
                BackgroundColor = Ui.Surface,
                HeightRequest = FavouriteHeight,
                Padding = new Thickness(9, 0),
                Content = new Grid
                {
                    ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
                    ColumnSpacing = 6,
                    Children = { symbol.At(column: 0), name.At(column: 1) }
                }
            };
            var slot = new FavouriteSlot { Tile = tile, Symbol = symbol, Name = name };
            tile.Pressable(() =>
            {
                if (slot.Tab is { } tab)
                    this.Open(tab);
            });
            this.favourites.Add(slot);
            grid.Children.Add(tile.At(row: i / FavouriteColumns, column: i % FavouriteColumns));
        }
        return grid;
    }

    /// <summary>
    /// The favourites as they are now, shown in place: their slots, each row's star, and how many the strip has room for
    /// when that isn't all of them.
    /// </summary>
    public void ShowStrip(IReadOnlyList<string> strip)
    {
        this.strip = strip;
        var shown = strip.Select(id => this.content.Tabs.FirstOrDefault(t => t.Info.Id == id)).OfType<MenuTab>().ToList();
        // Only as many rows as there are favourites to fill them, so a short strip leaves no gap.
        this.favouritesGrid.RowDefinitions.Clear();
        var count = (shown.Count + FavouriteColumns - 1) / FavouriteColumns;
        this.favouritesScroll.HeightRequest = count > FavouriteRows
            ? FavouriteRows * (FavouriteHeight + FavouriteSpacing) + FavouriteHeight / 2
            : Math.Max(0, count * (FavouriteHeight + FavouriteSpacing) - FavouriteSpacing);
        for (var r = 0; r < count; r++)
            this.favouritesGrid.RowDefinitions.Add(new RowDefinition(FavouriteHeight));
        foreach (var (slot, i) in this.favourites.Select((s, i) => (s, i)))
        {
            var tab = shown.ElementAtOrDefault(i);
            slot.Tab = tab?.Info.Id;
            slot.Tile.IsVisible = tab != null;
            // A hidden slot waits in the first row: one in a row that isn't there would still make room for itself.
            Grid.SetRow(slot.Tile, tab == null ? 0 : i / FavouriteColumns);
            if (tab != null)
            {
                slot.Symbol.SetSymbol(tab.Info.Symbol, 13, HostTabs.GroupColor(tab.Info.Group));
                slot.Name.Text = tab.Info.Name;
                SemanticProperties.SetDescription(slot.Tile, this.l.OpenFormat(tab.Info.Name));
                ToolTipProperties.SetText(slot.Tile, tab.About);
            }
        }

        var fits = PanelView.Fits(shown.Select(t => t.Info).ToList(), Ui.PanelWidth);
        this.favouritesNote.Text = fits < shown.Count ? this.l.OnTheStripFormat(fits) : "";
        foreach (var row in this.rows)
        {
            var on = strip.Contains(row.Tab.Info.Id);
            row.Star.SetSymbol(on ? "star.fill" : "star", 13, on ? Ui.Yellow : Ui.Secondary);
            var hint = on ? this.l.TakeOffFormat(row.Tab.Info.Name) : this.l.PutOnFormat(row.Tab.Info.Name);
            SemanticProperties.SetDescription(row.Star, hint);
            ToolTipProperties.SetText(row.Star, hint);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Everything
    // ---------------------------------------------------------------------------------------------

    /// <summary>The groups down the side, each showing its tabs in the list: the ones opened lately first, while there are any.</summary>
    VerticalStackLayout Groups()
    {
        var stack = new VerticalStackLayout { Spacing = RowSpacing, Margin = new Thickness(0, 0, 10, 0) };
        var all = Enum.GetValues<TabGroup>()
            .Where(g => this.content.Tabs.Any(t => t.Info.Group == g))
            .Select(g => (Key: g.ToString(), Name: HostTabs.GroupName(g), Color: HostTabs.GroupColor(g)))
            .ToList();
        if (this.content.Recent.Count > 0)
            all.Insert(0, (RecentGroup, this.l.RecentlyUsed, Ui.Secondary));
        foreach (var (key, name, color) in all)
        {
            var label = Ui.Label(name, 12, bold: true);
            label.VerticalOptions = LayoutOptions.Center;
            label.LineBreakMode = LineBreakMode.TailTruncation;
            var dot = new BoxView { Color = color, WidthRequest = 7, HeightRequest = 7, CornerRadius = 3.5, VerticalOptions = LayoutOptions.Center };
            var button = new Border
            {
                AutomationId = $"group-{key}",
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 8 },
                BackgroundColor = Colors.Transparent,
                HeightRequest = GroupHeight,
                Padding = new Thickness(10, 0),
                Content = new Grid
                {
                    ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
                    ColumnSpacing = 8,
                    Children = { dot.At(column: 0), label.At(column: 1) }
                }
            }.Pressable(() =>
            {
                group = key;
                this.Apply();
                _ = this.scroll.ScrollToAsync(0, 0, false);
            });
            this.groups.Add((key, button, label));
            stack.Children.Add(button);
        }
        return stack;
    }

    /// <summary>A tab's row: its symbol, name and what it's for, then its settings, where it has any, and its star.</summary>
    TabRow Row(MenuTab tab)
    {
        var info = tab.Info;
        var face = Face($"all-{info.Id}", Ui.Symbol(info.Symbol, 16, HostTabs.GroupColor(info.Group)), Ui.Label(info.Name, 13, bold: true), Ui.Label(tab.About, 11, color: Ui.Secondary));
        face.Pressable(() => this.Open(info.Id));
        SemanticProperties.SetDescription(face, this.l.OpenFormat(info.Name));

        var star = Ui.SymbolButton("star", () => this.actions.Toggle(info.Id), 13, Ui.Secondary, this.l.PutOnFormat(info.Name), padding: new Thickness(8), id: $"star-{info.Id}");
        var row = new Grid
        {
            HeightRequest = RowHeight,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto)],
            Children = { face.At(column: 0), star.At(column: 2) }
        };
        if (tab.SettingsPage is { } page)
        {
            var hint = this.l.SettingsOfFormat(info.Name);
            var gear = Ui.SymbolButton("gearshape.fill", () => this.OpenSettings(page), 13, Ui.Secondary, hint, padding: new Thickness(8), id: $"settings-{info.Id}");
            ToolTipProperties.SetText(gear, hint);
            row.Children.Add(gear.At(column: 1));
        }
        return new TabRow(tab, row, face, star);
    }

    /// <summary>A slot for something the search found that isn't a tab.</summary>
    ResultRow Result(int slot)
    {
        var symbol = Ui.Symbol("bolt.fill", 16, Ui.Yellow);
        var title = Ui.Label("", 13, bold: true);
        var detail = Ui.Label("", 11, color: Ui.Secondary);
        var face = Face($"result-{slot}", symbol, title, detail);
        face.HeightRequest = RowHeight;
        var row = new ResultRow { Face = face, Symbol = symbol, Title = title, Detail = detail };
        face.Pressable(() => this.Choose(row.Shows));
        return row;
    }

    /// <summary>What every row in the list looks like: a symbol, a title and a line under it.</summary>
    static Border Face(string id, Image symbol, Label title, Label detail)
    {
        title.LineBreakMode = LineBreakMode.TailTruncation;
        detail.LineBreakMode = LineBreakMode.TailTruncation;
        return new Border
        {
            AutomationId = id,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 9 },
            BackgroundColor = Colors.Transparent,
            Padding = new Thickness(10, 0),
            Content = new Grid
            {
                ColumnDefinitions = [new ColumnDefinition(24), new ColumnDefinition(GridLength.Star)],
                ColumnSpacing = 8,
                Children =
                {
                    symbol.At(column: 0),
                    new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center, Children = { title, detail } }.At(column: 1)
                }
            }
        };
    }

    // ---------------------------------------------------------------------------------------------
    // The search
    // ---------------------------------------------------------------------------------------------

    /// <summary>The group picked, or what the search found with the likeliest first and lit: that's the one Return does.</summary>
    void Apply()
    {
        var searching = SettingsSearch.IsSearch(query);
        this.results = searching ? AskMenu.Find(query, this.askTabs, this.content.Actions, this.content.Pages, this.words) : [];
        this.browsing.IsVisible = !searching;
        this.groupList.IsVisible = !searching;
        this.lower.ColumnDefinitions[0].Width = searching ? 0 : GroupsWidth;

        var picked = this.groups.Any(g => g.Key == group) ? group : this.groups.FirstOrDefault().Key;
        foreach (var (key, button, name) in this.groups)
        {
            button.BackgroundColor = key == picked ? Ui.Raised : Colors.Transparent;
            name.TextColor = key == picked ? Ui.Text : Ui.Secondary;
        }

        var shown = searching ? this.ResultViews() : this.TabsIn(picked).Select(r => (r.Row, r.Face)).ToList();
        var views = shown.Select(s => s.Row).ToHashSet();
        foreach (var view in this.list.Children.OfType<View>())
            view.IsVisible = views.Contains(view);
        this.list.RowDefinitions.Clear();
        foreach (var ((row, face), i) in shown.Select((s, i) => (s, i)))
        {
            this.list.RowDefinitions.Add(new RowDefinition(RowHeight));
            Grid.SetRow(row, i);
            face.BackgroundColor = searching && i == 0 ? Ui.Raised : Colors.Transparent;
        }

        this.nothingFound.IsVisible = searching && shown.Count == 0;
        // Everything hidden waits in the first row, so it asks for no rows of its own.
        foreach (var view in this.list.Children.OfType<View>().Where(v => !v.IsVisible))
            Grid.SetRow(view, 0);
        this.Fit();
    }

    /// <summary>A group's tabs in their order, or the ones opened lately in theirs.</summary>
    IEnumerable<TabRow> TabsIn(string? key) => key == RecentGroup
        ? this.content.Recent.Select(id => this.rows.FirstOrDefault(r => r.Tab.Info.Id == id)).OfType<TabRow>()
        : this.rows.Where(r => r.Tab.Info.Group.ToString() == key).OrderBy(r => r.Tab.Info.GroupOrder);

    /// <summary>What was found as rows, in order: a tab's own, or a slot filled in with an action or a page of Settings.</summary>
    List<(View Row, Border Face)> ResultViews()
    {
        var found = new List<(View, Border)>();
        var slots = new Queue<ResultRow>(this.resultRows);
        foreach (var result in this.results)
        {
            if (result.Kind == AskKind.Tab)
            {
                var row = this.rows.First(r => r.Tab.Info.Id == result.Id);
                found.Add((row.Row, row.Face));
            }
            else if (slots.TryDequeue(out var slot))
            {
                var settings = result.Kind == AskKind.Settings;
                slot.Shows = result;
                slot.Title.Text = result.Title;
                slot.Detail.Text = settings ? this.l.OpensSettings : this.l.DoesItNow;
                slot.Symbol.SetSymbol(settings ? "gearshape.fill" : "bolt.fill", 16, settings ? Ui.Secondary : Ui.Yellow);
                SemanticProperties.SetDescription(slot.Face, result.Title);
                found.Add((slot.Face, slot.Face));
            }
        }
        return found;
    }

    /// <summary>What Return does: the first thing found.</summary>
    void ChooseFirst() => this.Choose(this.results.FirstOrDefault());

    void Choose(MenuResult? result)
    {
        switch (result?.Kind)
        {
            case AskKind.Tab:
                this.Open(result.Id);
                break;
            case AskKind.Settings:
                this.OpenSettings(result.Id);
                break;
            case AskKind.Action:
                this.Leave();
                this.actions.Do(result);
                break;
        }
    }

    void Open(string tab)
    {
        this.Leave();
        this.actions.Open(tab);
    }

    void OpenSettings(string page)
    {
        this.Leave();
        this.actions.OpenSettings(page);
    }

    /// <summary>Something was chosen, which ends the search: the menu starts afresh the next time.</summary>
    void Leave()
    {
        query = "";
        this.quickEntry?.Hide();
    }

    double Natural => Math.Max(ListHeight, this.list.RowDefinitions.Count * (RowHeight + RowSpacing));

    /// <summary>
    /// As tall as it's been made. Searching, the room what's hidden gave up is the results' own, so the panel hardly
    /// changes size as it's typed in.
    /// </summary>
    void Fit() => this.scroll.HeightRequest = Math.Min(this.Natural, ListHeight + this.extra);

    /// <summary>
    /// The search field. The notch takes the keyboard only while a text box asks (see <see cref="Notcho.Platform.IPlatformUi.AllowTyping"/>),
    /// so this one asks while it's showing, and gives it back when it goes.
    /// </summary>
    Entry SearchField(bool readyToType)
    {
        var entry = new Entry
        {
            AutomationId = "all-tabs-search",
            Text = query,
            Placeholder = this.l.SearchPlaceholder,
            FontSize = 15,
            TextColor = Ui.Text,
            PlaceholderColor = Ui.Secondary,
            ClearButtonVisibility = ClearButtonVisibility.WhileEditing,
            ReturnType = ReturnType.Go
        };
        entry.TextChanged += (_, e) => Search(e.NewTextValue ?? "");
        entry.Completed += (_, _) => this.ChooseFirst();
        entry.Loaded += (_, _) =>
        {
            Ui.Platform.AllowTyping(entry, true, entry.Unfocus);
            if (readyToType)
                entry.Dispatcher.Dispatch(() => entry.Focus());
        };
        entry.Unloaded += (_, _) => Ui.Platform.AllowTyping(entry, false);
        return entry;
    }

    /// <summary>
    /// Where the panel can't take the keyboard: the search typed in the entry popup, the list here following it. It's
    /// the prompt card every other popup uses: the popup's window is clear, so a bare field floated over the rows
    /// with them showing through it.
    /// </summary>
    void ShowSearchPopup()
    {
        if (this.quickEntry is { } popup)
            EntryWindow.Show(popup, 420, this.SearchPrompt);
    }

    /// <summary>The popup's search: each change filters the list, and Return does the first thing found.</summary>
    PromptView SearchPrompt()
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
        prompt.Submitted += (_, _) => this.ChooseFirst();
        return prompt;
    }

    /// <summary>What's going on now keeps time, as it does on the closed notch.</summary>
    public void Tick()
    {
        foreach (var tick in this.content.Kit.Ticks.Concat(this.content.Kit.Follows))
            tick();
    }

    /// <summary>As on Unloaded: the panel lets go of the keyboard when this is swapped out, and stops following the search.</summary>
    public void Dispose()
    {
        QueryChanged -= this.Apply;
        if (this.search != null)
            Ui.Platform.AllowTyping(this.search, false);
    }
}

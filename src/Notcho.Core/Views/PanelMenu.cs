using Notcho.Chips;
using Notcho.Services;
using Notcho.Services.Deck;
using Microsoft.Maui.Controls.Shapes;
using Shiny.Maui.Controls;
using Shiny.Maui.Controls.QuickEntry;

namespace Notcho.Views;

/// <summary>A tab as the menu lists it.</summary>
/// <param name="About">One line saying what it's for (see <see cref="TabOptions.About"/>).</param>
/// <param name="Keywords">The words the search finds it by besides its name.</param>
/// <param name="SettingsPage">Its chip's page of Settings, or null with none.</param>
sealed record MenuTab(NotchTabInfo Info, string About, string Keywords, string? SettingsPage);

/// <summary>What the menu can find. What's only searched for is asked for at the first search, so opening the notch never waits for it.</summary>
sealed record MenuContent(IReadOnlyList<MenuTab> Tabs, Lazy<IReadOnlyList<DeckAction>> Actions, Lazy<IReadOnlyList<AskPage>> Pages);

/// <summary>What the menu does.</summary>
/// <param name="Toggle">Makes a tab a favourite, or no longer one.</param>
/// <param name="OpenSettings">Opens a page of Settings, by its id.</param>
/// <param name="ToggleSettings">The open tab's settings, or back to the tab.</param>
/// <param name="OpenNotchoSettings">Notcho's own settings: what isn't any one tab's.</param>
/// <param name="Do">Does an action the search found.</param>
/// <param name="TogglePin">Keeps the panel open, or stops.</param>
sealed record MenuActions(Action<string> Open, Action<string> Toggle, Action<string> OpenSettings, Action ToggleSettings, Action OpenNotchoSettings, Action<MenuResult> Do, Action TogglePin);

/// <summary>
/// The open panel's one way to everything: a box to say what's wanted along the top (<see cref="AskMenu"/>), with the open
/// tab's star, the pin and Settings, and down the side the favourites by name, then every other tab in its group (see
/// <see cref="TabGroup"/>), one group open at a time. Every tab is in the list once. The list is quiet, the open tab
/// alone standing out: its row is lit and its symbol in its group's colour, where the others are grey. It stays as it is while the tab beside
/// it changes, and what the search finds shows in the tab's place.
/// </summary>
/// <remarks>
/// Not a view itself: the panel places the three it makes (<see cref="Header"/>, <see cref="Side"/>, <see cref="Found"/>;
/// see <see cref="PanelArea"/>). Nothing is added once it's on screen: the AppKit head never realises views added to one
/// that is. So there's a row for every tab and a slot for every result the search can show, and a tab opening, a group, a
/// star or typing only shows, hides, moves and restyles them.
/// </remarks>
sealed class PanelMenu
{
    const double RowHeight = 28;
    /// <summary>The list beside the tab: on its button and on the row under it, while it's slid out over the tab.</summary>
    const string KeepSymbol = "rectangle.lefthalf.inset.filled";
    /// <summary>The line between the favourites and the groups, with the room around it.</summary>
    const double DividerHeight = 13;
    const double ResultHeight = 42;
    /// <summary>The list is as tall as the favourites and the groups' names need, between these; past the most, it scrolls.</summary>
    const double MinSideHeight = 300;
    const double MaxSideHeight = 560;
    /// <summary>What the panel has above and below the list: the header, the spacing and the handle.</summary>
    const double AroundSide = 90;
    /// <summary>The most the search shows: the likeliest come first, and more would only be something to read through.</summary>
    const int MaxResults = 16;
    /// <summary>How long a row's press shows before its tab is built, which happens on the UI thread.</summary>
    static readonly TimeSpan PressShows = TimeSpan.FromMilliseconds(30);

    readonly PanelMenuLocalized l;
    readonly MenuContent content;
    readonly MenuActions actions;
    readonly IQuickEntryService? quickEntry;
    readonly AskWords words;
    readonly IReadOnlyList<AskTab> askTabs;
    /// <summary>The search field in the panel, where it can take the keyboard; null where the popup is typed in instead.</summary>
    readonly Entry? search;
    readonly Border listButton;
    readonly Border star;
    readonly Border pin;
    readonly Border gear;
    readonly Border side;
    readonly Border keepList;
    /// <summary>The open tab's settings show in its place.</summary>
    bool settings;
    /// <summary>Notcho's own settings show in the open tab's place.</summary>
    bool notchoSettings;
    readonly Border notchoRow;
    Label notchoName = null!;
    readonly List<TabRow> rows = [];
    readonly List<(TabGroup Group, SectionRow Section)> groups = [];
    readonly List<ResultRow> resultRows = [];
    readonly SectionRow favouritesSection;
    readonly BoxView divider;
    /// <summary>The favourites are folded away, kept while Notcho runs: open to start with.</summary>
    static bool favouritesFolded;
    /// <summary>The part of each tab with parts that was open last, kept while Notcho runs: where its row opens it.</summary>
    static readonly Dictionary<string, string> lastParts = [];
    /// <summary>Where each row that's showing starts down the list.</summary>
    readonly Dictionary<View, double> tops = [];
    /// <summary>The rows showing, in order, and how tall they are together: placed again only when they change.</summary>
    IReadOnlyList<(View View, double Height)> placed = [];
    double listHeight;
    /// <summary>The rows changed since the open tab was last brought into view, so where the list is scrolled to can't be relied on.</summary>
    bool moved;
    readonly Grid list;
    /// <summary>The tabs above the favourites (Today), over the list rather than in it, so they never scroll away.</summary>
    readonly Grid pinned;
    readonly BoxView pinnedDivider;
    readonly ScrollView sideScroll;
    readonly Grid resultList;
    readonly Label nothingFound;
    /// <summary>What the search found, the likeliest first: the one Return does.</summary>
    IReadOnlyList<MenuResult> results = [];
    IReadOnlyList<string> favourites = [];
    string query = "";
    string selected = "";
    TabGroup? openGroup;
    bool pointerOnSearch;
    /// <summary>The panel's window may take the keyboard, for the search.</summary>
    bool mayType;

    /// <summary>A tab's row down the side.</summary>
    sealed record TabRow(MenuTab Tab, Border Row, Image Symbol, Label Name);

    /// <summary>The favourites' or a group's name down the side, which opens and folds it.</summary>
    sealed record SectionRow(Border Row, Image Chevron);

    /// <summary>A slot for something the search found.</summary>
    sealed class ResultRow
    {
        public required Border Row { get; init; }
        public required Image Symbol { get; init; }
        public required Label Title { get; init; }
        public required Label Detail { get; init; }
        public MenuResult? Shows { get; set; }
    }

    /// <param name="quickEntry">The entry popup, for the search where the panel can't take the keyboard (Linux on Wayland itself).</param>
    public PanelMenu(MenuContent content, MenuActions actions, IQuickEntryService? quickEntry, PanelMenuLocalized l)
    {
        this.l = l;
        this.content = content;
        this.actions = actions;
        this.quickEntry = quickEntry;
        this.words = new AskWords(AskWords.Split(l.FillerWords), AskWords.Split(l.SettingsWords), AskWords.Split(l.HourWords), l.Settings, l.SettingsOfFormat);
        this.askTabs = content.Tabs.Select(t => new AskTab(t.Info.Id, t.Info.Name, t.Keywords, t.SettingsPage)).ToList();

        View box;
        if (Ui.Platform.CanTypeInPanel)
        {
            this.search = this.SearchField();
            box = new Grid { Children = { this.search } };
            Ui.Platform.TrackHover(box, over =>
            {
                this.pointerOnSearch = over;
                this.LetType(over || this.IsTyping);
            });
        }
        else
        {
            box = Ui.Chip(l.SearchPlaceholder, this.ShowSearchPopup, symbol: "magnifyingglass", id: "menu-search");
            box.HorizontalOptions = LayoutOptions.Fill;
        }
        this.listButton = HeaderButton("list.bullet", () => this.ListAsked?.Invoke(), l.ShowList, "menu-list");
        this.listButton.Tour("panel.list");
        this.star = HeaderButton("star", () => this.actions.Toggle(this.Lead(this.selected)), "", "menu-star");
        this.pin = HeaderButton("pin", this.actions.TogglePin, l.KeepOpen, "menu-pin");
        this.pin.Tour("panel.pin");
        this.gear = HeaderButton("gearshape.fill", this.ToggleSettings, l.Settings, "menu-settings");
        this.gear.Tour("panel.settings");
        this.Header = new Grid
        {
            ColumnDefinitions =
            [
                new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto)
            ],
            ColumnSpacing = 4,
            Children = { this.listButton.At(column: 0), box.At(column: 1), this.star.At(column: 2), this.pin.At(column: 3), this.gear.At(column: 4) }
        };

        this.favouritesSection = this.Section("favourites", l.Favourites, Ui.Yellow, () => favouritesFolded = !favouritesFolded);
        this.divider = new BoxView { Color = Ui.Secondary.WithAlpha(0.18f), HeightRequest = 1, Margin = new Thickness(8, 0), VerticalOptions = LayoutOptions.Center };
        this.list = new Grid { RowSpacing = 0, VerticalOptions = LayoutOptions.Start, Children = { this.favouritesSection.Row, this.divider } };
        foreach (var group in Enum.GetValues<TabGroup>().Where(g => content.Tabs.Any(t => t.Info.Group == g)))
        {
            var section = this.Section(group.ToString(), HostTabs.GroupName(group), HostTabs.GroupColor(group), () => this.openGroup = this.openGroup == group ? null : group);
            this.groups.Add((group, section));
            this.list.Children.Add(section.Row);
        }
        this.pinnedDivider = new BoxView { Color = Ui.Secondary.WithAlpha(0.18f), HeightRequest = 1, Margin = new Thickness(8, 0), VerticalOptions = LayoutOptions.Center };
        this.pinned = new Grid { RowSpacing = 0, VerticalOptions = LayoutOptions.Start, Children = { this.pinnedDivider } };
        foreach (var tab in content.Tabs)
        {
            var row = this.Tab(tab);
            this.rows.Add(row);
            if (tab.Info.AboveFavourites && tab.Info.PartOf == null)
                this.pinned.Children.Add(row.Row);
            else
                this.list.Children.Add(row.Row);
        }
        var top = this.Top();
        Place(this.pinned, [.. top.Select(r => ((View)r.Row, RowHeight)), .. top.Count > 0 ? new[] { ((View)this.pinnedDivider, DividerHeight) } : []]);
        this.pinned.IsVisible = top.Count > 0;
        // No bar: where they're always shown it's as wide as the symbols, and a row cut off at the end says there's more.
        this.sideScroll = new ScrollView { Content = this.list, VerticalOptions = LayoutOptions.Fill, VerticalScrollBarVisibility = ScrollBarVisibility.Never };
        this.sideScroll.Tour("panel.tabs");
        var keep = Ui.Label(l.KeepList, 12, bold: true, color: Ui.Blue);
        keep.LineBreakMode = LineBreakMode.TailTruncation;
        keep.VerticalOptions = LayoutOptions.Center;
        this.keepList = Row("menu-keep-list", new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(18), new ColumnDefinition(GridLength.Star)],
            ColumnSpacing = 8,
            Children = { Ui.Symbol(KeepSymbol, 13, Ui.Blue).At(column: 0), keep.At(column: 1) }
        });
        this.keepList.BackgroundColor = Ui.Raised;
        this.keepList.Margin = new Thickness(4);
        this.keepList.HeightRequest = RowHeight;
        this.keepList.IsVisible = false;
        this.keepList.Pressable(() => this.ListKept?.Invoke());
        this.notchoRow = this.NotchoSettings();
        this.side = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            BackgroundColor = Colors.Transparent,
            ZIndex = 2,
            Content = new Grid
            {
                RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto)],
                Children = { this.pinned.At(row: 0), this.sideScroll.At(row: 1), this.notchoRow.At(row: 2), this.keepList.At(row: 3) }
            }
        };

        this.resultList = new Grid { RowSpacing = 2, VerticalOptions = LayoutOptions.Start };
        for (var i = 0; i < MaxResults; i++)
        {
            var row = this.Result(i);
            this.resultRows.Add(row);
            this.resultList.Children.Add(row.Row);
        }
        this.nothingFound = Ui.Label(l.NothingFound, 12, color: Ui.Secondary);
        this.nothingFound.Margin = new Thickness(10, 8);
        this.resultList.Children.Add(this.nothingFound);
        this.Found = new ScrollView { Content = this.resultList, IsVisible = false };
    }

    /// <summary>The search, the open tab's star, the pin and Settings.</summary>
    public Grid Header { get; }

    /// <summary>Every tab, down the side.</summary>
    public View Side => this.side;

    /// <summary>What the search found, in the open tab's place while there's something typed.</summary>
    public ScrollView Found { get; }

    /// <summary>How tall the list asks to be: enough for the favourites and the groups' names, whatever's open or folded.</summary>
    public double SideHeight
    {
        get
        {
            var shown = this.Favourites().Count;
            var lines = this.Top().Count + (shown > 0 ? shown + 1 : 0) + this.groups.Count(g => this.In(g.Group).Any());
            return Math.Clamp(lines * RowHeight + (shown > 0 ? DividerHeight : 0) + (this.Top().Count > 0 ? DividerHeight : 0) + (this.keepList.IsVisible ? RowHeight + 8 : 0) + RowHeight + 4, MinSideHeight, this.TallestSide);
        }
    }

    /// <summary>The tallest the panel can be on its display, which the list stays within.</summary>
    public double TallestPanel { get; set; } = Double.PositiveInfinity;

    double TallestSide => Math.Max(MinSideHeight, Math.Min(MaxSideHeight, this.TallestPanel - AroundSide));

    /// <summary>Something's typed in the search, so what it found shows rather than the tab.</summary>
    public bool IsSearching => SettingsSearch.IsSearch(this.query);

    /// <summary>The search has the keyboard: the panel stays open, wherever the pointer is.</summary>
    public bool IsTyping => this.search?.IsFocused == true;

    /// <summary>The search started, ended, or found something else.</summary>
    public Action? Searched { get; set; }

    /// <summary>The list's button was pressed.</summary>
    public Action? ListAsked { get; set; }

    /// <summary>Something was picked from the list: slid out over the tab, it can go.</summary>
    public Action? ListDone { get; set; }

    /// <summary>The list, slid out over the tab, is to stay beside it from now on.</summary>
    public Action? ListKept { get; set; }

    /// <summary>The list is slid out over the tab, on a ground of its own, or isn't.</summary>
    /// <param name="canKeep">Offers to keep it beside the tab: not on one with the panel to itself.</param>
    public void ShowOver(bool over, bool canKeep)
    {
        this.side.BackgroundColor = over ? Ui.Surface : Colors.Transparent;
        this.keepList.IsVisible = over && canKeep;
        // The button says what pressing it again does.
        var hint = over && canKeep ? this.l.KeepList : this.l.ShowList;
        this.listButton.SetSymbol(over && canKeep ? KeepSymbol : "list.bullet", 16, over ? Ui.Blue : Ui.Secondary);
        SemanticProperties.SetDescription(this.listButton, hint);
        ToolTipProperties.SetText(this.listButton, hint);
    }

    // ---------------------------------------------------------------------------------------------
    // What's open
    // ---------------------------------------------------------------------------------------------

    /// <summary>A tab opened, or the pin changed: its row lit, in an open group, its star, and the pin.</summary>
    /// <param name="settings">Its settings show in its place: the gear is lit, and goes back.</param>
    /// <param name="notchoSettings">Notcho's own settings show in its place: their row is lit rather than the tab's.</param>
    public void Show(string tab, bool pinned, bool settings, bool notchoSettings)
    {
        var changed = tab != this.selected;
        this.selected = tab;
        lastParts[this.Lead(tab)] = tab;
        this.settings = settings || notchoSettings;
        this.notchoSettings = notchoSettings;
        this.notchoRow.BackgroundColor = notchoSettings ? Ui.Raised : Colors.Transparent;
        this.notchoName.TextColor = notchoSettings ? Ui.Text : Ui.Secondary;
        this.ShowPin(pinned);
        var name = this.rows.FirstOrDefault(r => r.Tab.Info.Id == tab)?.Tab.Info.Name ?? "";
        var hint = settings ? this.l.BackToFormat(name) : this.l.Settings;
        this.gear.SetSymbol("gearshape.fill", 16, settings ? Ui.Blue : Ui.Secondary);
        SemanticProperties.SetDescription(this.gear, hint);
        ToolTipProperties.SetText(this.gear, hint);
        if (changed)
            this.OpenGroupOf(tab);
        this.Arrange();
        if (changed)
            this.BringIntoView();
    }

    /// <summary>The pin, on or off.</summary>
    public void ShowPin(bool pinned)
    {
        this.pin.SetSymbol(pinned ? "pin.fill" : "pin", 16, pinned ? Ui.Orange : Ui.Secondary);
        SemanticProperties.SetDescription(this.pin, pinned ? this.l.Unpin : this.l.KeepOpen);
        ToolTipProperties.SetText(this.pin, pinned ? this.l.Unpin : this.l.KeepOpen);
    }

    /// <summary>The favourites as they are now, in their order. The open tab's group opens if it's just gone back to it, and folds if it's just left it.</summary>
    public void ShowFavourites(IReadOnlyList<string> ids)
    {
        var lead = this.Lead(this.selected);
        var was = this.favourites.Contains(lead);
        this.favourites = ids;
        if (was != ids.Contains(lead))
            this.OpenGroupOf(this.selected);
        this.Arrange();
    }

    /// <summary>The open tab's group, and only that: none for a favourite, so a group looked through folds away once done with.</summary>
    void OpenGroupOf(string tab)
    {
        var lead = this.Lead(tab);
        this.openGroup = this.favourites.Contains(lead) || this.Top().Any(r => r.Tab.Info.Id == lead) ? null : this.rows.FirstOrDefault(r => r.Tab.Info.Id == lead)?.Tab.Info.Group;
    }

    /// <summary>The tab whose row stands for this one: its host for a part (see <see cref="TabOptions.PartOf"/>), itself otherwise.</summary>
    string Lead(string tab) => this.rows.FirstOrDefault(r => r.Tab.Info.Id == tab)?.Tab.Info.Lead ?? tab;

    /// <summary>The tabs with a row of their own at the top, above the favourites (Today).</summary>
    List<TabRow> Top() => this.rows.Where(r => r.Tab.Info.AboveFavourites && r.Tab.Info.PartOf == null).OrderBy(r => r.Tab.Info.GroupOrder).ToList();

    /// <summary>The favourites in their order, less a tab at the top, which is above them whether starred once or not.</summary>
    List<TabRow> Favourites() => this.favourites
        .Select(id => this.rows.FirstOrDefault(r => r.Tab.Info.Id == id))
        .OfType<TabRow>()
        .Where(r => !r.Tab.Info.AboveFavourites && r.Tab.Info.PartOf == null)
        .ToList();

    /// <summary>A group's tabs in their order, less the favourites, the tabs at the top, which are above, and parts, which are in their host.</summary>
    IEnumerable<TabRow> In(TabGroup group)
        => this.rows
            .Where(r => r.Tab.Info.Group == group && !r.Tab.Info.AboveFavourites && r.Tab.Info.PartOf == null && !this.favourites.Contains(r.Tab.Info.Id))
            .OrderBy(r => r.Tab.Info.GroupOrder);

    /// <summary>Puts every row where it goes now, and hides the rest.</summary>
    void Arrange()
    {
        var shown = new List<(View View, double Height)>();
        void Add(SectionRow section, bool open, IEnumerable<TabRow> tabs)
        {
            section.Chevron.SetSymbol(open ? "chevron.down" : "chevron.right", 8, Ui.Tertiary);
            shown.Add((section.Row, RowHeight));
            if (open)
                shown.AddRange(tabs.Select(r => ((View)r.Row, RowHeight)));
        }
        var favourite = this.Favourites();
        if (favourite.Count > 0)
        {
            Add(this.favouritesSection, !favouritesFolded, favourite);
            shown.Add((this.divider, DividerHeight));
        }
        foreach (var (group, section) in this.groups.Where(g => this.In(g.Group).Any()))
            Add(section, group == this.openGroup, this.In(group));
        if (!shown.SequenceEqual(this.placed))
        {
            this.placed = shown;
            this.moved = true;
            Place(this.list, shown);
            this.tops.Clear();
            this.listHeight = 0;
            foreach (var (view, height) in shown)
            {
                this.tops[view] = this.listHeight;
                this.listHeight += height;
            }
            // Said outright: the AppKit head keeps the length its scroller was first laid out with, so with a group opened the
            // end of the list couldn't be scrolled to.
            this.list.HeightRequest = this.listHeight;
            ((IView)this.sideScroll).InvalidateMeasure();
        }

        var lit = this.Lead(this.selected);
        foreach (var row in this.rows)
        {
            var on = row.Tab.Info.Id == lit && !this.notchoSettings;
            row.Row.BackgroundColor = on ? Ui.Raised : Colors.Transparent;
            row.Name.TextColor = on ? Ui.Text : Quiet;
            row.Symbol.SetSymbol(row.Tab.Info.Symbol, 13, on ? HostTabs.GroupColor(row.Tab.Info.Group) : Ui.Secondary);
        }

        var tab = this.rows.FirstOrDefault(r => r.Tab.Info.Id == lit)?.Tab;
        // A tab at the top is always there: there's nothing to star.
        this.star.IsVisible = tab != null && !tab.Info.AboveFavourites && !this.notchoSettings;
        if (tab != null)
        {
            var isFavourite = this.favourites.Contains(tab.Info.Id);
            var hint = isFavourite ? this.l.TakeOffFormat(tab.Info.Name) : this.l.PutOnFormat(tab.Info.Name);
            this.star.SetSymbol(isFavourite ? "star.fill" : "star", 16, isFavourite ? Ui.Yellow : Ui.Secondary);
            SemanticProperties.SetDescription(this.star, hint);
            ToolTipProperties.SetText(this.star, hint);
        }
    }

    /// <summary>Shows these views of a list, a row each, in order.</summary>
    static void Place(Grid list, IReadOnlyList<(View View, double Height)> shown)
    {
        list.RowDefinitions.Clear();
        foreach (var ((view, height), i) in shown.Select((v, i) => (v, i)))
        {
            list.RowDefinitions.Add(new RowDefinition(height));
            Grid.SetRow(view, i);
        }
        var visible = shown.Select(s => s.View).ToHashSet();
        foreach (var view in list.Children.OfType<View>())
        {
            view.IsVisible = visible.Contains(view);
            // What's hidden waits in the first row: one in a row that isn't there would still make room for itself.
            if (!view.IsVisible)
                Grid.SetRow(view, 0);
        }
    }

    /// <summary>
    /// Scrolls the list to the open tab's row when it's out of sight: once it's laid out, and again once the panel has
    /// settled at its new size, since a scroll while it's still changing lands short.
    /// </summary>
    void BringIntoView()
    {
        var tab = this.selected;
        var always = this.moved;
        this.moved = false;
        foreach (var wait in new[] { 150, 600 })
            this.sideScroll.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(wait), () => this.ScrollTo(tab, always));
    }

    /// <param name="always">Even if it seems to be in sight: the rows have moved, so where the list is scrolled to can't be relied on.</param>
    void ScrollTo(string tab, bool always)
    {
        if (tab != this.selected || this.sideScroll.Height <= 0 || this.rows.FirstOrDefault(r => r.Tab.Info.Id == this.Lead(tab)) is not { Row.IsVisible: true } row)
            return;
        // A row over the list (Today) is always in sight.
        if (!this.tops.TryGetValue(row.Row, out var top))
            return;
        var hidden = top < this.sideScroll.ScrollY || top + RowHeight > this.sideScroll.ScrollY + this.sideScroll.Height;
        if (always || hidden)
            _ = this.sideScroll.ScrollToAsync(0, Math.Clamp(top - this.sideScroll.Height / 2, 0, Math.Max(0, this.listHeight - this.sideScroll.Height)), false);
    }

    // ---------------------------------------------------------------------------------------------
    // The rows
    // ---------------------------------------------------------------------------------------------

    static Border HeaderButton(string symbol, Action tapped, string hint, string id)
    {
        var button = Ui.SymbolButton(symbol, tapped, 16, Ui.Secondary, hint, padding: new Thickness(5, 4), id: id);
        button.VerticalOptions = LayoutOptions.Center;
        if (hint != "")
            ToolTipProperties.SetText(button, hint);
        return button;
    }

    /// <summary>A name in the list that isn't the open tab's: easy to read, but stepping back from it.</summary>
    static readonly Color Quiet = Color.FromRgba(255, 255, 255, 205);

    /// <summary>A tab's row: its symbol and its name, with what it's for as its hint.</summary>
    TabRow Tab(MenuTab tab)
    {
        var name = Ui.Label(tab.Info.Name, 13, color: Quiet);
        name.LineBreakMode = LineBreakMode.TailTruncation;
        name.VerticalOptions = LayoutOptions.Center;
        var symbol = Ui.Symbol(tab.Info.Symbol, 13, Ui.Secondary);
        var row = Row($"menu-{tab.Info.Id}", new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(18), new ColumnDefinition(GridLength.Star)],
            ColumnSpacing = 8,
            Children = { symbol.At(column: 0), name.At(column: 1) }
        });
        // A tab with parts opens on the one that was open last.
        row.Pressable(() => this.Open(lastParts.GetValueOrDefault(tab.Info.Id, tab.Info.Id)));
        SemanticProperties.SetDescription(row, this.l.OpenFormat(tab.Info.Name));
        ToolTipProperties.SetText(row, tab.About);
        return new TabRow(tab, row, symbol, name);
    }

    /// <summary>A section's name: a dot in its colour, its name, and at the end which way it's folded.</summary>
    SectionRow Section(string id, string title, Color color, Action toggle)
    {
        var name = Ui.Label(title, 11, bold: true, color: Ui.Secondary);
        name.VerticalOptions = LayoutOptions.Center;
        var dot = new BoxView { Color = color, WidthRequest = 6, HeightRequest = 6, CornerRadius = 3, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
        var chevron = Ui.Symbol("chevron.right", 8, Ui.Tertiary);
        var row = Row($"menu-group-{id}", new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(18), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            ColumnSpacing = 8,
            Children = { dot.At(column: 0), name.At(column: 1), chevron.At(column: 2) }
        });
        row.Pressable(() =>
        {
            toggle();
            this.Arrange();
        });
        SemanticProperties.SetDescription(row, title);
        return new SectionRow(row, chevron);
    }

    /// <summary>
    /// Always at the list's end: what isn't any one tab's (the notch's look, the tabs, the plate, starting up, and the
    /// features with no tab), lit while it shows. The gear is the open tab's.
    /// </summary>
    Border NotchoSettings()
    {
        var name = Ui.Label(this.l.NotchoSettings, 12, color: Ui.Secondary);
        name.LineBreakMode = LineBreakMode.TailTruncation;
        name.VerticalOptions = LayoutOptions.Center;
        this.notchoName = name;
        var row = Row("menu-notcho-settings", new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(18), new ColumnDefinition(GridLength.Star)],
            ColumnSpacing = 8,
            Children = { Ui.Symbol("gearshape.fill", 13, Ui.Secondary).At(column: 0), name.At(column: 1) }
        });
        row.HeightRequest = RowHeight;
        row.Margin = new Thickness(0, 4, 0, 0);
        row.Pressable(() =>
        {
            this.Leave();
            this.ListDone?.Invoke();
            this.actions.OpenNotchoSettings();
        });
        SemanticProperties.SetDescription(row, this.l.NotchoSettings);
        ToolTipProperties.SetText(row, this.l.NotchoSettingsHint);
        return row;
    }

    static Border Row(string id, View content) => new()
    {
        AutomationId = id,
        StrokeThickness = 0,
        StrokeShape = new RoundRectangle { CornerRadius = 7 },
        BackgroundColor = Colors.Transparent,
        Padding = new Thickness(8, 0),
        Content = content
    };

    /// <summary>A slot for something the search found: a symbol, a title and a line under it.</summary>
    ResultRow Result(int slot)
    {
        var symbol = Ui.Symbol("bolt.fill", 16, Ui.Yellow);
        var title = Ui.Label("", 13, bold: true);
        var detail = Ui.Label("", 11, color: Ui.Secondary);
        title.LineBreakMode = LineBreakMode.TailTruncation;
        detail.LineBreakMode = LineBreakMode.TailTruncation;
        var face = new Border
        {
            AutomationId = $"result-{slot}",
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
        var row = new ResultRow { Row = face, Symbol = symbol, Title = title, Detail = detail };
        face.Pressable(() => this.Choose(row.Shows));
        return row;
    }

    // ---------------------------------------------------------------------------------------------
    // The search
    // ---------------------------------------------------------------------------------------------

    /// <summary>What was typed, found: the likeliest first and lit, since that's the one Return does.</summary>
    void Search(string text)
    {
        if (text == this.query)
            return;
        this.query = text;
        this.results = this.IsSearching
            ? AskMenu.Find(text, this.askTabs, this.content.Actions.Value, this.content.Pages.Value, this.words).Take(MaxResults).ToList()
            : [];
        foreach (var (result, slot) in this.results.Zip(this.resultRows))
            this.Fill(slot, result);
        var nothing = this.IsSearching && this.results.Count == 0;
        List<View> shown = nothing ? [this.nothingFound] : this.resultRows.Take(this.results.Count).Select(r => (View)r.Row).ToList();
        Place(this.resultList, shown.Select(v => (v, ResultHeight)).ToList());
        this.Found.HeightRequest = Math.Min(shown.Count * (ResultHeight + 2), this.TallestSide);
        this.Searched?.Invoke();
    }

    void Fill(ResultRow slot, MenuResult result)
    {
        slot.Shows = result;
        slot.Title.Text = result.Title;
        slot.Row.BackgroundColor = ReferenceEquals(slot, this.resultRows[0]) ? Ui.Raised : Colors.Transparent;
        SemanticProperties.SetDescription(slot.Row, result.Title);
        switch (result.Kind)
        {
            case AskKind.Tab:
                var tab = this.rows.First(r => r.Tab.Info.Id == result.Id).Tab;
                slot.Detail.Text = tab.About;
                slot.Symbol.SetSymbol(tab.Info.Symbol, 16, HostTabs.GroupColor(tab.Info.Group));
                break;
            case AskKind.Settings:
                slot.Detail.Text = this.l.OpensSettings;
                slot.Symbol.SetSymbol("gearshape.fill", 16, Ui.Secondary);
                break;
            default:
                slot.Detail.Text = this.l.DoesItNow;
                slot.Symbol.SetSymbol("bolt.fill", 16, Ui.Yellow);
                break;
        }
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
                this.Leave();
                this.actions.OpenSettings(result.Id);
                break;
            case AskKind.Action:
                this.Leave();
                this.actions.Do(result);
                break;
        }
    }

    /// <summary>
    /// Opens a tab once the press has been drawn, unless the panel has folded away in the meantime: a click on a panel
    /// that's gone shouldn't open it again.
    /// </summary>
    void Open(string tab)
    {
        this.Leave();
        this.ListDone?.Invoke();
        this.Header.Dispatcher.DispatchDelayed(PressShows, () =>
        {
            if (this.Header.Handler != null && (tab != this.selected || this.settings))
                this.actions.Open(tab);
        });
    }

    /// <summary>The gear: the open tab's settings, or back to the tab.</summary>
    void ToggleSettings()
    {
        this.Leave();
        this.actions.ToggleSettings();
    }

    /// <summary>Something was chosen, or the panel has gone, which ends the search and gives the keyboard back.</summary>
    public void Leave()
    {
        if (this.search is { } entry)
        {
            entry.Text = "";
            entry.Unfocus();
            this.LetType(false);
        }
        else
        {
            this.quickEntry?.Hide();
        }
        this.Search("");
    }

    /// <summary>The search takes the keyboard: the notch was opened to say what's wanted.</summary>
    public void StartTyping()
    {
        if (this.search is { } entry)
        {
            this.LetType(true);
            Ui.Platform.TakeKeyboard(entry);
        }
        else
        {
            this.ShowSearchPopup();
        }
    }

    /// <summary>
    /// The panel's window may take the keyboard only while the pointer is on the search or it's being typed in. The search
    /// is there on every tab, and were it always allowed, a click on anything in the panel would take the keyboard from the
    /// app in front, which Snap, a pasted snippet and the rest act on.
    /// </summary>
    void LetType(bool may)
    {
        if (this.search is not { } entry || may == this.mayType)
            return;
        this.mayType = may;
        Ui.Platform.AllowTyping(entry, may, entry.Unfocus);
    }

    Entry SearchField()
    {
        var entry = new Entry
        {
            AutomationId = "menu-search",
            Placeholder = this.l.SearchPlaceholder,
            FontSize = 15,
            TextColor = Ui.Text,
            PlaceholderColor = Ui.Secondary,
            ClearButtonVisibility = ClearButtonVisibility.WhileEditing,
            ReturnType = ReturnType.Go
        };
        entry.TextChanged += (_, e) => this.Search(e.NewTextValue ?? "");
        entry.Completed += (_, _) => this.ChooseFirst();
        entry.Unfocused += (_, _) => this.LetType(this.pointerOnSearch);
        entry.Unloaded += (_, _) => this.LetType(false);
        return entry;
    }

    /// <summary>
    /// Where the panel can't take the keyboard: the search typed in the entry popup, the panel following it. It's
    /// the prompt card every other popup uses: the popup's window is clear, so a bare field floated over the rows
    /// with them showing through it.
    /// </summary>
    void ShowSearchPopup()
    {
        if (this.quickEntry is { } popup)
            EntryWindow.Show(popup, 420, this.SearchPrompt);
    }

    /// <summary>The popup's search: each change finds again, and Return does the first thing found.</summary>
    PromptView SearchPrompt()
    {
        var prompt = new PromptView
        {
            AutomationId = "menu-search-popup",
            Text = this.query,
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
                this.Search(prompt.Text ?? "");
        };
        prompt.Submitted += (_, _) => this.ChooseFirst();
        return prompt;
    }
}

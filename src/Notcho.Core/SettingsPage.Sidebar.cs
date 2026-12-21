using Notcho.Chips;
using Notcho.Services;
using Notcho.Views;
using CellBase = Shiny.Maui.Controls.Cells.CellBase;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;
using TableView = Shiny.Maui.Controls.TableView;

namespace Notcho;

/// <summary>
/// Settings' sidebar and the header over each page: the way around Settings, now that there are too many features' pages
/// for a row of chips. Settings' own pages first, then every feature's under the user guide's groups, each with its symbol
/// on a tile of its group's colour; the search at the top stands in for the list while something's typed.
/// </summary>
public sealed partial class SettingsPage
{
    /// <summary>
    /// The sidebar: Notcho's name, the search, and every page in a list that scrolls on its own. Every row, results
    /// included, is made here and only shown or hidden after: the AppKit head never realises views added to a page
    /// already on screen.
    /// </summary>
    /// <param name="updatePending">General gets a dot while a new version waits there.</param>
    View Sidebar(bool updatePending)
    {
        var pages = new VerticalStackLayout { Spacing = 1 };
        foreach (var (id, name) in this.CorePageInfo())
            pages.Children.Add(this.SidebarRow(id, name, badge: id == CorePages.General && updatePending));
        foreach (var (group, members) in this.FeatureGroups())
        {
            pages.Children.Add(GroupCaption(CoreSettingsPage.GroupName(this.l, group)));
            foreach (var page in members)
                pages.Children.Add(this.SidebarRow(page.Id, page.Title));
        }

        var (search, field, results) = this.SearchParts();
        var list = new VerticalStackLayout { Padding = new Thickness(10, 2, 10, 18), Children = { pages, results } };
        var scroll = this.sidebarScroll = new ScrollView { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Never };

        // While something's typed, its results stand in for the list of pages.
        void Apply()
        {
            var searching = this.ShowResults(results);
            pages.IsVisible = !searching;
            ((IView)list).InvalidateMeasure();
            ((IView)scroll).InvalidateMeasure();
        }
        search.TextChanged += (_, e) =>
        {
            searchQuery = e.NewTextValue ?? "";
            searchPicked = null;
            Apply();
        };
        // Return opens the first result.
        search.Completed += (_, _) =>
        {
            var first = SettingsSearch.Find(this.searchEntries, searchQuery.Trim()).FirstOrDefault();
            if (first != null)
                this.OpenResult(first);
        };
        Apply();
        // Another page picked while the sidebar stays (see SwapPane): its rows marked again, and the results again too,
        // which mark the result opened.
        this.sidebarMarked = () =>
        {
            foreach (var row in this.sidebarRows)
                row.Mark();
            Apply();
        };

        // Where the sidebar was before the page was built again, and then the page showing brought into view: opened from
        // a link (a tab's "Add ... in Settings") it may be far down the list.
        var placed = false;
        scroll.SizeChanged += (_, _) =>
        {
            if (placed || scroll.Height <= 0)
                return;
            placed = true;
            var y = keptSidebarScroll ?? 0;
            keptSidebarScroll = null;
            this.Dispatcher.Dispatch(async () =>
            {
                await scroll.ScrollToAsync(0, y, false);
                var shown = pages.Children.OfType<View>().FirstOrDefault(v => v.AutomationId == this.SelectedName());
                if (shown != null && String.IsNullOrWhiteSpace(searchQuery))
                    await scroll.ScrollToAsync(shown, ScrollToPosition.MakeVisible, false);
            });
        };

        return new Grid
        {
            BackgroundColor = SettingsLook.Sidebar,
            RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star)],
            Children =
            {
                this.Brand().At(row: 0),
                field.At(row: 1),
                scroll.At(row: 2)
            }
        };
    }

    /// <summary>The name of the page showing, as its sidebar row is named.</summary>
    string? SelectedName() => this.CategoryInfo().FirstOrDefault(c => c.Category == SidebarPage(category)).Name;

    /// <summary>The sidebar row marked for a page: its own, or General for the licenses, which are opened from there and not listed.</summary>
    internal static string SidebarPage(string page) => page == CorePages.Licenses ? CorePages.General : page;

    /// <summary>
    /// The icon beside the name and slogan, at the top of the sidebar. The app's icon is embedded in Core rather than taken
    /// from the head, so every platform has it (the Mac's app icon is an asset catalog, not an image a view can show).
    /// </summary>
    View Brand()
    {
        var icon = new Image
        {
            Source = ImageSource.FromStream(() => typeof(SettingsPage).Assembly.GetManifestResourceStream("Notcho.AppIcon.png")!),
            WidthRequest = 38,
            HeightRequest = 38,
            VerticalOptions = LayoutOptions.Center
        };
        var slogan = Ui.Label("Notcho Notcho Man! We got all the fixins.", 10, color: SettingsLook.Cheese);
        slogan.FontAttributes = FontAttributes.Bold | FontAttributes.Italic;
        slogan.MaxLines = 2;
        slogan.LineBreakMode = LineBreakMode.WordWrap;
        return new Grid
        {
            Padding = new Thickness(18, 18, 16, 14),
            ColumnSpacing = 10,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            Children =
            {
                icon.At(column: 0),
                new VerticalStackLayout
                {
                    Spacing = 1,
                    VerticalOptions = LayoutOptions.Center,
                    Children = { Ui.Label("Notcho", 17, bold: true), slogan }
                }.At(column: 1)
            }
        };
    }

    /// <summary>A group's small capitals over its pages in the sidebar.</summary>
    static Label GroupCaption(string name)
    {
        var caption = Ui.Label(name.ToUpper(), 10, bold: true, color: SettingsLook.GroupCaption);
        caption.CharacterSpacing = 0.8;
        caption.Margin = new Thickness(10, 16, 0, 5);
        return caption;
    }

    /// <summary>
    /// A page's row: its symbol on a tile and its name, filled with cheese when it's the page showing. Named for its
    /// page's name, as the chips it replaces were, which UI tests find it by.
    /// </summary>
    /// <param name="badge">A dot at the end: a new version waits on General.</param>
    /// <param name="note">A second, smaller line: for a search result, the page it opens.</param>
    /// <param name="marked">Filled as the page showing: a search result's own rule, rather than its page's.</param>
    /// <param name="tapped">What a click does: shows the row's page unless given.</param>
    Border SidebarRow(string id, string name, bool badge = false, string? note = null, Func<bool>? marked = null, Action? tapped = null)
    {
        var isMarked = marked ?? (() => id == SidebarPage(category));
        var selected = isMarked();
        var title = Ui.Label(name, 13, bold: selected, color: selected ? SettingsLook.CheeseInk : Ui.Text);
        title.VerticalOptions = LayoutOptions.Center;
        View text = title;
        Label? under = null;
        if (note != null)
        {
            under = Ui.Label(note, 10, color: selected ? SettingsLook.CheeseInk.WithAlpha(0.7f) : Ui.Secondary);
            text = new VerticalStackLayout { Spacing = 0, VerticalOptions = LayoutOptions.Center, Children = { title, under } };
        }

        var row = new Grid
        {
            ColumnSpacing = 10,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { this.Tile(id, 24).At(column: 0), text.At(column: 1) }
        };
        Border? dot = null;
        if (badge)
        {
            dot = new Border
            {
                WidthRequest = 8,
                HeightRequest = 8,
                StrokeThickness = 0,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.Ellipse(),
                BackgroundColor = selected ? SettingsLook.CheeseInk : SettingsLook.Salsa,
                VerticalOptions = LayoutOptions.Center
            };
            row.Children.Add(dot.At(column: 2));
        }

        var entry = new Border
        {
            AutomationId = name,
            StrokeThickness = 0,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 8 },
            BackgroundColor = selected ? SettingsLook.Cheese : Colors.Transparent,
            Padding = new Thickness(7, 5, 10, 5),
            Content = row
        };
        ToolTipProperties.SetText(entry, name);
        this.sidebarRows.Add(new SidebarRowLook(entry, title, under, dot, isMarked, selected));
        return entry.Pressable(tapped ?? (() => this.ShowCategory(id)));
    }

    /// <summary>Every row in the sidebar, pages and search results, to mark again in place (see <see cref="SwapPane"/>).</summary>
    readonly List<SidebarRowLook> sidebarRows = [];

    /// <summary>Marks the page showing in the sidebar again, once another is picked without building the sidebar again.</summary>
    Action? sidebarMarked;

    /// <summary>
    /// A sidebar row's parts that change when it's marked as the page showing, and whether it is: restyled only when that
    /// changes, so a row under the pointer keeps its hover.
    /// </summary>
    sealed class SidebarRowLook(Border entry, Label title, Label? under, Border? dot, Func<bool> isMarked, bool selected)
    {
        bool selected = selected;

        public void Mark()
        {
            var now = isMarked();
            if (now == this.selected)
                return;
            this.selected = now;
            entry.BackgroundColor = now ? SettingsLook.Cheese : Colors.Transparent;
            title.FontAttributes = now ? FontAttributes.Bold : FontAttributes.None;
            title.TextColor = now ? SettingsLook.CheeseInk : Ui.Text;
            if (under != null)
                under.TextColor = now ? SettingsLook.CheeseInk.WithAlpha(0.7f) : Ui.Secondary;
            if (dot != null)
                dot.BackgroundColor = now ? SettingsLook.CheeseInk : SettingsLook.Salsa;
        }
    }

    /// <summary>A page's symbol, white on a rounded tile of its group's colour: the sidebar's and, larger, the header's.</summary>
    Border Tile(string page, double size)
    {
        var symbol = Ui.Symbol(this.SymbolFor(page), Math.Round(size * 0.52), Colors.White);
        symbol.HorizontalOptions = LayoutOptions.Center;
        return new Border
        {
            WidthRequest = size,
            HeightRequest = size,
            StrokeThickness = 0,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = Math.Round(size * 0.28) },
            BackgroundColor = this.TintFor(page),
            VerticalOptions = LayoutOptions.Center,
            Content = symbol
        };
    }

    /// <summary>A page's symbol: Settings' own pages have theirs; a chip's is its own or its tab's (see <see cref="CoreSettingsPage.SymbolOf"/>).</summary>
    string SymbolFor(string page) => page switch
    {
        CorePages.General => "gearshape.fill",
        CorePages.Notch => "laptopcomputer",
        CorePages.Tabs => "square.grid.2x2.fill",
        CorePages.Plate => "dock.rectangle",
        CorePages.Licenses => "doc.text",
        _ => this.pageSymbols.GetValueOrDefault(page, "gearshape.fill")
    };

    /// <summary>A page's tile colour: its group's, so each group reads as one band of colour down the sidebar.</summary>
    Color TintFor(string page) => page switch
    {
        CorePages.General => SettingsLook.Graphite,
        CorePages.Notch => Ui.Purple,
        CorePages.Tabs => SettingsLook.Cyan,
        CorePages.Plate => Ui.Orange,
        CorePages.Licenses => SettingsLook.Guac,
        _ => SettingsLook.GroupTint(this.pageGroups.GetValueOrDefault(page, SettingsGroup.Other))
    };

    /// <summary>The line under a page's title: Settings' own pages have theirs; a chip's page says its own, if any.</summary>
    string? DescriptionFor(string page) => page switch
    {
        CorePages.General => this.l.GeneralDescription,
        CorePages.Notch => this.l.NotchDescription,
        CorePages.Tabs => this.l.TabsDescription,
        CorePages.Plate => this.l.PlateDescription,
        CorePages.Licenses => this.l.LicensesDescription,
        _ => this.chipPage?.Description
    };

    /// <summary>
    /// Over the page's sections: its tile, its name, and a line on what it's for. Outside the table, so it stays put while
    /// the sections scroll under it, as a window's title does.
    /// </summary>
    Grid PageHeader()
    {
        var shown = this.chipPage?.Id ?? (category == CorePages.Licenses || this.CorePageInfo().Any(c => c.Category == category) ? category : CorePages.General);
        var name = shown == CorePages.Licenses ? this.l.Licenses : this.CategoryInfo().FirstOrDefault(c => c.Category == shown).Name ?? this.l.General;
        var texts = new VerticalStackLayout
        {
            Spacing = 3,
            VerticalOptions = LayoutOptions.Center,
            Children = { Ui.Label(name, 22, bold: true) }
        };
        // A page opened from another, rather than from the sidebar, says where it's from and goes back there.
        if (SidebarPage(shown) != shown && this.CategoryInfo().FirstOrDefault(c => c.Category == SidebarPage(shown)).Name is { } from)
        {
            var back = new Border
            {
                StrokeThickness = 0,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 6 },
                BackgroundColor = Colors.Transparent,
                Padding = new Thickness(4, 1, 6, 1),
                Margin = new Thickness(-4, 0, 0, 0),
                HorizontalOptions = LayoutOptions.Start,
                AutomationId = "SettingsBack",
                Content = new HorizontalStackLayout
                {
                    Spacing = 3,
                    Children = { Ui.Symbol("chevron.left", 10, SettingsLook.Cheese), Ui.Label(from, 12, bold: true, color: SettingsLook.Cheese) }
                }
            }.Pressable(() => this.ShowCategory(SidebarPage(shown)));
            texts.Children.Insert(0, back);
        }
        if (this.DescriptionFor(shown) is { Length: > 0 } description)
        {
            var line = Ui.Label(description, 13, color: Ui.Secondary);
            line.MaxLines = 2;
            line.LineBreakMode = LineBreakMode.WordWrap;
            texts.Children.Add(line);
        }

        return new Grid
        {
            BackgroundColor = Ui.Surface,
            ColumnSpacing = 14,
            Padding = new Thickness(SettingsLayout.PaneInset + 2, 26, SettingsLayout.PaneInset, 18),
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            Children = { this.Tile(shown, 44).At(column: 0), texts.At(column: 1) }
        };
    }

    /// <summary>
    /// The search field, and a row for every result made up front and hidden (shown as the search finds it). A result
    /// that isn't a page's own name (a tab) says the page it opens under its name.
    /// </summary>
    (Entry Search, View Field, Layout Results) SearchParts()
    {
        var search = new Entry
        {
            Text = searchQuery,
            Placeholder = this.l.SearchPlaceholder,
            FontSize = 13,
            TextColor = Ui.Text,
            PlaceholderColor = Ui.Tertiary,
            ClearButtonVisibility = ClearButtonVisibility.WhileEditing,
            ReturnType = ReturnType.Search,
            AutomationId = "SettingsSearch"
        };
        // The field as the head draws it, with its own focus ring: a frame round it as well drew two.
        search.Margin = new Thickness(14, 0, 14, 10);
        View field = search;

        var names = this.CategoryInfo().ToDictionary(c => c.Category, c => c.Name);
        var results = new VerticalStackLayout { Spacing = 1 };
        foreach (var entry in this.searchEntries)
        {
            var picked = entry;
            var opens = names.GetValueOrDefault(entry.Page);
            // Opening a result keeps the search, so the others are still there to look through.
            var row = this.SidebarRow(entry.Page, entry.Name, note: opens != null && opens != entry.Name ? opens : null, marked: () => picked.Page == category && (searchPicked == null || searchPicked == picked.Name), tapped: () => this.OpenResult(picked));
            row.BindingContext = entry;
            results.Children.Add(row);
        }
        var nothing = Ui.Label(this.l.SearchNothingFound, 12, color: Ui.Secondary);
        nothing.Margin = new Thickness(10, 8);
        nothing.MaxLines = 3;
        nothing.LineBreakMode = LineBreakMode.WordWrap;
        nothing.AutomationId = "SettingsSearchNothing";
        results.Children.Add(nothing);
        return (search, field, results);
    }

    /// <summary>Shows the rows of what the search finds, or the line saying nothing was; false with nothing typed.</summary>
    bool ShowResults(Layout results)
    {
        var searching = SettingsSearch.IsSearch(searchQuery);
        var found = SettingsSearch.Find(this.searchEntries, searchQuery.Trim());
        foreach (var view in results.Children.OfType<View>())
            view.IsVisible = view.BindingContext is SettingsSearchEntry entry ? found.Contains(entry) : found.Count == 0;
        results.IsVisible = searching;
        return searching;
    }
}

/// <summary>
/// Settings' look: the notch's dark greys, warmed with the website's cheese, salsa and guac, and the colours of the
/// sidebar's groups.
/// </summary>
static class SettingsLook
{
    /// <summary>Nacho cheese: the page showing, in the sidebar.</summary>
    public static readonly Color Cheese = Color.FromArgb("#FFC93C");
    /// <summary>Text on cheese: a deep brown rather than black, as the website's buttons have.</summary>
    public static readonly Color CheeseInk = Color.FromArgb("#2A1704");
    public static readonly Color Salsa = Color.FromArgb("#FF5A4E");
    public static readonly Color Guac = Color.FromArgb("#7DB823");
    /// <summary>The icon's turquoise.</summary>
    public static readonly Color Cyan = Color.FromArgb("#2EB8AC");
    public static readonly Color Graphite = Color.FromArgb("#8E8E93");
    /// <summary>The sidebar: a shade darker than the page, and a touch warm.</summary>
    public static readonly Color Sidebar = Color.FromArgb("#161514");
    /// <summary>The line between the sidebar and the page.</summary>
    public static readonly Color SidebarEdge = Color.FromArgb("#2B2926");
    public static readonly Color GroupCaption = Color.FromRgba(235, 235, 245, 100);
    public static readonly Color SectionHeading = Color.FromRgba(235, 235, 245, 140);
    /// <summary>Footers: dimmer than a row's text, but meant to be read.</summary>
    public static readonly Color Footer = Color.FromRgba(235, 235, 245, 125);
    public static readonly Color RowSeparator = Color.FromArgb("#353537");

    /// <summary>A group's tile colour.</summary>
    public static Color GroupTint(SettingsGroup group) => group switch
    {
        SettingsGroup.Presenting => Salsa,
        SettingsGroup.Deck => Color.FromArgb("#FF9F1C"),
        SettingsGroup.Computers => Cyan,
        SettingsGroup.Screen => Ui.Indigo,
        SettingsGroup.Voice => Ui.Pink,
        SettingsGroup.Glance => Ui.Blue,
        SettingsGroup.Tools => Guac,
        _ => Graphite
    };

    /// <summary>
    /// The page's table, in Settings' look: rounded cards of rows on the pane's grey, small spaced capitals over each,
    /// and footers in a grey that can be read rather than squinted at.
    /// </summary>
    /// <param name="behind">What's behind the rows: the pane's grey, or clear in the notch's panel.</param>
    public static TableView NewTable(Color behind) => new()
    {
        BackgroundColor = behind,
        CellBackgroundColor = Ui.Raised,
        CellSelectedColor = Ui.Separator,
        CellTitleColor = Ui.Text,
        CellTitleFontSize = 13,
        CellDescriptionColor = Ui.Secondary,
        CellDescriptionFontSize = 11,
        CellValueTextColor = Ui.Secondary,
        CellHintTextColor = Ui.Secondary,
        CellAccentColor = Ui.Blue,
        CellIconSize = 18,
        CellPadding = new Thickness(14, 10),
        HeaderBackgroundColor = behind,
        FooterBackgroundColor = behind,
        HeaderTextColor = SectionHeading,
        HeaderFontSize = 11,
        HeaderFontAttributes = FontAttributes.Bold,
        HeaderCharacterSpacing = 0.8,
        HeaderPadding = new Thickness(14, 0, 14, 8),
        FooterTextColor = Footer,
        FooterFontSize = 11.5,
        FooterPadding = new Thickness(14, 8, 14, 0),
        SeparatorColor = RowSeparator,
        // A whole point: half of one fell between pixels and every other line went missing.
        SeparatorHeight = 1,
        // Edge to edge: an indented line showed the pane's grey in its indent, a notch in the card.
        SeparatorPadding = 0,
        SectionSeparatorHeight = 30,
        SectionSeparatorColor = behind
    };

    /// <summary>The corners of a section's card.</summary>
    const double CardRadius = 12;

    /// <summary>Where a section starts down a table's rows, once they're laid out; 0 for one that isn't in it.</summary>
    public static double TopOf(TableView table, TableSection section)
    {
        if (section.Cells.FirstOrDefault() is not { } first || table.Content is not ScrollView { Content: { } rows })
            return 0;
        var top = 0.0;
        for (Element? at = first; at is VisualElement view && view != rows; at = at.Parent)
            top += view.Y;
        // Its name is over its first row.
        return Math.Max(0, top - SectionNameHeight);
    }

    /// <summary>What a section's name takes over its rows, with a little room.</summary>
    const double SectionNameHeight = 34;

    /// <summary>
    /// Rounds each section's rows into one card: the top corners of its first row showing and the bottom of its last. The
    /// table draws rows edge to edge, so those two rows are clipped to their part of the card, and again whenever a row
    /// comes or goes (see <see cref="SettingsKit.Optional"/>) or changes size.
    /// </summary>
    /// <remarks>
    /// Only the first and last rows are clipped, and only when their corners or size change. Every row used to get a new
    /// clip whenever any row of its section changed size (as each does while the page is first laid out, so a section of
    /// n rows took n² clips), and on Windows a view's first clip wraps its native view in another, moving it to a new
    /// parent and laying the table out again, which raised more size changes.
    /// </remarks>
    public static void RoundSections(TableView table)
    {
        foreach (var section in table.Root.Sections)
        {
            var cells = section.Cells.ToList();
            void Round()
            {
                var shown = cells.Where(c => c.IsVisible).ToList();
                foreach (var cell in cells)
                    Clip(cell, top: shown.Count > 0 && cell == shown[0], bottom: shown.Count > 0 && cell == shown[^1]);
            }
            foreach (var cell in cells.Where(c => !Rounded.TryGetValue(c, out _)))
            {
                Rounded.AddOrUpdate(cell, new CardCorners());
                cell.MinimumHeightRequest = 44;
                cell.SizeChanged += (_, _) => Round();
                cell.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == VisualElement.IsVisibleProperty.PropertyName)
                        Round();
                };
            }
            Round();
        }
    }

    /// <summary>
    /// The rows already rounded, with the clip each was last given, so a table rendered again doesn't listen to them twice
    /// and an unchanged clip isn't set again; held weakly, so a closed page's rows go with it.
    /// </summary>
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<CellBase, CardCorners> Rounded = new();

    /// <summary>The corners and size a row's clip was made for.</summary>
    sealed class CardCorners
    {
        public bool Top;
        public bool Bottom;
        public double Width;
        public double Height;
    }

    static void Clip(CellBase cell, bool top, bool bottom)
    {
        if (!Rounded.TryGetValue(cell, out var made))
            return;

        // A row in the middle of its card has square corners: nothing to clip.
        if (!top && !bottom)
        {
            if (cell.Clip != null)
                cell.Clip = null;
            made.Top = made.Bottom = false;
            return;
        }

        if (cell.Width <= 0 || cell.Height <= 0)
            return;
        var same = cell.Clip != null && made.Top == top && made.Bottom == bottom && made.Width == cell.Width && made.Height == cell.Height;
        if (same)
            return;
        made.Top = top;
        made.Bottom = bottom;
        made.Width = cell.Width;
        made.Height = cell.Height;
        var upper = top ? CardRadius : 0;
        var lower = bottom ? CardRadius : 0;
        cell.Clip = new Microsoft.Maui.Controls.Shapes.RoundRectangleGeometry(new CornerRadius(upper, upper, lower, lower), new Rect(0, 0, cell.Width, cell.Height));
    }
}

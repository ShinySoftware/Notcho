using Microsoft.Maui.Controls.Shapes;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// The clipboard history as a carousel of cards: everything copied lately, text and images, latest first
/// with pinned entries ahead of the rest, in columns that scroll sideways a page at a time. Text shows a
/// few lines; links, colours and paths get a look of their own, and images a thumbnail. Picking a card
/// puts it back on the clipboard, ready to paste; a pin keeps one for good, and a cross forgets it. Clear
/// forgets all but the pinned, whatever the filter. Chips across the top show everything, or only images,
/// files or text (links and colours included).
/// </summary>
/// <remarks>
/// The cards fill whatever height the tab is given (see <see cref="TileCarousel"/>): two rows when the
/// panel fits itself to its content. The tab is built again on every change, so where it was scrolled to
/// is kept across a rebuild.
/// </remarks>
sealed class ClipboardTab : Grid
{
    readonly ILauncher launcher;
    /// <summary>Columns of cards across the panel.</summary>
    const int ColumnsShown = 4;
    const double Gap = 8;
    const double TileWidth = (Ui.ContentWidth - (ColumnsShown - 1) * Gap) / ColumnsShown;
    const double TilePadding = 9;
    const double FooterHeight = 16;
    const double TextLine = 15;

    /// <summary>Cards built before the tab shows: the first two pages. The rest follow a batch at a time.</summary>
    const int TilesFirst = ColumnsShown * 2 * 2;
    const int TilesPerBatch = 8;

    static readonly string Monospace = OperatingSystem.IsWindows() ? "Consolas" : OperatingSystem.IsLinux() ? "Monospace" : "Menlo";

    /// <summary>Where the carousel was scrolled to, under which filter: a tab built again for a change carries on from there.</summary>
    static double keptOffset;
    static ClipboardFilter keptFilter;
    /// <summary>A tab built this soon after the history changed is built because of it, rather than opened afresh.</summary>
    static readonly TimeSpan RebuildWithin = TimeSpan.FromSeconds(1);

    readonly ClipboardService clipboard;
    readonly SnippetService snippets;
    readonly ChipTabHost host;
    readonly ClipboardTabLocalized l;
    readonly TimeProvider time;
    /// <summary>Labels whose line count follows the tile height, with the lines the rest of their tile takes.</summary>
    readonly List<(Label Label, double Taken)> fitted = [];

    public ClipboardTab(ClipboardService clipboard, SnippetService snippets, ChipTabHost host, TimeProvider time, ClipboardTabLocalized l, ILauncher launcher)
    {
        this.launcher = launcher;
        this.clipboard = clipboard;
        this.snippets = snippets;
        this.host = host;
        this.l = l;
        Tours.SetName(this, "clipboard.tab");
        this.time = time;
        this.RowSpacing = 8;
        this.RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star)];
        var all = clipboard.Items;
        var filter = clipboard.Filter;
        var list = clipboard.Shown;
        var showingSnippets = snippets.ShowingSnippets;

        var right = new HorizontalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center };
        var header = new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { this.Filters(clipboard, filter, showingSnippets).At(column: 0), right.At(column: 1) }
        };
        this.Children.Add(header.At(row: 0));
        if (showingSnippets)
        {
            right.Children.Add(Ui.Chip(l.EditSnippets, host.OpenSettings, symbol: "square.and.pencil"));
            this.Children.Add(this.SnippetsBody(right).At(row: 1));
            return;
        }
        if (all.Any(i => !i.Pinned))
            right.Children.Add(Ui.Chip(l.Clear, clipboard.Clear, symbol: "trash"));

        if (list.Count == 0)
        {
            var empty = filter switch
            {
                ClipboardFilter.Images => l.NoImages,
                ClipboardFilter.Files => l.NoFiles,
                ClipboardFilter.Text => l.NoText,
                _ => l.Empty
            };
            this.Children.Add(Ui.Card(Ui.Label(empty, 12, color: Ui.Secondary).Centered(), new Thickness(12, 20)).At(row: 1));
            return;
        }

        var carousel = new TileCarousel
        {
            TileWidth = TileWidth,
            Spacing = Gap,
            ColumnsShown = ColumnsShown,
            DefaultRows = 2,
            DefaultTileHeight = 100,
            MinTileHeight = 76,
            MaxTileHeight = 150,
            MaxRows = MostRows
        };
        var scroll = new ScrollView
        {
            Orientation = ScrollOrientation.Horizontal,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
            VerticalScrollBarVisibility = ScrollBarVisibility.Never,
            VerticalOptions = LayoutOptions.Fill,
            Content = carousel
        };
        this.Children.Add(scroll.At(row: 1));
        carousel.Fitted += (_, _) => this.FitLines(carousel.TileHeight);
        Grows(this, scroll, carousel, list.Count);

        var now = time.GetUtcNow();
        var current = clipboard.CurrentId;
        foreach (var item in list.Take(TilesFirst))
            carousel.Children.Add(this.Tile(item, item.Id == current, now));

        // Where it shows: "1-8 of 23", kept current as it scrolls.
        var range = Ui.Label("", 10, color: Ui.Tertiary);
        range.VerticalOptions = LayoutOptions.Center;
        void ShowRange()
        {
            var perColumn = Math.Max(1, carousel.Rows);
            var first = (int)Math.Round(scroll.ScrollX / carousel.ColumnStep) * perColumn;
            var last = Math.Min(list.Count, first + ColumnsShown * perColumn);
            range.Text = list.Count <= ColumnsShown * perColumn ? l.CountOfFormat(list.Count, all.Count) : l.RangeOfFormat(first + 1, last, list.Count);
        }
        // Kept only once a restored position is back, and only while showing: a scroll view being laid
        // out or taken down reports 0, which would lose the place for the next rebuild.
        var settled = false;
        scroll.Scrolled += (_, _) =>
        {
            if (settled && this.IsLoaded)
                keptOffset = scroll.ScrollX;
            ShowRange();
        };
        carousel.Fitted += (_, _) => ShowRange();

        // Paging buttons for a mouse without a sideways wheel; a trackpad swipes. Shown only when there's
        // more than a page, which the first layout tells.
        var back = Ui.SymbolButton("chevron.left", () => Page(scroll, carousel, -1), 11, Ui.Secondary, l.Newer, padding: new Thickness(6, 4));
        var forward = Ui.SymbolButton("chevron.right", () => Page(scroll, carousel, 1), 11, Ui.Secondary, l.Older, padding: new Thickness(6, 4));
        var paging = new HorizontalStackLayout { Spacing = 0, VerticalOptions = LayoutOptions.Center, Children = { back, forward } };
        paging.IsVisible = false;
        carousel.Fitted += (_, _) => paging.IsVisible = list.Count > ColumnsShown * Math.Max(1, carousel.Rows);
        right.Children.Insert(0, paging);
        right.Children.Insert(0, range);

        // Built again for a change (a pick, a pin, a new copy): carry on from where it was - unless the
        // filter changed, which starts again from the newest, as opening the tab afresh does.
        var restore = now - clipboard.ChangedAt < RebuildWithin && keptFilter == filter ? keptOffset : 0;
        keptOffset = restore;
        keptFilter = filter;
        settled = restore <= 0;

        var rest = list.Skip(TilesFirst).ToList();
        // Once the cards are laid out, so the scroll view knows how far it can go.
        void Restore()
        {
            void OnFitted(object? sender, EventArgs e)
            {
                carousel.Fitted -= OnFitted;
                this.Dispatcher.Dispatch(async () =>
                {
                    await scroll.ScrollToAsync(restore, 0, false);
                    settled = true;
                });
            }
            if (restore <= 0)
                return;
            if (carousel.Rows > 0)
                OnFitted(null, EventArgs.Empty);
            else
                carousel.Fitted += OnFitted;
        }
        void AddRest(int from)
        {
            // Switched away before the history was all in.
            if (!this.IsLoaded)
                return;
            foreach (var item in rest.Skip(from).Take(TilesPerBatch))
                carousel.Children.Add(this.Tile(item, item.Id == current, now));
            if (from + TilesPerBatch < rest.Count)
                this.Dispatcher.Dispatch(() => AddRest(from + TilesPerBatch));
            else
                Restore();
        }
        void OnLoaded(object? sender, EventArgs e)
        {
            this.Loaded -= OnLoaded;
            if (rest.Count > 0)
                this.Dispatcher.Dispatch(() => AddRest(0));
            else
                Restore();
        }
        this.Loaded += OnLoaded;
    }

    /// <summary>The most rows the carousel shows, the panel dragged as tall as it goes: past them, the tiles only get taller.</summary>
    const int MostRows = 6;

    /// <summary>
    /// When the panel is dragged taller the carousel is given the height: past its own two rows that's more rows
    /// (up to <see cref="MostRows"/>), with tiles stretched to fill the height and showing more of what's on them,
    /// as far as there are tiles to fill the rows.
    /// At its own size it's given none, and fits itself as it always has.
    /// </summary>
    static void Grows(View tab, ScrollView scroll, TileCarousel carousel, int count)
    {
        var (rows, tile) = carousel.Fit(Double.PositiveInfinity, count);
        var natural = rows * tile + (rows - 1) * carousel.Spacing;
        var most = Math.Min(carousel.MaxRows, (count + ColumnsShown - 1) / ColumnsShown);
        var tallest = most * carousel.MaxTileHeight + (most - 1) * carousel.Spacing;
        GrowingList.Attach(tab, () => tallest - natural, extra =>
        {
            scroll.HeightRequest = extra > 0 ? natural + extra : -1;
            return extra;
        });
    }

    /// <summary>The chips that pick what shows: All, Images, Files, Text, and the snippets after them.</summary>
    View Filters(ClipboardService clipboard, ClipboardFilter selected, bool showingSnippets)
    {
        var row = new HorizontalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center };
        foreach (var filter in Enum.GetValues<ClipboardFilter>())
        {
            var f = filter;
            row.Children.Add(Ui.Chip(this.FilterName(f), () =>
            {
                clipboard.SetFilter(f);
                this.snippets.ShowSnippets(false);
            }, f == selected && !showingSnippets));
        }
        row.Children.Add(Ui.Chip(this.l.FilterSnippets, () => this.snippets.ShowSnippets(true), showingSnippets, symbol: "doc.text"));
        return row;
    }

    /// <summary>
    /// The snippets, as cards in the history's carousel: a click copies one (placeholders filled in), the button pastes
    /// it into the app in front where the head can, and the menu has both and Edit. With none yet, a way to Settings.
    /// </summary>
    View SnippetsBody(HorizontalStackLayout right)
    {
        var all = this.snippets.Snippets;
        if (all.Count == 0)
            return TabParts.Empty("doc.text", Ui.Teal, this.l.NoSnippetsTitle, this.l.NoSnippets, this.l.AddSnippets, this.host.OpenSettings);

        var carousel = new TileCarousel
        {
            TileWidth = TileWidth,
            Spacing = Gap,
            ColumnsShown = ColumnsShown,
            DefaultRows = 2,
            DefaultTileHeight = 100,
            MinTileHeight = 76,
            MaxTileHeight = 150,
            MaxRows = MostRows
        };
        var scroll = new ScrollView
        {
            Orientation = ScrollOrientation.Horizontal,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Never,
            VerticalScrollBarVisibility = ScrollBarVisibility.Never,
            VerticalOptions = LayoutOptions.Fill,
            Content = carousel
        };
        carousel.Fitted += (_, _) => this.FitLines(carousel.TileHeight);
        Grows(this, scroll, carousel, all.Count);
        foreach (var snippet in all)
            carousel.Children.Add(this.SnippetTile(snippet));

        var back = Ui.SymbolButton("chevron.left", () => Page(scroll, carousel, -1), 11, Ui.Secondary, this.l.Newer, padding: new Thickness(6, 4));
        var forward = Ui.SymbolButton("chevron.right", () => Page(scroll, carousel, 1), 11, Ui.Secondary, this.l.Older, padding: new Thickness(6, 4));
        var paging = new HorizontalStackLayout { Spacing = 0, VerticalOptions = LayoutOptions.Center, Children = { back, forward } };
        paging.IsVisible = false;
        carousel.Fitted += (_, _) => paging.IsVisible = all.Count > ColumnsShown * Math.Max(1, carousel.Rows);
        right.Children.Insert(0, paging);
        return scroll;
    }

    View SnippetTile(Snippet snippet)
    {
        var name = Ui.Label(snippet.Title, 12, bold: true);
        name.MaxLines = 1;
        name.LineBreakMode = LineBreakMode.TailTruncation;
        var text = Ui.Label(SnippetText.Preview(snippet.Text, 200), 11, color: Ui.Secondary);
        text.VerticalOptions = LayoutOptions.Start;
        text.VerticalTextAlignment = TextAlignment.Start;
        text.LineBreakMode = LineBreakMode.WordWrap;
        text.MaxLines = 3;
        this.fitted.Add((text, 17));

        var footer = new HorizontalStackLayout { Spacing = 4, HeightRequest = FooterHeight, VerticalOptions = LayoutOptions.End, Children = { Ui.Symbol("doc.text", 9, Ui.Teal) } };
        if (snippet.Abbreviation.Length > 0)
        {
            var abbreviation = Ui.Label(snippet.Abbreviation, 10, color: Ui.Tertiary);
            abbreviation.FontFamily = Monospace;
            footer.Children.Add(abbreviation);
        }

        var content = new Grid
        {
            Padding = new Thickness(TilePadding, TilePadding - 1, TilePadding, TilePadding - 3),
            RowSpacing = 4,
            RowDefinitions = [new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Auto)],
            Children = { new VerticalStackLayout { Spacing = 2, Children = { name, text } }.At(row: 0), footer.At(row: 1) }
        };
        var pick = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            BackgroundColor = Ui.Surface,
            Padding = 0,
            Content = content
        }.Pressable(() => this.snippets.Copy(snippet));
        SemanticProperties.SetDescription(pick, this.l.CopyItemFormat(snippet.Title));
        FlyoutBase.SetContextFlyout(pick, this.SnippetMenu(snippet));
        if (!this.snippets.CanPaste)
            return pick;

        // Paste sits over the card's corner rather than inside it, so a click on it never also copies.
        var paste = Ui.SymbolButton("arrow.up.forward.app", () => this.Paste(snippet), 10, Ui.Tertiary, this.l.PasteSnippetHint, padding: new Thickness(5, 4));
        paste.HorizontalOptions = LayoutOptions.End;
        paste.VerticalOptions = LayoutOptions.End;
        paste.Margin = new Thickness(0, 0, 3, 2);
        return new Grid { Children = { pick, paste } };
    }

    /// <summary>The notch folds away, so the paste goes to the app that was in front.</summary>
    void Paste(Snippet snippet)
    {
        this.host.FoldAway();
        _ = this.snippets.PasteFromNotchAsync(snippet);
    }

    MenuFlyout SnippetMenu(Snippet snippet)
    {
        static MenuFlyoutItem Item(string text, Action clicked)
            => new() { Text = text, Command = new Command(clicked) };

        var menu = new MenuFlyout { Item(this.l.Copy, () => this.snippets.Copy(snippet)) };
        if (this.snippets.CanPaste)
            menu.Add(Item(this.l.PasteSnippet, () => this.Paste(snippet)));
        menu.Add(new MenuFlyoutSeparator());
        menu.Add(Item(this.l.EditSnippets, this.host.OpenSettings));
        return menu;
    }

    string FilterName(ClipboardFilter filter) => filter switch
    {
        ClipboardFilter.Images => this.l.FilterImages,
        ClipboardFilter.Files => this.l.FilterFiles,
        ClipboardFilter.Text => this.l.FilterText,
        _ => this.l.FilterAll
    };

    /// <summary>Scrolls a page of columns newer (-1) or older (1), landing on a column's edge.</summary>
    static void Page(ScrollView scroll, TileCarousel carousel, int direction)
    {
        var step = carousel.ColumnStep;
        var page = Math.Max(1, Math.Floor((scroll.Width + carousel.Spacing) / step)) * step;
        var max = Math.Max(0, scroll.ContentSize.Width - scroll.Width);
        var target = Math.Clamp(Math.Round((scroll.ScrollX + direction * page) / step) * step, 0, max);
        _ = scroll.ScrollToAsync(target, 0, true);
    }

    /// <summary>Gives the labels that grow with the tile as many lines as a tile this tall has room for.</summary>
    void FitLines(double tileHeight)
    {
        var body = tileHeight - 2 * TilePadding - FooterHeight - 4;
        foreach (var (label, taken) in this.fitted)
            label.MaxLines = Math.Max(1, (int)Math.Floor((body - taken) / (label.FontSize + 3)));
    }

    View Tile(ClipboardItem item, bool current, DateTimeOffset now)
    {
        var kind = ClipboardHistory.Kind(item);
        var (symbol, tint) = kind switch
        {
            ClipboardKind.Link => ("link", Ui.Teal),
            ClipboardKind.Colour => ("paintpalette.fill", Ui.Pink),
            ClipboardKind.File => ("folder.fill", Ui.Blue),
            ClipboardKind.Image => ("photo", Ui.Purple),
            _ => ("text.alignleft", Ui.Tertiary)
        };

        var age = Ui.Label(this.Age(now - item.Copied), 10, color: kind == ClipboardKind.Image ? Ui.Text : Ui.Tertiary);
        var footer = new HorizontalStackLayout
        {
            Spacing = 4,
            HeightRequest = FooterHeight,
            VerticalOptions = LayoutOptions.End,
            Children = { Ui.Symbol(symbol, 9, kind == ClipboardKind.Image ? Ui.Text : tint), age }
        };
        // Copied on another Notcho: which one.
        if (item.From is { } from)
            footer.Children.Add(Ui.Label($"· {from}", 10, color: kind == ClipboardKind.Image ? Ui.Text : Ui.Tertiary));

        View face = kind switch
        {
            ClipboardKind.Image => this.ImageFace(item),
            ClipboardKind.Link => this.LinkFace(item, current),
            ClipboardKind.Colour => ColourFace(item),
            ClipboardKind.File => this.FileFace(item, current),
            _ => this.TextFace(item, current)
        };

        View content;
        if (kind == ClipboardKind.Image)
        {
            // The picture fills the card, with its footer on a dark strip across the bottom and its size
            // in a pill at the top, clear of the buttons.
            footer.Margin = new Thickness(TilePadding, 0, TilePadding, 4);
            var size = new Border
            {
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 6 },
                BackgroundColor = Colors.Black.WithAlpha(0.55f),
                Padding = new Thickness(6, 1),
                Margin = new Thickness(6),
                HorizontalOptions = LayoutOptions.Start,
                VerticalOptions = LayoutOptions.Start,
                InputTransparent = true,
                Content = Ui.Label($"{item.Width}×{item.Height}", 9.5, color: Ui.Text)
            };
            content = new Grid
            {
                Children =
                {
                    face,
                    size,
                    new BoxView { Color = Colors.Black.WithAlpha(0.55f), HeightRequest = FooterHeight + 8, VerticalOptions = LayoutOptions.End, InputTransparent = true },
                    footer
                }
            };
        }
        else
        {
            content = new Grid
            {
                Padding = new Thickness(TilePadding, TilePadding - 1, TilePadding, TilePadding - 3),
                RowSpacing = 4,
                RowDefinitions = [new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Auto)],
                Children = { face.At(row: 0), footer.At(row: 1) }
            };
        }

        // The card is the button; the pin and the cross sit over its corner rather than inside it, so a
        // click on them never also picks the entry.
        var pick = new Border
        {
            StrokeThickness = current ? 1.5 : 0,
            Stroke = current ? Ui.Blue : Colors.Transparent,
            StrokeShape = new RoundRectangle { CornerRadius = 12 },
            BackgroundColor = current ? Ui.Raised : Ui.Surface,
            Padding = 0,
            Content = content
        }.Pressable(() => this.clipboard.Pick(item.Id));
        SemanticProperties.SetDescription(pick, this.l.CopyItemFormat(ClipboardService.Describe(item)));
        FlyoutBase.SetContextFlyout(pick, this.Menu(item, kind));

        var onImage = kind == ClipboardKind.Image;
        var actions = new HorizontalStackLayout
        {
            Spacing = 0,
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.End,
            Margin = new Thickness(0, 0, 3, 2),
            Children =
            {
                Ui.SymbolButton(item.Pinned ? "pin.fill" : "pin", () => this.clipboard.TogglePin(item.Id), 10, item.Pinned ? Ui.Orange : onImage ? Ui.Text : Ui.Tertiary, item.Pinned ? this.l.Unpin : this.l.Pin, padding: new Thickness(4, 3)),
                Ui.SymbolButton("xmark", () => this.clipboard.Delete(item.Id), 8, onImage ? Ui.Text : Ui.Tertiary, this.l.Delete, padding: new Thickness(5, 4))
            }
        };

        return new Grid { Children = { pick, actions } };
    }

    View TextFace(ClipboardItem item, bool current)
    {
        var snippet = ClipboardHistory.Snippet(item.Text);
        // Code and other indented, many-lined text keeps its shape in a fixed-width font.
        var code = snippet.Contains('\n') && snippet.Split('\n').Any(l => l.StartsWith("  ", StringComparison.Ordinal) || l.EndsWith('{') || l.EndsWith(';'));
        var text = Ui.Label(snippet, code ? 10.5 : 12, color: current ? Ui.Text : Ui.Secondary);
        if (code)
            text.FontFamily = Monospace;
        text.VerticalOptions = LayoutOptions.Start;
        text.VerticalTextAlignment = TextAlignment.Start;
        text.LineBreakMode = LineBreakMode.WordWrap;
        text.MaxLines = 4;
        this.fitted.Add((text, 0));
        return text;
    }

    View LinkFace(ClipboardItem item, bool current)
    {
        var (host, rest) = ClipboardHistory.SplitLink(item.Text);
        var name = Ui.Label(host, 12, bold: true, color: current ? Ui.Text : Ui.Teal);
        var stack = new VerticalStackLayout { Spacing = 2, Children = { name } };
        if (rest.Length > 0)
        {
            var path = Ui.Label(rest, 10.5, color: Ui.Secondary);
            path.LineBreakMode = LineBreakMode.WordWrap;
            path.MaxLines = 3;
            path.VerticalTextAlignment = TextAlignment.Start;
            this.fitted.Add((path, 17));
            stack.Children.Add(path);
        }
        return stack;
    }

    static View ColourFace(ClipboardItem item)
    {
        ClipboardHistory.TryColour(item.Text, out var rgba);
        var colour = Color.FromRgba((byte)(rgba >> 24), (byte)(rgba >> 16), (byte)(rgba >> 8), (byte)rgba);
        var swatch = new Border
        {
            StrokeThickness = 1,
            Stroke = Ui.Separator,
            StrokeShape = new RoundRectangle { CornerRadius = 7 },
            BackgroundColor = colour
        };
        var code = Ui.Label(item.Text.Trim(), 11, bold: true);
        code.FontFamily = Monospace;
        return new Grid
        {
            RowSpacing = 5,
            RowDefinitions = [new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Auto)],
            Children = { swatch.At(row: 0), code.At(row: 1) }
        };
    }

    View FileFace(ClipboardItem item, bool current)
    {
        var (fileName, folder) = ClipboardHistory.SplitPath(item.Text);
        var name = Ui.Label(fileName, 12, bold: true, color: current ? Ui.Text : Ui.Secondary);
        name.LineBreakMode = LineBreakMode.WordWrap;
        name.MaxLines = 2;
        var stack = new VerticalStackLayout { Spacing = 2, Children = { name } };
        if (folder.Length > 0)
        {
            var path = Ui.Label(folder, 10, color: Ui.Tertiary);
            path.LineBreakMode = LineBreakMode.HeadTruncation;
            path.MaxLines = 1;
            stack.Children.Add(path);
        }
        return stack;
    }

    /// <summary>
    /// The thumbnail, from memory: the service reads them all in at startup and keeps each new one.
    /// One not in yet is read off the main thread and shows when it's in.
    /// </summary>
    View ImageFace(ClipboardItem item)
    {
        var image = new Image { Aspect = Aspect.AspectFill, InputTransparent = true };
        var hash = item.Image!;
        var cached = this.clipboard.Images.CachedThumbnail(hash);
        if (cached != null)
        {
            image.Source = TabParts.FromBytes(cached);
        }
        else
        {
            var store = this.clipboard.Images;
            _ = Task.Run(() => store.Thumbnail(hash)).ContinueWith(t =>
            {
                // A thumbnail that couldn't be made (the image gone, or unreadable) leaves the placeholder.
                if (t.IsCompletedSuccessfully && t.Result is { } bytes)
                    image.Dispatcher.Dispatch(() => image.Source = TabParts.FromBytes(bytes));
            }, TaskScheduler.Default);
        }

        var placeholder = Ui.Symbol("photo", 18, Ui.Tertiary);
        placeholder.HorizontalOptions = LayoutOptions.Center;
        return new Grid
        {
            BackgroundColor = Ui.Raised,
            Children = { placeholder, image }
        };
    }

    /// <summary>The card's right-click menu: its buttons, and opening a link.</summary>
    MenuFlyout Menu(ClipboardItem item, ClipboardKind kind)
    {
        static MenuFlyoutItem Item(string text, Action clicked)
            => new() { Text = text, Command = new Command(clicked) };

        var menu = new MenuFlyout { Item(this.l.Copy, () => this.clipboard.Pick(item.Id)) };
        if (kind == ClipboardKind.Link)
            menu.Add(Item(this.l.OpenLink, () => TabParts.Open(this.launcher, item.Text.Trim().StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? "https://" + item.Text.Trim() : item.Text.Trim())));
        menu.Add(new MenuFlyoutSeparator());
        menu.Add(Item(item.Pinned ? this.l.Unpin : this.l.Pin, () => this.clipboard.TogglePin(item.Id)));
        menu.Add(Item(this.l.Delete, () => this.clipboard.Delete(item.Id)));
        return menu;
    }

    string Age(TimeSpan ago) => ago switch
    {
        { TotalMinutes: < 1 } => this.l.AgeNow,
        { TotalHours: < 1 } => this.l.AgeMinutesFormat((int)ago.TotalMinutes),
        { TotalDays: < 1 } => this.l.AgeHoursFormat((int)ago.TotalHours),
        _ => this.l.AgeDaysFormat((int)ago.TotalDays)
    };

}


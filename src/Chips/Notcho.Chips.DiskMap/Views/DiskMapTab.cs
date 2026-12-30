using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// The disk map tab. Before a scan, the places to measure (the home folder, each disk, a folder picked) and Scan; while
/// it scans, how far it's got and Stop; then the folder shown: the breadcrumbs back up, a chip for each kind of file it
/// holds with what they come to, a treemap of what's in it, and a row for each thing in it, biggest first, with a bar of
/// its share, its size and how many files. Tapping a folder's row goes into it. Each row can be shown in the file manager
/// and, where the head can and the place isn't protected, moved to the Trash after a confirmation naming it and its size;
/// a protected row says why instead.
/// </summary>
/// <remarks>
/// Built again whole when the folder shown, the filter or the scan's state changes (so the treemap is drawn once per folder
/// shown); a scan's progress is set in place as the panel ticks.
/// </remarks>
sealed class DiskMapTab : VerticalStackLayout, ILiveView
{
    const double RowHeight = 34;
    /// <summary>Rows shown before the list scrolls, at the tab's own size.</summary>
    const int RowsShown = 7;
    /// <summary>The most rows made for one folder; the rest are summed in a line under them.</summary>
    const int MostRows = 120;
    /// <summary>The most blocks the treemap draws one by one; the rest are one grey block.</summary>
    const int MostBlocks = 24;
    const double TreemapHeight = 92;

    /// <summary>The rows' and blocks' colours, in turn, so a row and its block match.</summary>
    static readonly Color[] Palette = [Ui.Blue, Ui.Teal, Ui.Green, Ui.Yellow, Ui.Orange, Ui.Pink, Ui.Purple, Ui.Indigo];

    readonly DiskMapService map;
    readonly DiskMapTabLocalized l;

    /// <summary>The scan's progress, set in place as the panel ticks; null when no scan is under way.</summary>
    readonly Label? progress;

    public DiskMapTab(DiskMapService map, DiskMapTabLocalized l)
    {
        this.map = map;
        this.l = l;
        this.Spacing = 8;

        if (map.Confirming is { } confirming)
        {
            this.Children.Add(this.Confirmation(confirming));
            return;
        }
        if (map.Scanning)
        {
            this.progress = Ui.Label(this.Progress(), 11, color: Ui.Tertiary);
            this.Children.Add(this.Working());
            this.Children.Add(Note(l.NotScanned));
            return;
        }
        if (map.Root is not { } root || map.ChoosingPlace)
        {
            this.BuildPlaces();
            return;
        }
        this.BuildMap(map.Shown ?? root);
    }

    public void Tick()
    {
        if (this.progress != null)
            this.progress.Text = this.Progress();
    }

    string Progress() => this.map.Scanner is { } scanner
        ? this.l.ProgressFormat(scanner.Files.ToString("N0"), scanner.Folders.ToString("N0"), ByteText.Bytes(scanner.Bytes))
        : "";

    // ---------------------------------------------------------------------------------------------
    // Before a scan
    // ---------------------------------------------------------------------------------------------

    /// <summary>The places to measure, the one picked lit, and Scan: the only way anything is measured.</summary>
    void BuildPlaces()
    {
        this.Children.Add(Ui.Caption(this.l.Where));
        var places = new List<MapPlace> { MapPlaces.Home };
        places.AddRange(this.map.Disks);
        if (this.map.Picked is { } picked)
            places.Add(picked);
        var chips = places.Select(p => Chip(this.PlaceName(p), () => this.map.Choose(p), selected: p == this.map.Place, tint: Ui.Blue, symbol: Symbol(p.Kind), id: $"diskmap.place.{p.Kind}")).ToList();
        if (this.map.CanPick)
            chips.Add(Chip(this.l.PickFolder, () => _ = this.map.PickFolderAsync(this.l.PickTitle), symbol: "folder", id: "diskmap.pick"));
        this.Children.Add(SettingsKit.ChipRows(chips, Ui.ContentWidth));

        var buttons = new HorizontalStackLayout { Spacing = 8 };
        buttons.Children.Add(Ui.Chip(this.l.Scan, () => _ = this.map.ScanAsync(), selected: true, tint: Ui.Blue, symbol: "magnifyingglass", id: "diskmap.scan").Named("diskmap.scan"));
        if (this.map.Root != null)
            buttons.Children.Add(Ui.Chip(this.l.BackToMap, () => this.map.ShowPlaces(false), id: "diskmap.back").Named("diskmap.back"));
        this.Children.Add(buttons);
        this.Children.Add(Note(this.map.Stopped ? this.l.ScanStopped : this.l.NotScanned));
    }

    /// <summary>What's being measured, how far it's got, and Stop.</summary>
    View Working()
    {
        var caption = Ui.Caption(this.l.ScanningFormat(this.PlaceName(this.map.Place)));
        var spinner = new ActivityIndicator { IsRunning = true, Color = Ui.Secondary, WidthRequest = 14, HeightRequest = 14, VerticalOptions = LayoutOptions.Center };
        this.progress!.VerticalOptions = LayoutOptions.Center;
        this.progress.MaxLines = 1;
        var row = new HorizontalStackLayout { Spacing = 8, Children = { spinner, this.progress } };
        View stop = this.map.Stopping
            ? Ui.Label(this.l.Stopping, 11, color: Ui.Tertiary).CenteredVertically()
            : Ui.Chip(this.l.Stop, this.map.Stop, symbol: "stop.fill", id: "diskmap.stop").Named("diskmap.stop");
        return new Grid
        {
            RowSpacing = 6,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto)],
            Children = { caption.At(), row.At(row: 1), stop.At(rowSpan: 2, column: 1) }
        };
    }

    // ---------------------------------------------------------------------------------------------
    // The map
    // ---------------------------------------------------------------------------------------------

    void BuildMap(MapNode shown)
    {
        var filter = this.map.Filter;
        this.Children.Add(this.Header(shown));
        if (this.Kinds(shown) is { } kinds)
            this.Children.Add(kinds);

        var rows = shown.Children
            .Where(c => c.BytesOf(filter) > 0 || (filter == null && c.CantRead))
            .OrderByDescending(c => c.BytesOf(filter))
            .ThenBy(c => c.IsRest)
            .ToList();
        if (rows.Count == 0)
        {
            this.Children.Add(Note(filter == null ? this.l.Empty : this.l.NothingOfKind));
        }
        else
        {
            if (rows.Count > 1)
                this.Children.Add(this.Treemap(shown, rows, filter));
            this.Children.Add(this.List(shown, rows, filter));
        }
        this.AddNotes(shown);
    }

    /// <summary>The breadcrumbs back up to the top, and Scan again (with how long ago) and Elsewhere.</summary>
    View Header(MapNode shown)
    {
        var trail = new HorizontalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center };
        var crumbs = MapTrail.Of(shown, 4);
        foreach (var (crumb, at) in crumbs.Select((c, i) => (c, i)))
        {
            if (at > 0)
                trail.Children.Add(Ui.Symbol("chevron.right", 8, Ui.Tertiary));
            trail.Children.Add(this.Crumb(crumb, ReferenceEquals(crumb, shown)));
        }

        var right = new HorizontalStackLayout { Spacing = 8, VerticalOptions = LayoutOptions.Center };
        if (this.map.MappedAt is { } mappedAt)
        {
            var age = Ui.Label(this.l.ScannedFormat(TabParts.Age(DateTimeOffset.UtcNow - mappedAt)), 10, color: Ui.Tertiary);
            age.VerticalOptions = LayoutOptions.Center;
            right.Children.Add(age);
        }
        right.Children.Add(Ui.Chip(this.l.ScanAgain, () =>
        {
            if (this.map.Mapped is { } mapped)
                this.map.Choose(mapped);
            _ = this.map.ScanAsync();
        }, symbol: "arrow.clockwise", id: "diskmap.rescan").Named("diskmap.rescan"));
        right.Children.Add(Ui.Chip(this.l.Elsewhere, () => this.map.ShowPlaces(true), id: "diskmap.elsewhere").Named("diskmap.elsewhere"));

        return new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { trail.At(), right.At(column: 1) }
        };
    }

    /// <summary>A breadcrumb: a folder up the way (tapped, it's shown), the folder shown in white, or the gap left out.</summary>
    View Crumb(MapNode? folder, bool isShown)
    {
        if (folder == null)
            return Ui.Label("…", 12, color: Ui.Tertiary).CenteredVertically();
        var name = folder.Parent == null && this.map.Mapped is { } mapped ? this.PlaceName(mapped) : folder.Name;
        var label = Ui.Label(Shorten(name, 22), 12, bold: isShown, color: isShown ? Ui.Text : Ui.Secondary);
        label.MaxLines = 1;
        label.VerticalOptions = LayoutOptions.Center;
        var crumb = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 6 },
            BackgroundColor = Colors.Transparent,
            Padding = new Thickness(5, 3),
            Content = label
        };
        SemanticProperties.SetDescription(crumb, name);
        return isShown ? crumb : crumb.Pressable(() => this.map.Open(folder)).Named("diskmap.crumb");
    }

    /// <summary>All, and a chip for each kind the folder holds with what it comes to: picked, the rows are sized by it.</summary>
    View? Kinds(MapNode shown)
    {
        var held = MapKinds.All.Where(k => shown.BytesOf(k) > 0 || this.map.Filter == k).ToList();
        if (held.Count == 0)
            return null;
        var chips = new List<View> { Chip(this.l.All, () => this.map.SetFilter(null), selected: this.map.Filter == null, id: "diskmap.kind.all") };
        chips.AddRange(held.Select(k => Chip($"{this.KindName(k)} {ByteText.Bytes(shown.BytesOf(k))}", () => this.map.SetFilter(this.map.Filter == k ? null : k), selected: this.map.Filter == k, tint: Ui.Teal, id: $"diskmap.kind.{k}")));
        return SettingsKit.ChipRows(chips, Ui.ContentWidth);
    }

    /// <summary>The treemap of the rows: drawn once, as the tab is built for this folder, never animated.</summary>
    View Treemap(MapNode shown, IReadOnlyList<MapNode> rows, MapKind? filter)
    {
        var blocks = rows.Take(MostBlocks)
            .Select((r, i) => new TreemapBlock(r.BytesOf(filter), r.IsRest ? Ui.Raised : Palette[i % Palette.Length], this.RowName(r)))
            .ToList();
        var others = rows.Skip(MostBlocks).Sum(r => r.BytesOf(filter));
        if (others > 0)
            blocks.Add(new TreemapBlock(others, Ui.Raised, ""));
        var view = new GraphicsView
        {
            Drawable = new TreemapDrawable(blocks),
            HeightRequest = TreemapHeight,
            BackgroundColor = Colors.Transparent,
            InputTransparent = true
        };
        SemanticProperties.SetDescription(view, this.l.TreemapDescriptionFormat(shown.Parent == null && this.map.Mapped is { } mapped ? this.PlaceName(mapped) : shown.Name));
        return view;
    }

    /// <summary>The rows, biggest first, in a card that scrolls past <see cref="RowsShown"/>; past <see cref="MostRows"/>, a line for the rest.</summary>
    View List(MapNode shown, IReadOnlyList<MapNode> rows, MapKind? filter)
    {
        var whole = Math.Max(1, shown.BytesOf(filter));
        var list = new VerticalStackLayout { Spacing = 0 };
        foreach (var (row, at) in rows.Take(MostRows).Select((r, i) => (r, i)))
            list.Children.Add(this.Row(row, at, whole, filter));
        var more = rows.Skip(MostRows).ToList();
        if (more.Count > 0)
        {
            var line = Ui.Label(this.l.MoreFormat(more.Count.ToString("N0"), ByteText.Bytes(more.Sum(r => r.BytesOf(filter)))), 11, color: Ui.Tertiary);
            line.Padding = new Thickness(26, 6, 0, 6);
            list.Children.Add(line);
        }
        var lines = Math.Min(rows.Count, MostRows) + (more.Count > 0 ? 1 : 0);
        var scroller = GrowingList.Attach(this, list, Math.Min(lines, RowsShown) * RowHeight);
        return Ui.Card(scroller, new Thickness(10, 4, 4, 4));
    }

    /// <summary>
    /// A row: its symbol in its block's colour, its name over a bar of its share of the folder, its size and how many
    /// files; tapping a folder goes into it. Beside it, Show in the file manager, and Move to Trash or why it's protected.
    /// </summary>
    View Row(MapNode node, int at, long whole, MapKind? filter)
    {
        var tint = node.IsRest ? Ui.Tertiary : at < MostBlocks ? Palette[at % Palette.Length] : Ui.Secondary;
        var symbol = Ui.Symbol(node.IsFolder ? "folder.fill" : node.IsRest ? "doc.on.doc" : "doc.fill", 12, tint);
        symbol.VerticalOptions = LayoutOptions.Center;

        var name = Ui.Label(this.RowName(node), 12, color: node.IsRest ? Ui.Secondary : Ui.Text);
        name.MaxLines = 1;
        name.LineBreakMode = LineBreakMode.MiddleTruncation;
        var bar = new GraphicsView
        {
            Drawable = new CapsuleDrawable { Value = (double)node.BytesOf(filter) / whole, Fill = tint, Track = Ui.Raised },
            HeightRequest = 4,
            BackgroundColor = Colors.Transparent,
            InputTransparent = true
        };
        var text = new VerticalStackLayout { Spacing = 3, VerticalOptions = LayoutOptions.Center, Children = { name, bar } };

        var size = Ui.Label(node.CantRead ? "—" : ByteText.Bytes(node.BytesOf(filter)), 11, color: Ui.Text);
        size.HorizontalTextAlignment = TextAlignment.End;
        size.VerticalOptions = LayoutOptions.Center;
        var count = Ui.Label(node.CantRead ? this.l.CantRead : node.Items == 1 ? this.l.OneFile : this.l.FilesFormat(node.Items.ToString("N0")), 10, color: Ui.Tertiary);
        count.HorizontalTextAlignment = TextAlignment.End;
        count.VerticalOptions = LayoutOptions.Center;
        count.MaxLines = 1;
        count.LineBreakMode = LineBreakMode.TailTruncation;

        var opens = node.IsFolder && !node.IsRest && node.Children.Count > 0;
        var body = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 6 },
            BackgroundColor = Colors.Transparent,
            HeightRequest = RowHeight,
            Padding = new Thickness(2, 0, 4, 0),
            Content = new Grid
            {
                ColumnSpacing = 8,
                ColumnDefinitions = [new ColumnDefinition(18), new ColumnDefinition(GridLength.Star), new ColumnDefinition(68), new ColumnDefinition(84)],
                Children = { symbol.At(), text.At(column: 1), size.At(column: 2), count.At(column: 3) }
            }
        };
        SemanticProperties.SetDescription(body, $"{name.Text}, {size.Text}, {count.Text}");
        View left = opens ? body.Pressable(() => this.map.Open(node)).Named("diskmap.row") : body;

        return new Grid
        {
            ColumnSpacing = 4,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { left.At(), this.Actions(node).At(column: 1) }
        };
    }

    /// <summary>Show in the file manager, and Move to Trash where it's offered, or why a protected row stays.</summary>
    View Actions(MapNode node)
    {
        var actions = new HorizontalStackLayout { Spacing = 0, VerticalOptions = LayoutOptions.Center };
        if (this.map.FileManagerName is { } manager)
            actions.Children.Add(Ui.SymbolButton("magnifyingglass", () => this.map.Reveal(node), 11, Ui.Secondary, this.l.RevealFormat(manager), id: "diskmap.reveal").Named("diskmap.reveal"));
        if (!this.map.Trash.CanTrash || node.IsRest)
            return actions;

        var why = this.map.Trash.Why(node);
        if (why == ProtectedReason.None)
        {
            actions.Children.Add(Ui.SymbolButton("trash", () => this.map.AskToTrash(node), 11, Ui.Secondary, this.TrashName(), id: "diskmap.trash").Named("diskmap.trash"));
            return actions;
        }
        // Protected: a lock with why, never the action.
        var reason = Ui.Label(this.Reason(why), 10, color: Ui.Tertiary);
        reason.MaxLines = 1;
        reason.LineBreakMode = LineBreakMode.TailTruncation;
        reason.WidthRequest = 96;
        reason.VerticalOptions = LayoutOptions.Center;
        var locked = new HorizontalStackLayout { Spacing = 3, Padding = new Thickness(4, 0), Children = { Ui.Symbol("lock.fill", 9, Ui.Tertiary), reason } };
        SemanticProperties.SetDescription(locked, $"{this.l.Protected}: {reason.Text}");
        actions.Children.Add(locked);
        return actions;
    }

    /// <summary>What the folder holds that couldn't be read, and what the last Move to Trash came to.</summary>
    void AddNotes(MapNode shown)
    {
        if (this.map.Trashing)
            this.Children.Add(Note(this.l.Trashing));
        else if (this.map.LastTrash is { } last)
            this.Children.Add(Note(this.TrashOutcome(last.Outcome, last.Name, last.Bytes), last.Outcome == MapTrashOutcome.Moved ? Ui.Secondary : Ui.Orange));
        if (shown.Unreadable > 0)
        {
            var count = shown.Unreadable.ToString("N0");
            this.Children.Add(Note(OperatingSystem.IsMacOS() ? this.l.UnreadableMacFormat(count) : this.l.UnreadableFormat(count)));
        }
    }

    string TrashOutcome(MapTrashOutcome outcome, string name, long bytes) => outcome switch
    {
        MapTrashOutcome.Moved => OperatingSystem.IsWindows() ? this.l.MovedBinFormat(name, ByteText.Bytes(bytes)) : this.l.MovedFormat(name, ByteText.Bytes(bytes)),
        MapTrashOutcome.Refused => this.l.RefusedFormat(name),
        _ => this.l.LeftFormat(name)
    };

    // ---------------------------------------------------------------------------------------------
    // The confirmation
    // ---------------------------------------------------------------------------------------------

    /// <summary>The row to move, by name, with its size and how many files, and Cancel or Move to Trash: shown every time.</summary>
    View Confirmation(MapNode node)
    {
        var title = Ui.Label(OperatingSystem.IsWindows() ? this.l.ConfirmBinFormat(node.Name) : this.l.ConfirmFormat(node.Name), 13, bold: true, color: Ui.Text);
        title.LineBreakMode = LineBreakMode.WordWrap;
        title.MaxLines = 3;
        var amount = node.Items == 1 ? this.l.OneFile : this.l.FilesFormat(node.Items.ToString("N0"));
        var size = Ui.Label($"{ByteText.Bytes(node.Bytes)} · {amount}", 12, color: Ui.Text);
        var where = Ui.Label(Home(MapPlaces.AsShown(node.Path)), 10, color: Ui.Tertiary);
        where.MaxLines = 2;
        where.LineBreakMode = LineBreakMode.MiddleTruncation;
        var note = Note(this.l.ConfirmNote);

        var buttons = new HorizontalStackLayout
        {
            Spacing = 8,
            HorizontalOptions = LayoutOptions.End,
            Children =
            {
                Ui.Chip(this.l.Cancel, this.map.CancelTrash, id: "diskmap.cancel").Named("diskmap.cancel"),
                Ui.Chip(this.TrashName(), () => _ = this.map.ConfirmTrashAsync(), selected: true, tint: Ui.Red, symbol: "trash.fill", id: "diskmap.confirm").Named("diskmap.confirm")
            }
        };
        return new VerticalStackLayout
        {
            Spacing = 8,
            Children = { title, Ui.Card(new VerticalStackLayout { Spacing = 4, Children = { size, where } }, new Thickness(12, 8)), note, buttons }
        };
    }

    // ---------------------------------------------------------------------------------------------
    // Words
    // ---------------------------------------------------------------------------------------------

    string TrashName() => OperatingSystem.IsWindows() ? this.l.MoveToRecycleBin : this.l.MoveToTrash;

    string RowName(MapNode node) => node.IsRest ? this.l.SmallerFilesFormat(node.Items.ToString("N0")) : node.Name;

    string PlaceName(MapPlace place) => place.Kind == MapPlaceKind.Home ? this.l.Home : place.Name;

    string KindName(MapKind kind) => kind switch
    {
        MapKind.Videos => this.l.Videos,
        MapKind.Audio => this.l.Audio,
        MapKind.Photos => this.l.Photos,
        MapKind.Apps => this.l.Apps,
        MapKind.Documents => this.l.Documents,
        _ => this.l.Archives
    };

    string Reason(ProtectedReason why) => why switch
    {
        ProtectedReason.System => this.l.ReasonSystem,
        ProtectedReason.Secret => this.l.ReasonSecret,
        ProtectedReason.Store => this.l.ReasonStore,
        ProtectedReason.SystemCache => this.l.ReasonSystemCache,
        ProtectedReason.ProjectState => this.l.ReasonProjectState,
        ProtectedReason.UserFolder => this.l.ReasonUserFolder,
        ProtectedReason.Home => this.l.ReasonHome,
        ProtectedReason.Notcho => this.l.ReasonNotcho,
        _ => this.l.Protected
    };

    static string Symbol(MapPlaceKind kind) => kind switch
    {
        MapPlaceKind.Home => "house.fill",
        MapPlaceKind.Disk => "externaldrive.fill",
        _ => "folder.fill"
    };

    /// <summary>A chip as wide as its text, so <see cref="SettingsKit.ChipRows"/> can pack them.</summary>
    static View Chip(string text, Action tapped, bool selected = false, Color? tint = null, string? symbol = null, string? id = null)
    {
        var chip = Ui.Chip(text, tapped, selected, tint, symbol, id: id);
        chip.WidthRequest = Math.Ceiling(Ui.Platform.TextWidth(text, 12, bold: true)) + 24 + (symbol != null ? 16 : 0);
        return id == null ? chip : chip.Named(id);
    }

    static Label Note(string text, Color? color = null)
    {
        var label = Ui.Label(text, 11, color: color ?? Ui.Tertiary);
        label.LineBreakMode = LineBreakMode.WordWrap;
        label.MaxLines = 4;
        return label;
    }

    static string Shorten(string name, int most) => name.Length <= most ? name : name[..(most - 1)] + "…";

    /// <summary>A path with the home folder as <c>~</c>, as it's read.</summary>
    static string Home(string path)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return path.StartsWith(home + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? "~" + path[home.Length..] : path;
    }
}

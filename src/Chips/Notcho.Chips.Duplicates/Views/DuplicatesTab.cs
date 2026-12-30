using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// The Duplicates tab: Scan (or what a scan is doing, and Stop), then the groups found, biggest saving first, each with its
/// files (the one to keep first, by the rule in Settings), their folder, date and size, a picture's thumbnail beside it;
/// Select all duplicates, Deselect all, what the selection frees, and Move to Trash, which first lists what goes and what
/// stays. Nothing is looked at until Scan is clicked.
/// </summary>
/// <remarks>
/// Built again when a scan starts or ends or the confirmation shows; a file selected or unselected (one at a time or all
/// at once) is restyled in place, as building every thumbnail again for a tap would be slow.
/// </remarks>
sealed class DuplicatesTab : VerticalStackLayout, ILiveView
{
    const double RowHeight = 34;
    /// <summary>Lines shown before the list scrolls.</summary>
    const int RowsShown = 9;
    /// <summary>Groups listed; the rest are counted under them, and Select all takes them too.</summary>
    const int GroupsShown = 60;
    /// <summary>Pictures given a thumbnail: the first this many, as each is read whole to be drawn.</summary>
    const int ThumbnailsShown = 30;
    /// <summary>A picture bigger than this is shown without a thumbnail, as reading it to draw one isn't cheap.</summary>
    const long ThumbnailMostBytes = 40L * 1024 * 1024;

    static readonly HashSet<string> Pictures = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".gif", ".heic", ".webp", ".bmp", ".tif", ".tiff" };

    /// <summary>Where the list was scrolled to: kept across rebuilds, so a scan's end or a move doesn't send it to the top.</summary>
    static double scrolledTo;

    readonly DuplicatesService duplicates;
    readonly ChipTabHost host;
    readonly DuplicatesTabLocalized l;
    readonly List<(DuplicateFile File, Image Tick, View Line)> rows = [];
    Label? progress;
    Label? summary;

    public DuplicatesTab(DuplicatesService duplicates, ChipTabHost host, DuplicatesTabLocalized l)
    {
        this.duplicates = duplicates;
        this.host = host;
        this.l = l;
        this.Spacing = 8;

        if (duplicates.Confirming)
        {
            this.Children.Add(this.Confirmation());
            return;
        }

        this.Children.Add(this.Header());
        if (duplicates.Last is { } scan && scan.Groups.Count > 0)
            this.Children.Add(this.List(scan));
        else
            this.Children.Add(this.Note(this.Empty(duplicates.Last)));
        this.Children.Add(this.Footer());
    }

    /// <summary>Where it looks, and Scan (with how long ago the last was), or what's under way.</summary>
    View Header()
    {
        var folders = this.duplicates.Folders;
        var where = folders.Count == 0
            ? this.l.NoFolders
            : this.l.InFormat(String.Join(", ", folders.Select(f => Path.GetFileName(Path.TrimEndingDirectorySeparator(f)))));
        var caption = Ui.Label(where, 11, color: Ui.Secondary);
        caption.MaxLines = 1;
        caption.LineBreakMode = LineBreakMode.TailTruncation;
        caption.VerticalOptions = LayoutOptions.Center;
        var status = this.duplicates.Scanning || this.duplicates.Trashing ? this.Working() : this.ScanButton(folders.Count > 0);
        status.VerticalOptions = LayoutOptions.Center;
        return new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { caption.At(column: 0), status.At(column: 1) }
        };
    }

    /// <summary>A spinner, how far it's got (kept up to date by <see cref="Tick"/>), and Stop.</summary>
    View Working()
    {
        this.progress = Ui.Label(this.ProgressText(), 11, color: Ui.Tertiary);
        this.progress.MaxLines = 1;
        this.progress.VerticalOptions = LayoutOptions.Center;
        var spinner = new ActivityIndicator { IsRunning = true, Color = Ui.Secondary, WidthRequest = 14, HeightRequest = 14, VerticalOptions = LayoutOptions.Center };
        var row = new HorizontalStackLayout { Spacing = 8, Children = { spinner, this.progress } };
        if (this.duplicates.Scanning && !this.duplicates.Stopping)
        {
            var stop = Ui.Chip(this.l.Stop, this.duplicates.Stop, symbol: "stop.fill", id: "Duplicates stop");
            stop.VerticalOptions = LayoutOptions.Center;
            row.Children.Add(stop);
        }
        return row;
    }

    string ProgressText()
    {
        if (this.duplicates.Trashing)
            return this.l.Trashing;
        if (this.duplicates.Stopping)
            return this.l.Stopping;
        var progress = this.duplicates.Progress;
        return progress.Stage switch
        {
            DuplicateStage.Comparing => this.l.ComparingFormat(progress.Done.ToString("N0"), progress.Of.ToString("N0")),
            DuplicateStage.Hashing => this.l.ReadingFormat(ByteText.Bytes(progress.Done), ByteText.Bytes(progress.Of)),
            _ => this.l.LookingFormat(progress.Done.ToString("N0"))
        };
    }

    /// <summary>Scan, or Scan again beside how long ago the last scan was: the only way anything is looked at.</summary>
    View ScanButton(bool canScan)
    {
        if (!canScan)
            return Ui.Chip(this.l.Settings, () => this.host.OpenSettings(), symbol: "gearshape.fill", id: "Duplicates settings");
        if (this.duplicates.Last is not { } last)
            return Ui.Chip(this.l.Scan, () => _ = this.duplicates.ScanAsync(), selected: true, tint: Ui.Blue, symbol: "magnifyingglass", id: "Duplicates scan");
        var age = Ui.Label(this.l.ScannedFormat(TabParts.Age(DateTimeOffset.UtcNow - last.At)), 11, color: Ui.Tertiary);
        age.VerticalOptions = LayoutOptions.Center;
        var again = Ui.Chip(this.l.ScanAgain, () => _ = this.duplicates.ScanAsync(), symbol: "arrow.clockwise", id: "Duplicates scan");
        return new HorizontalStackLayout { Spacing = 8, Children = { age, again } };
    }

    /// <summary>What shows with no groups: not scanned yet, or nothing found.</summary>
    string Empty(DuplicateScan? scan)
    {
        if (scan == null)
            return this.duplicates.Stopped ? this.l.ScanStopped : this.l.NotScanned;
        return this.l.NoneFormat(ByteText.Bytes(this.duplicates.MinimumBytes), scan.Looked.ToString("N0"));
    }

    /// <summary>The groups, a caption over each, in a card that scrolls past <see cref="RowsShown"/> lines.</summary>
    View List(DuplicateScan scan)
    {
        var keep = this.duplicates.Keep;
        var groups = scan.Groups.OrderByDescending(g => DuplicateRules.Saving(g, keep)).ThenByDescending(g => g.Size).ToList();
        // Clear of the scroll bar, which is drawn over the content at the right.
        var list = new VerticalStackLayout { Spacing = 0, Padding = new Thickness(0, 0, 16, 0) };
        var lines = 0;
        var thumbnails = 0;
        foreach (var group in groups.Take(GroupsShown))
        {
            list.Children.Add(this.Caption(group, keep, lines == 0));
            foreach (var file in DuplicateRules.Ordered(group, keep))
            {
                var thumb = thumbnails < ThumbnailsShown && IsPicture(file);
                if (thumb)
                    thumbnails++;
                list.Children.Add(this.Row(group, file, thumb));
            }
            lines += group.Files.Count + 1;
        }
        if (groups.Count > GroupsShown)
        {
            var more = Ui.Label(this.l.MoreFormat((groups.Count - GroupsShown).ToString("N0")), 11, color: Ui.Tertiary);
            more.Margin = new Thickness(0, 8, 0, 4);
            list.Children.Add(more);
        }
        var scroller = GrowingList.Attach(this, list, Math.Min(lines, RowsShown) * RowHeight);
        // Put back where it was once it's laid out (AppKit's scroll views otherwise start wherever they like).
        var restored = false;
        scroller.SizeChanged += (_, _) =>
        {
            if (restored || scroller.Height <= 0)
                return;
            restored = true;
            var to = scrolledTo;
            this.Dispatcher.Dispatch(() =>
            {
                _ = scroller.ScrollToAsync(0, to, false);
                scroller.Scrolled += (_, e) => scrolledTo = e.ScrollY;
            });
        };
        return Ui.Card(scroller, new Thickness(12, 4, 4, 4));
    }

    /// <summary>A group's caption: how many copies of how much, and what selecting its duplicates would free.</summary>
    View Caption(DuplicateGroup group, DuplicateKeep keep, bool first)
    {
        var saving = DuplicateRules.Saving(group, keep);
        var name = Ui.Label(this.l.CopiesFormat(group.Files.Count, ByteText.Bytes(group.Size)).ToUpperInvariant(), 10, bold: true, color: Ui.Secondary);
        var frees = Ui.Label(saving > 0 ? this.l.FreesFormat(ByteText.Bytes(saving)) : this.l.AlreadyShared, 10, color: saving > 0 ? Ui.Secondary : Ui.Tertiary);
        frees.HorizontalTextAlignment = TextAlignment.End;
        return new Grid
        {
            Margin = new Thickness(0, first ? 2 : 8, 0, 2),
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { name.At(column: 0), frees.At(column: 1) }
        };
    }

    /// <summary>
    /// A file: its mark (kept, or to go), a thumbnail if it's a picture, its name, folder and date, and its size. Tapping
    /// it selects or unselects it, unless it's the last one its group keeps.
    /// </summary>
    View Row(DuplicateGroup group, DuplicateFile file, bool thumbnail)
    {
        var tick = new Image { WidthRequest = 14, HeightRequest = 14, VerticalOptions = LayoutOptions.Center };

        var title = Ui.Label(Path.GetFileName(file.Path), 12, color: Ui.Text);
        title.MaxLines = 1;
        title.LineBreakMode = LineBreakMode.MiddleTruncation;
        List<string> about = [Home(Path.GetDirectoryName(file.Path) ?? ""), file.Modified.ToLocalTime().ToString("d")];
        if (file.Shared)
            about.Add(this.l.SharesSpace);
        var note = Ui.Label(String.Join(" · ", about), 10, color: Ui.Tertiary);
        note.MaxLines = 1;
        note.LineBreakMode = LineBreakMode.MiddleTruncation;
        var text = new VerticalStackLayout { Spacing = 0, VerticalOptions = LayoutOptions.Center, Children = { title, note } };

        var size = Ui.Label(ByteText.Bytes(file.Size), 11, color: Ui.Secondary);
        size.HorizontalTextAlignment = TextAlignment.End;
        size.VerticalOptions = LayoutOptions.Center;

        var grid = new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(18), new ColumnDefinition(thumbnail ? 26 : 0), new ColumnDefinition(GridLength.Star), new ColumnDefinition(72)],
            Children = { tick.At(column: 0), text.At(column: 2), size.At(column: 3) }
        };
        if (thumbnail)
        {
            var picture = new Image { Source = ImageSource.FromFile(file.Path), Aspect = Aspect.AspectFill, WidthRequest = 26, HeightRequest = 26, VerticalOptions = LayoutOptions.Center };
            grid.Children.Add(picture.At(column: 1));
        }
        var line = new Border { StrokeThickness = 0, BackgroundColor = Colors.Transparent, HeightRequest = RowHeight, Content = grid };
        this.rows.Add((file, tick, line));
        this.Restyle(file, tick, line);
        return this.duplicates.Scanning || this.duplicates.Trashing ? line : line.Pressable(() =>
        {
            if (this.duplicates.Toggle(group, file.Path))
                this.Restyle(file, tick, line);
            this.Summarise();
        }).Named("duplicates.file");
    }

    /// <summary>A row's mark for whether it's selected to go: a red bin, or a green tick for a copy kept.</summary>
    void Restyle(DuplicateFile file, Image tick, View line)
    {
        var going = this.duplicates.Selected.Contains(file.Path);
        tick.Source = Ui.SymbolSource(going ? "trash.fill" : "checkmark.circle.fill", 14, going ? Ui.Red : Ui.Green);
        SemanticProperties.SetDescription(line, $"{Path.GetFileName(file.Path)}, {ByteText.Bytes(file.Size)}, {(going ? this.l.ToGo : this.l.Kept)}");
    }

    void RestyleAll()
    {
        foreach (var (file, tick, line) in this.rows)
            this.Restyle(file, tick, line);
        this.Summarise();
    }

    /// <summary>What's selected and what it frees, or what could be; what the last move did; and the buttons.</summary>
    View Footer()
    {
        this.summary = Ui.Label("", 11, color: Ui.Secondary);
        this.summary.LineBreakMode = LineBreakMode.WordWrap;
        this.summary.MaxLines = 3;
        this.Summarise();

        var footer = new VerticalStackLayout { Spacing = 8, Children = { this.summary } };
        if (!this.duplicates.CanTrash && this.duplicates.Last is { Groups.Count: > 0 })
            footer.Children.Add(this.Note(this.l.NoTrash));
        if (!this.duplicates.DetectsClones && this.duplicates.Last is { Groups.Count: > 0 })
            footer.Children.Add(this.Note(this.l.ClonesNote));

        var buttons = new HorizontalStackLayout { Spacing = 8, VerticalOptions = LayoutOptions.Center };
        var idle = !this.duplicates.Scanning && !this.duplicates.Trashing;
        if (idle && this.duplicates.Last is { Groups.Count: > 0 })
        {
            buttons.Children.Add(Ui.Chip(this.l.SelectAll, () =>
            {
                this.duplicates.SelectAll();
                this.RestyleAll();
            }, symbol: "checkmark.circle", id: "Duplicates select all"));
            buttons.Children.Add(Ui.Chip(this.l.DeselectAll, () =>
            {
                this.duplicates.DeselectAll();
                this.RestyleAll();
            }, symbol: "circle", id: "Duplicates deselect all"));
            if (this.duplicates.CanTrash)
                buttons.Children.Add(Ui.Chip(this.l.MoveToTrash, this.duplicates.AskToTrash, selected: true, tint: Ui.Red, symbol: "trash", id: "Duplicates trash"));
        }
        var gear = Ui.SymbolButton("gearshape.fill", () => this.host.OpenSettings(), 13, Ui.Secondary, this.l.Settings, Ui.Raised, new Thickness(7, 5));
        footer.Children.Add(new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { buttons.At(column: 0), gear.At(column: 1) }
        });
        return footer;
    }

    /// <summary>The footer's line, written again in place as files are selected.</summary>
    void Summarise()
    {
        if (this.summary == null)
            return;
        var parts = new List<string>();
        if (this.duplicates.LastTrash is { } outcome)
        {
            parts.Add(this.l.MovedFormat(outcome.Moved.ToString("N0"), ByteText.Bytes(outcome.Freed)));
            if (outcome.Changed > 0)
                parts.Add(this.l.ChangedFormat(outcome.Changed.ToString("N0")));
            if (outcome.Left > 0)
                parts.Add(this.l.LeftFormat(outcome.Left.ToString("N0")));
        }
        if (this.duplicates.Last is { Groups.Count: > 0 } scan)
        {
            var selected = this.duplicates.Selected.Count;
            parts.Add(selected > 0
                ? this.l.SelectedFormat(selected.ToString("N0"), ByteText.Bytes(this.duplicates.SelectedFrees))
                : this.l.CouldFreeFormat(scan.Groups.Count.ToString("N0"), ByteText.Bytes(this.duplicates.CouldFree)));
        }
        this.summary.Text = String.Join(" ", parts);
        this.summary.IsVisible = parts.Count > 0;
    }

    /// <summary>Every group with something selected: what goes and what stays, the total, and Cancel or Move to Trash.</summary>
    View Confirmation()
    {
        var plan = this.duplicates.ToTrash();
        var list = new VerticalStackLayout { Spacing = 2 };
        var lines = 0;
        foreach (var (_, go, stay) in plan)
        {
            if (lines > 0)
                list.Children.Add(new BoxView { HeightRequest = 6, Color = Colors.Transparent });
            foreach (var file in go)
                list.Children.Add(this.ConfirmLine(file, this.l.Goes, Ui.Red));
            foreach (var file in stay)
                list.Children.Add(this.ConfirmLine(file, this.l.Stays, Ui.Green));
            lines += go.Count + stay.Count + 1;
        }
        var scroller = GrowingList.Attach(this, list, Math.Min(lines, RowsShown) * 20);

        var warning = Ui.Label(this.l.ConfirmNote, 11, color: Ui.Secondary);
        warning.LineBreakMode = LineBreakMode.WordWrap;
        warning.MaxLines = 4;

        var count = plan.Sum(p => p.Go.Count);
        var freed = ByteText.Bytes(this.duplicates.SelectedFrees);
        var buttons = new HorizontalStackLayout
        {
            Spacing = 8,
            HorizontalOptions = LayoutOptions.End,
            Children =
            {
                Ui.Chip(this.l.Cancel, this.duplicates.Cancel, id: "Duplicates cancel"),
                Ui.Chip(this.l.ConfirmFormat(count.ToString("N0")), () => _ = this.duplicates.ConfirmAsync(), selected: true, tint: Ui.Red, symbol: "trash.fill", id: "Duplicates confirm")
            }
        };
        var title = Ui.Label($"{this.l.ConfirmTitle} {this.l.SelectedFormat(count.ToString("N0"), freed)}", 13, bold: true, color: Ui.Text);
        title.LineBreakMode = LineBreakMode.WordWrap;
        return new VerticalStackLayout
        {
            Spacing = 8,
            Children = { title, Ui.Card(scroller, new Thickness(12, 6)), warning, buttons }
        };
    }

    Grid ConfirmLine(DuplicateFile file, string what, Color tint)
    {
        var mark = Ui.Label(what, 11, bold: true, color: tint);
        var name = Ui.Label($"{Path.GetFileName(file.Path)} · {Home(Path.GetDirectoryName(file.Path) ?? "")}", 11, color: Ui.Text);
        name.MaxLines = 1;
        name.LineBreakMode = LineBreakMode.MiddleTruncation;
        return new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(64), new ColumnDefinition(GridLength.Star)],
            Children = { mark.At(column: 0), name.At(column: 1) }
        };
    }

    Label Note(string text)
    {
        var label = Ui.Label(text, 11, color: Ui.Tertiary);
        label.LineBreakMode = LineBreakMode.WordWrap;
        label.Padding = new Thickness(0, 4);
        return label;
    }

    /// <summary>Keeps the progress line up to date while a scan runs, without building the tab again.</summary>
    public void Tick()
    {
        if (this.progress != null && (this.duplicates.Scanning || this.duplicates.Trashing))
            this.progress.Text = this.ProgressText();
    }

    static bool IsPicture(DuplicateFile file) => file.Size <= ThumbnailMostBytes && Pictures.Contains(Path.GetExtension(file.Path));

    /// <summary>A path with the home folder as <c>~</c>, as it's read.</summary>
    static string Home(string path)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return path.StartsWith(home, StringComparison.Ordinal) ? "~" + path[home.Length..] : path;
    }
}

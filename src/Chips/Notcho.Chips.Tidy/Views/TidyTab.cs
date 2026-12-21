using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// The Tidy tab: everything that can be cleaned, grouped (projects' build output, Xcode, developer caches, the system), a
/// row each with its size and a tick; and a Clean button for the ticked ones, which first shows them all, with the total,
/// to delete or cancel. While it scans or cleans, a spinner, which row it's on and Stop. Nothing is measured until Scan is
/// clicked.
/// </summary>
/// <remarks>Built again whole when a scan or clean starts, moves on or ends, or a row is ticked.</remarks>
sealed class TidyTab : VerticalStackLayout
{
    const double RowHeight = 32;
    /// <summary>Rows shown before the list scrolls.</summary>
    const int RowsShown = 9;

    /// <summary>
    /// Where the list was scrolled to: kept across rebuilds, since the tab is built again whole on every tick, and a tick
    /// far down the list shouldn't send it back to the top.
    /// </summary>
    static double scrolledTo;

    readonly TidyService tidy;
    readonly ChipTabHost host;
    readonly TidyTabLocalized l;

    public TidyTab(TidyService tidy, ChipTabHost host, TidyTabLocalized l)
    {
        this.tidy = tidy;
        this.host = host;
        this.l = l;
        this.Spacing = 8;

        if (tidy.Confirming)
        {
            this.Children.Add(this.Confirmation(tidy.ToClean()));
            return;
        }

        if (tidy.ShowingHistory)
        {
            this.BuildHistory(tidy.History);
            return;
        }

        this.Children.Add(this.Header());
        if (tidy.Last is { } scan)
            this.Children.Add(this.List(tidy.Rows(scan)));
        else
            this.Children.Add(this.Note(tidy.Scanning ? l.Scanning : l.NotScanned));
        this.Children.Add(this.Footer());
    }

    /// <summary>What's listed, and Scan (with how long ago the last was), or what's under way.</summary>
    View Header()
    {
        var busy = this.tidy.Scanning || this.tidy.Cleaning != null;
        var status = busy ? this.Working() : this.ScanButton();
        status.VerticalOptions = LayoutOptions.Center;
        return new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { Ui.Caption(this.l.Choose).At(column: 0), status.At(column: 1) }
        };
    }

    /// <summary>
    /// What's under way: a spinner, what it's doing (which row a clean is on), and Stop; once Stop is pressed, that it's
    /// stopping, as a file being deleted is finished first.
    /// </summary>
    View Working()
    {
        var text = this.tidy.Stopping
            ? this.l.Stopping
            : this.tidy.Cleaning is { } cleaning
                ? this.l.CleaningFormat(this.Name(cleaning), this.tidy.Step.At, this.tidy.Step.Of)
                : this.l.Scanning;
        var label = Ui.Label(text, 11, color: Ui.Tertiary);
        label.MaxLines = 1;
        label.LineBreakMode = LineBreakMode.TailTruncation;
        label.VerticalOptions = LayoutOptions.Center;
        var spinner = new ActivityIndicator { IsRunning = true, Color = Ui.Secondary, WidthRequest = 14, HeightRequest = 14, VerticalOptions = LayoutOptions.Center };
        var row = new HorizontalStackLayout { Spacing = 8, Children = { spinner, label } };
        if (!this.tidy.Stopping)
        {
            var stop = Ui.Chip(this.l.Stop, this.tidy.Stop, symbol: "stop.fill", id: "Tidy stop");
            stop.VerticalOptions = LayoutOptions.Center;
            row.Children.Add(stop);
        }
        return row;
    }

    /// <summary>Scan, or Scan again beside how long ago the last scan was: the only way anything is measured.</summary>
    View ScanButton()
    {
        if (this.tidy.Last is not { } last)
            return Ui.Chip(this.l.Scan, () => _ = this.tidy.ScanAsync(), selected: true, tint: Ui.Blue, symbol: "magnifyingglass", id: "Tidy scan");
        var age = Ui.Label(this.l.ScannedFormat(TabParts.Age(DateTimeOffset.UtcNow - last.At)), 11, color: Ui.Tertiary);
        age.VerticalOptions = LayoutOptions.Center;
        var again = Ui.Chip(this.l.ScanAgain, () => _ = this.tidy.ScanAsync(), symbol: "arrow.clockwise", id: "Tidy scan");
        return new HorizontalStackLayout { Spacing = 8, Children = { age, again } };
    }

    /// <summary>The rows under their groups, in a card that scrolls past <see cref="RowsShown"/> rows.</summary>
    View List(IReadOnlyList<TidyRow> rows)
    {
        var chosen = this.tidy.Chosen;
        // Clear of the scroll bar, which is drawn over the content at the right.
        var list = new VerticalStackLayout { Spacing = 0, Padding = new Thickness(0, 0, 16, 0) };
        var lines = 0;
        foreach (var group in rows.GroupBy(r => r.Group))
        {
            var caption = Ui.Label(this.GroupName(group.Key), 10, bold: true, color: Ui.Secondary);
            caption.Margin = new Thickness(0, lines == 0 ? 2 : 8, 0, 2);
            list.Children.Add(caption);
            foreach (var row in group)
                list.Children.Add(this.Row(row, chosen.Contains(row.Id)));
            lines += group.Count() + 1;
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

    /// <summary>A row: its tick, name and where it is, and its size; tapping anywhere on it ticks or unticks it.</summary>
    View Row(TidyRow row, bool chosen)
    {
        var busy = this.tidy.Scanning || this.tidy.Cleaning != null;
        var tick = Ui.Symbol(chosen ? "checkmark.circle.fill" : "circle", 14, chosen ? Ui.Blue : Ui.Tertiary);
        tick.VerticalOptions = LayoutOptions.Center;

        var title = Ui.Label(this.Name(row.Id), 12, color: Ui.Text);
        title.MaxLines = 1;
        title.LineBreakMode = LineBreakMode.TailTruncation;
        var note = Ui.Label(this.Detail(row), 10, color: Ui.Tertiary);
        note.MaxLines = 1;
        note.LineBreakMode = LineBreakMode.MiddleTruncation;
        var text = new VerticalStackLayout { Spacing = 0, VerticalOptions = LayoutOptions.Center, Children = { title, note } };

        var size = Ui.Label(row.Blocked && row.Bytes == 0 ? "—" : ByteText.Bytes(row.Bytes), 11, color: chosen ? Ui.Text : Ui.Secondary);
        size.HorizontalTextAlignment = TextAlignment.End;
        size.VerticalOptions = LayoutOptions.Center;

        var line = new Border
        {
            StrokeThickness = 0,
            BackgroundColor = Colors.Transparent,
            HeightRequest = RowHeight,
            AutomationId = $"Tidy {row.Id}",
            Content = new Grid
            {
                ColumnSpacing = 8,
                ColumnDefinitions = [new ColumnDefinition(18), new ColumnDefinition(GridLength.Star), new ColumnDefinition(80)],
                Children = { tick.At(column: 0), text.At(column: 1), size.At(column: 2) }
            }
        };
        SemanticProperties.SetDescription(line, $"{this.Name(row.Id)}, {size.Text}, {(chosen ? this.l.Ticked : this.l.NotTicked)}");
        return busy ? line : line.Pressable(() => this.tidy.Toggle(row.Id));
    }

    /// <summary>The row's second line: how many projects, or where it is, or why its size isn't known.</summary>
    string Detail(TidyRow row)
    {
        if (row.Group == TidyGroup.Projects)
        {
            if (this.tidy.Folders.Count == 0)
                return this.l.NoFolders;
            return row.Kept > 0 ? this.l.ProjectsKeptFormat(row.Projects, row.Kept) : this.l.ProjectsFormat(row.Projects);
        }
        if (row.Blocked && row.Id == TidyService.TrashId)
            return this.l.TrashByFinder;
        if (row.Id == TidyService.SimulatorsId)
            return this.l.SimulatorsFormat(row.Targets.Count);
        var where = row.Where is { } path ? Home(path) : "";
        return row.Id is "temp" or "app-caches" or "logs" ? this.l.UntouchedFormat(where) : where;
    }

    /// <summary>What a clean of the ticked rows comes to, and the way to Settings; what the last clean freed, once one has.</summary>
    View Footer()
    {
        var toClean = this.tidy.ToClean();
        var total = toClean.Sum(r => r.Bytes);
        var busy = this.tidy.Scanning || this.tidy.Cleaning != null;

        var text = busy
            ? this.l.Hint
            : this.tidy.Stopped == TidyWork.Scan
                ? this.l.ScanStopped
                : this.tidy.LastFreed is { } freed
                    ? this.tidy.Stopped == TidyWork.Clean
                        ? this.l.CleanStoppedFormat(this.Freed(freed))
                        : this.tidy.LastByItself is { } at
                            ? this.l.ByItselfFormat(TabParts.Age(DateTimeOffset.UtcNow - at), this.Freed(freed))
                            : this.Freed(freed)
                    : this.l.Hint;
        var hint = Ui.Label(text, 11, color: Ui.Secondary);
        hint.LineBreakMode = LineBreakMode.WordWrap;
        hint.MaxLines = 3;
        hint.VerticalOptions = LayoutOptions.Center;

        var grid = new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto)],
            Children = { hint.At(column: 0) }
        };
        if (!busy && toClean.Count > 0)
        {
            var clean = Ui.Chip(this.l.CleanFormat(ByteText.Bytes(total)), this.tidy.AskToClean, selected: true, tint: Ui.Blue, symbol: "trash", id: "Tidy clean");
            clean.VerticalOptions = LayoutOptions.Center;
            grid.Children.Add(clean.At(column: 1));
        }
        var gear = Ui.SymbolButton("gearshape.fill", () => this.host.OpenSettings(), 13, Ui.Secondary, this.l.Settings, Ui.Raised, new Thickness(7, 5));
        grid.Children.Add(gear.At(column: 3));
        var history = Ui.Chip(this.l.History, () => this.tidy.ShowHistory(true), symbol: "clock.arrow.circlepath", id: "Tidy history");
        history.VerticalOptions = LayoutOptions.Center;
        grid.Children.Add(history.At(column: 2));
        return grid;
    }

    /// <summary>The cleans that ran, newest first, what they freed between them, and the way back to the rows.</summary>
    void BuildHistory(IReadOnlyList<TidyRun> runs)
    {
        var done = Ui.Chip(this.l.Done, () => this.tidy.ShowHistory(false), id: "Tidy history done");
        var title = runs.Count == 0 ? this.l.History : this.l.HistoryTotalFormat(ByteText.Bytes(runs.Sum(r => r.Bytes)), runs.Count);
        this.Children.Add(new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { Ui.Caption(title).CenteredVertically().At(column: 0), done.At(column: 1) }
        });
        if (runs.Count == 0)
        {
            this.Children.Add(this.Note(this.l.NoHistory));
            return;
        }
        // Clear of the scroll bar, as the rows are.
        var list = new VerticalStackLayout { Spacing = 12, Padding = new Thickness(0, 6, 16, 6) };
        foreach (var run in runs)
            list.Children.Add(this.RunRow(run));
        var scroller = GrowingList.Attach(this, list, RowsShown * RowHeight);
        this.Children.Add(Ui.Card(scroller, new Thickness(12, 4, 4, 4)));
    }

    /// <summary>
    /// A clean: when, and whether by itself or stopped, with the files it deleted and their size; and under it a line for
    /// each thing it cleaned, with its own.
    /// </summary>
    Grid RunRow(TidyRun run)
    {
        List<string> about = [run.At.ToLocalTime().ToString("g"), run.ByItself ? this.l.Automatic : this.l.FromTheTab];
        if (run.Stopped)
            about.Add(this.l.RunStopped);
        var title = Ui.Label(String.Join(" · ", about), 12, color: Ui.Text);
        // Only the Trash, emptied by Finder: something went, but how much can't be known.
        var total = Ui.Label(run.Bytes == 0 && run.EmptiedTrash ? "—" : this.Amount(run.Files, run.Bytes), 12, bold: true, color: Ui.Text);
        total.HorizontalTextAlignment = TextAlignment.End;

        var parts = run.Rows
            .OrderByDescending(r => r.Bytes)
            .Select(r => (What: this.Name(r.Id), Amount: r.Bytes == 0 && r.Files == 0 ? "—" : this.Amount(r.Files, r.Bytes)))
            .ToList();
        if (parts.Count == 0)
            parts.Add((this.l.NothingFreed, ""));
        if (run.Failed > 0)
            parts.Add((this.l.FilesLeftFormat(run.Failed.ToString("N0")), ""));

        // Two labels of as many lines, rather than two for every line: a hundred cleans are listed at once.
        var what = Ui.Label(String.Join('\n', parts.Select(p => p.What)), 11, color: Ui.Secondary);
        var amounts = Ui.Label(String.Join('\n', parts.Select(p => p.Amount)), 11, color: Ui.Secondary);
        amounts.HorizontalTextAlignment = TextAlignment.End;
        what.MaxLines = amounts.MaxLines = parts.Count;

        var row = new Grid
        {
            ColumnSpacing = 8,
            RowSpacing = 2,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto)],
            Children = { title.At(), total.At(column: 1), what.At(row: 1), amounts.At(row: 1, column: 1) }
        };
        SemanticProperties.SetDescription(row, $"{title.Text}, {total.Text}, {String.Join(", ", parts.Select(p => $"{p.What} {p.Amount}".Trim()))}");
        return row;
    }

    /// <summary>How many files and how big they were; the size alone where they weren't counted.</summary>
    string Amount(int files, long bytes) => files switch
    {
        0 => ByteText.Bytes(bytes),
        1 => $"{this.l.OneFile} · {ByteText.Bytes(bytes)}",
        _ => $"{this.l.FilesFormat(files.ToString("N0"))} · {ByteText.Bytes(bytes)}"
    };

    string Freed(Freed freed)
    {
        var text = freed.Failed > 0
            ? this.l.FreedLeftFormat(this.Amount(freed.Files, freed.Bytes), freed.Failed)
            : this.l.FreedFormat(this.Amount(freed.Files, freed.Bytes));
        return this.tidy.LastEmptiedTrash ? $"{text} {this.l.TrashEmptied}" : text;
    }

    /// <summary>Every ticked row with its size, the total, and Cancel or Delete: shown before every clean.</summary>
    View Confirmation(IReadOnlyList<TidyRow> rows)
    {
        var list = new VerticalStackLayout { Spacing = 2 };
        foreach (var row in rows)
        {
            var name = Ui.Label(this.Name(row.Id), 12, color: Ui.Text);
            name.MaxLines = 1;
            name.LineBreakMode = LineBreakMode.TailTruncation;
            var size = Ui.Label(row.Blocked && row.Bytes == 0 ? "—" : ByteText.Bytes(row.Bytes), 11, color: Ui.Secondary);
            size.HorizontalTextAlignment = TextAlignment.End;
            list.Children.Add(new Grid
            {
                ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(80)],
                Children = { name.At(column: 0), size.At(column: 1) }
            });
        }
        var scroller = GrowingList.Attach(this, list, Math.Min(rows.Count, RowsShown) * 20);

        var warning = Ui.Label(this.l.ConfirmNote, 11, color: Ui.Secondary);
        warning.LineBreakMode = LineBreakMode.WordWrap;
        warning.MaxLines = 3;

        var total = ByteText.Bytes(rows.Sum(r => r.Bytes));
        var buttons = new HorizontalStackLayout
        {
            Spacing = 8,
            HorizontalOptions = LayoutOptions.End,
            Children =
            {
                Ui.Chip(this.l.Cancel, this.tidy.Cancel, id: "Tidy cancel"),
                Ui.Chip(this.l.DeleteFormat(total), this.tidy.Confirm, selected: true, tint: Ui.Red, symbol: "trash.fill", id: "Tidy delete")
            }
        };

        var title = Ui.Label(this.l.ConfirmTitle, 13, bold: true, color: Ui.Text);
        return new VerticalStackLayout
        {
            Spacing = 8,
            Children = { title, Ui.Card(scroller, new Thickness(12, 6)), warning, buttons }
        };
    }

    Label Note(string text)
    {
        var label = Ui.Label(text, 11, color: Ui.Tertiary);
        label.LineBreakMode = LineBreakMode.WordWrap;
        label.Padding = new Thickness(0, 4);
        return label;
    }

    string GroupName(TidyGroup group) => group switch
    {
        TidyGroup.Projects => this.l.GroupProjects,
        TidyGroup.Xcode => "XCODE",
        TidyGroup.Caches => this.l.GroupCaches,
        _ => this.l.GroupSystem
    };

    string Name(string id) => RowName(id, this.l);

    /// <summary>A row's name: the tool's own for a cache, what it is for the rest. Settings' automatic cleans use it too.</summary>
    internal static string RowName(string id, TidyTabLocalized l) => id switch
    {
        "projects-dotnet" => l.ProjectsDotnet,
        "projects-node" => l.ProjectsNode,
        "projects-rust" => l.ProjectsRust,
        "projects-gradle" => l.ProjectsGradle,
        "projects-xcode" => l.ProjectsXcode,
        "xcode-derived-data" => "DerivedData",
        "xcode-device-support" => l.DeviceSupport,
        "xcode-simulator-caches" => l.SimulatorCaches,
        "xcode-previews" => l.Previews,
        TidyService.SimulatorsId => l.UnavailableSimulators,
        "nuget-packages" => l.NuGetPackages,
        "nuget-downloads" => l.NuGetDownloads,
        "npm" => "npm",
        "yarn" => "Yarn",
        "pnpm" => "pnpm",
        "bun" => "Bun",
        "pip" => "pip",
        "gradle" => "Gradle",
        "maven" => "Maven",
        "cargo" => "Cargo",
        "go-modules" => l.GoModules,
        "go-build" => l.GoBuild,
        "homebrew" => "Homebrew",
        "cocoapods" => "CocoaPods",
        "temp" => l.Temp,
        TidyService.TrashId => OperatingSystem.IsWindows() ? l.RecycleBin : l.Trash,
        "crash-reports" => l.CrashReports,
        "logs" => l.Logs,
        "app-caches" => l.AppCaches,
        _ => id
    };

    /// <summary>A path with the home folder as <c>~</c>, as it's read.</summary>
    static string Home(string path)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return DevSpace.Holds(home, path) ? "~" + path[home.Length..] : path;
    }
}

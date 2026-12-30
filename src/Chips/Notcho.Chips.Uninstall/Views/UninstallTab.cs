using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// The Apps part of the Clean tab: the installed apps with their icons, sizes and when they were last opened, filtered,
/// searched (in the quick entry popup) and sorted; an app picked, with its leftovers ticked by how sure they are and
/// Uninstall or Reset its data; the confirmation listing everything with its size; and what a run did. The leftovers of
/// apps already gone are a screen of their own.
/// </summary>
/// <remarks>Built again whole on every change of <see cref="UninstallService"/>; the icons are kept between builds.</remarks>
sealed class UninstallTab : VerticalStackLayout
{
    const double RowHeight = 34;
    const double LeftoverHeight = 30;
    /// <summary>Rows shown before the list scrolls, until it's fitted to the panel.</summary>
    const int RowsShown = 8;

    /// <summary>Each app's icon, read once: the file manager's icon costs a moment, and the tab is built again often.</summary>
    static readonly Dictionary<string, byte[]?> icons = new(StringComparer.Ordinal);

    readonly UninstallService apps;
    readonly UninstallSearchEntry search;
    readonly UninstallTabLocalized l;

    public UninstallTab(UninstallService apps, UninstallSearchEntry search, UninstallTabLocalized l)
    {
        this.apps = apps;
        this.search = search;
        this.l = l;
        this.Spacing = 8;

        switch (apps.Screen)
        {
            case UninstallScreen.App when apps.Picked is { } app:
                this.BuildApp(app);
                break;
            case UninstallScreen.Confirm:
                this.BuildConfirm(apps.Plan());
                break;
            case UninstallScreen.Working:
                this.Children.Add(this.Working());
                break;
            case UninstallScreen.Result when apps.Result is { } result:
                this.BuildResult(result);
                break;
            case UninstallScreen.Orphans:
                this.BuildOrphans();
                break;
            default:
                this.BuildList();
                break;
        }
    }

    // The list

    void BuildList()
    {
        var shown = this.apps.Shown;
        var caption = this.apps.Apps == null ? this.l.Listing : this.l.AppsCountFormat(shown.Count);
        var header = new Grid
        {
            ColumnSpacing = 6,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto)],
            Children = { Ui.Caption(caption).CenteredVertically().At(column: 0) }
        };
        var searchText = this.apps.Search.Length > 0 ? this.apps.Search : this.l.Search;
        header.Children.Add(Ui.Chip(searchText, this.search.Show, selected: this.apps.Search.Length > 0, tint: Ui.Blue, symbol: "magnifyingglass", id: "Uninstall search").At(column: 1));
        if (this.apps.Search.Length > 0)
            header.Children.Add(Ui.SymbolButton("xmark", () => this.apps.SetSearch(""), 11, Ui.Secondary, this.l.ClearSearch, Ui.Raised, new Thickness(7, 6), id: "Uninstall clear search").At(column: 2));
        if (this.apps.OffersOrphans)
            header.Children.Add(Ui.Chip(this.l.Leftovers, this.apps.ShowOrphans, symbol: "trash", id: "Uninstall leftovers").At(column: 3));
        this.Children.Add(header);
        this.Children.Add(this.Filters());

        if (this.apps.Apps == null)
            return;
        if (shown.Count == 0)
        {
            this.Children.Add(Note(this.l.NoneMatch));
            return;
        }
        var list = new VerticalStackLayout { Spacing = 0, Padding = new Thickness(0, 0, 16, 0) };
        foreach (var app in shown)
            list.Children.Add(this.AppRow(app));
        var scroller = GrowingList.Attach(this, list, Math.Min(shown.Count, RowsShown) * RowHeight);
        this.Children.Add(Ui.Card(scroller, new Thickness(12, 4, 4, 4)));
    }

    /// <summary>The filters, then the sorts, each a row of chips; those the list can't tell (when an app was opened, Intel) left out.</summary>
    View Filters()
    {
        var filters = new HorizontalStackLayout { Spacing = 6 };
        filters.Children.Add(this.FilterChip(this.l.All, AppFilter.All));
        if (this.apps.KnowsLastOpened)
        {
            filters.Children.Add(Ui.Label(this.l.NotOpenedIn, 11, color: Ui.Tertiary).CenteredVertically());
            filters.Children.Add(this.FilterChip(this.l.ThreeMonths, AppFilter.Unused3));
            filters.Children.Add(this.FilterChip(this.l.SixMonths, AppFilter.Unused6));
            filters.Children.Add(this.FilterChip(this.l.AYear, AppFilter.Unused12));
        }
        if (this.apps.KnowsArchitecture)
            filters.Children.Add(this.FilterChip(this.l.IntelOnly, AppFilter.Intel));

        var sorts = new HorizontalStackLayout { Spacing = 6 };
        sorts.Children.Add(Ui.Symbol("arrow.up.arrow.down", 11, Ui.Tertiary).CenteredVertically());
        sorts.Children.Add(Ui.Label(this.l.SortBy, 11, color: Ui.Tertiary).CenteredVertically());
        sorts.Children.Add(this.SortChip(this.l.ByName, AppSort.Name));
        sorts.Children.Add(this.SortChip(this.l.BySize, AppSort.Size));
        if (this.apps.KnowsLastOpened)
            sorts.Children.Add(this.SortChip(this.l.ByOpened, AppSort.LastOpened));
        return new VerticalStackLayout { Spacing = 6, Children = { filters, sorts } };
    }

    View FilterChip(string text, AppFilter filter)
        => Ui.Chip(text, () => this.apps.SetFilter(filter), selected: this.apps.Filter == filter, tint: Ui.Blue, id: $"Uninstall filter {filter}").Named($"uninstall.filter.{filter}");

    View SortChip(string text, AppSort sort)
        => Ui.Chip(text, () => this.apps.SetSort(sort), selected: this.apps.Sort == sort, tint: Ui.Teal, id: $"Uninstall sort {sort}").Named($"uninstall.sort.{sort}");

    /// <summary>An app: its icon, its name, version and when it was opened (or installed), and its size; a tap picks it.</summary>
    View AppRow(InstalledApp app)
    {
        var title = Ui.Label(app.Name, 12, color: Ui.Text);
        title.MaxLines = 1;
        title.LineBreakMode = LineBreakMode.TailTruncation;
        var note = Ui.Label(this.About(app), 10, color: Ui.Tertiary);
        note.MaxLines = 1;
        note.LineBreakMode = LineBreakMode.TailTruncation;
        var text = new VerticalStackLayout { Spacing = 0, VerticalOptions = LayoutOptions.Center, Children = { title, note } };
        var size = Ui.Label(Size(app.Bytes), 11, color: Ui.Secondary);
        size.HorizontalTextAlignment = TextAlignment.End;
        size.VerticalOptions = LayoutOptions.Center;

        var line = new Border
        {
            StrokeThickness = 0,
            BackgroundColor = Colors.Transparent,
            HeightRequest = RowHeight,
            Content = new Grid
            {
                ColumnSpacing = 8,
                ColumnDefinitions = [new ColumnDefinition(22), new ColumnDefinition(GridLength.Star), new ColumnDefinition(80)],
                Children = { Icon(app).At(column: 0), text.At(column: 1), size.At(column: 2) }
            }
        }.Named("uninstall.app");
        SemanticProperties.SetDescription(line, $"{app.Name}, {note.Text}, {size.Text}");
        return line.Pressable(() => this.apps.Pick(app));
    }

    /// <summary>The row's second line: its version, when it was last opened or installed, and whether it's Intel only.</summary>
    string About(InstalledApp app)
    {
        var parts = new List<string>();
        if (app.Version is { Length: > 0 } version)
            parts.Add(version);
        if (app.LastOpened is { } opened)
            parts.Add(this.l.OpenedFormat(TabParts.Age(DateTimeOffset.Now - opened)));
        else if (app.Installed is { } installed)
            parts.Add(this.l.InstalledFormat(installed.ToLocalTime().ToString("d")));
        if (app.Publisher is { Length: > 0 } publisher)
            parts.Add(publisher);
        if (app.Architecture == AppArchitecture.Intel)
            parts.Add(this.l.Intel);
        return String.Join(" · ", parts);
    }

    // An app

    void BuildApp(InstalledApp app)
    {
        var back = Ui.Chip(this.l.Back, this.apps.Back, symbol: "chevron.left", id: "Uninstall back");
        var title = Ui.Label(app.Name, 14, bold: true, color: Ui.Text);
        title.MaxLines = 1;
        title.LineBreakMode = LineBreakMode.TailTruncation;
        var bytes = this.apps.Detail?.Bytes is > 0 ? this.apps.Detail.Bytes : app.Bytes;
        var about = Ui.Label(String.Join(" · ", new[] { this.About(app), Size(bytes) }.Where(s => s.Length > 0)), 10, color: Ui.Tertiary);
        about.MaxLines = 1;
        about.LineBreakMode = LineBreakMode.TailTruncation;
        this.Children.Add(new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(28), new ColumnDefinition(GridLength.Star)],
            Children =
            {
                back.CenteredVertically().At(column: 0),
                Icon(app, 26).At(column: 1),
                new VerticalStackLayout { Spacing = 0, VerticalOptions = LayoutOptions.Center, Children = { title, about } }.At(column: 2)
            }
        });

        if (this.apps.RunsUninstallers && !this.apps.UninstallerDone)
        {
            this.BuildRunUninstaller();
            return;
        }
        if (this.apps.RunsUninstallers && !this.apps.CanTrash)
        {
            this.Children.Add(Note(this.l.NoTrash));
            return;
        }
        if (this.apps.UninstallerDone)
            this.Children.Add(Note(this.l.UninstallerDone));
        if (this.apps.Leftovers is not { } leftovers)
        {
            this.Children.Add(Spinner(this.l.Finding));
            return;
        }
        if (leftovers.Count == 0)
            this.Children.Add(Note(this.l.NoLeftovers));
        else
            this.Children.Add(this.LeftoverList(leftovers));
        this.Children.Add(this.AppButtons(leftovers));
    }

    /// <summary>Windows: the program's own uninstaller, run where the person sees it; its leftovers come after.</summary>
    void BuildRunUninstaller()
    {
        if (this.apps.UninstallerNotStarted)
            this.Children.Add(Note(this.l.UninstallerNotStarted));
        if (this.apps.StillInstalled)
            this.Children.Add(Note(this.l.StillInstalled));
        this.Children.Add(Note(this.l.UninstallerHint));
        this.Children.Add(new HorizontalStackLayout
        {
            HorizontalOptions = LayoutOptions.End,
            Children = { Ui.Chip(this.l.RunUninstaller, this.apps.AskToUninstall, selected: true, tint: Ui.Red, symbol: "trash.fill", id: "Uninstall run uninstaller") }
        });
    }

    /// <summary>Reset its data (when there's any ticked) and Uninstall, or on Windows after its uninstaller, Move to Trash.</summary>
    View AppButtons(IReadOnlyList<Leftover> leftovers)
    {
        var tickedAny = leftovers.Any(x => this.apps.Ticked.Contains(x.Path));
        var buttons = new HorizontalStackLayout { Spacing = 8, HorizontalOptions = LayoutOptions.End };
        if (this.apps.UninstallerDone)
        {
            if (tickedAny)
                buttons.Children.Add(Ui.Chip(this.l.MoveToTrashFormat(this.TickedSize(leftovers, 0)), this.apps.AskToUninstall, selected: true, tint: Ui.Red, symbol: "trash.fill", id: "Uninstall trash leftovers"));
            return buttons;
        }
        if (tickedAny)
            buttons.Children.Add(Ui.Chip(this.l.Reset, this.apps.AskToReset, symbol: "arrow.counterclockwise", id: "Uninstall reset"));
        buttons.Children.Add(Ui.Chip(this.l.Uninstall, this.apps.AskToUninstall, selected: true, tint: Ui.Red, symbol: "trash.fill", id: "Uninstall uninstall"));
        return buttons;
    }

    /// <summary>The leftovers under their tiers, each with its tick, where it is and its size; a tap ticks or unticks it.</summary>
    View LeftoverList(IReadOnlyList<Leftover> leftovers)
    {
        var list = new VerticalStackLayout { Spacing = 0, Padding = new Thickness(0, 0, 16, 0) };
        var lines = 0;
        foreach (var tier in leftovers.GroupBy(x => x.Tier))
        {
            var caption = Ui.Label(this.TierName(tier.Key), 10, bold: true, color: Ui.Secondary);
            caption.Margin = new Thickness(0, lines == 0 ? 2 : 8, 0, 2);
            list.Children.Add(caption);
            foreach (var leftover in tier)
                list.Children.Add(this.LeftoverRow(leftover));
            lines += tier.Count() + 1;
        }
        var scroller = GrowingList.Attach(this, list, Math.Min(lines, RowsShown) * LeftoverHeight);
        return Ui.Card(scroller, new Thickness(12, 4, 4, 4));
    }

    View LeftoverRow(Leftover leftover)
    {
        var chosen = this.apps.Ticked.Contains(leftover.Path);
        var tick = Ui.Symbol(chosen ? "checkmark.circle.fill" : "circle", 14, chosen ? Ui.Blue : Ui.Tertiary);
        tick.VerticalOptions = LayoutOptions.Center;
        var name = Ui.Label(Path.GetFileName(leftover.Path), 12, color: Ui.Text);
        name.MaxLines = 1;
        name.LineBreakMode = LineBreakMode.MiddleTruncation;
        var where = Home(Path.GetDirectoryName(leftover.Path) ?? "");
        var note = Ui.Label(leftover.NeedsAdmin ? $"{where} · {this.l.NeedsAdmin}" : where, 10, color: Ui.Tertiary);
        note.MaxLines = 1;
        note.LineBreakMode = LineBreakMode.MiddleTruncation;
        var size = Ui.Label(Size(leftover.Bytes), 11, color: chosen ? Ui.Text : Ui.Secondary);
        size.HorizontalTextAlignment = TextAlignment.End;
        size.VerticalOptions = LayoutOptions.Center;
        var line = new Border
        {
            StrokeThickness = 0,
            BackgroundColor = Colors.Transparent,
            HeightRequest = LeftoverHeight,
            Content = new Grid
            {
                ColumnSpacing = 8,
                ColumnDefinitions = [new ColumnDefinition(18), new ColumnDefinition(GridLength.Star), new ColumnDefinition(70)],
                Children = { tick.At(column: 0), new VerticalStackLayout { Spacing = 0, VerticalOptions = LayoutOptions.Center, Children = { name, note } }.At(column: 1), size.At(column: 2) }
            }
        }.Named("uninstall.leftover");
        SemanticProperties.SetDescription(line, $"{name.Text}, {size.Text}, {(chosen ? this.l.Ticked : this.l.NotTicked)}");
        return line.Pressable(() => this.apps.Toggle(leftover.Path));
    }

    string TierName(LeftoverTier tier) => tier switch
    {
        LeftoverTier.Guaranteed => this.l.TierGuaranteed,
        LeftoverTier.VeryLikely => this.l.TierVeryLikely,
        _ => this.l.TierPossible
    };

    // The leftovers of apps already gone

    void BuildOrphans()
    {
        var back = Ui.Chip(this.l.Back, this.apps.Back, symbol: "chevron.left", id: "Uninstall back");
        this.Children.Add(new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            Children = { back.At(column: 0), Ui.Caption(this.l.OrphansTitle).CenteredVertically().At(column: 1) }
        });
        if (this.apps.Leftovers is not { } leftovers)
        {
            this.Children.Add(Spinner(this.l.OrphansFinding));
            return;
        }
        var why = this.apps.OrphansUnknown switch
        {
            OrphansUnknown.NoIndex => this.l.OrphansNoIndex,
            OrphansUnknown.IncompleteIndex => this.l.OrphansIncomplete,
            _ => leftovers.Count == 0 ? this.l.OrphansNone : null
        };
        if (why != null)
        {
            this.Children.Add(Note(why));
            return;
        }
        this.Children.Add(this.LeftoverList(leftovers));
        this.Children.Add(Note(this.l.OrphansHint));
        if (leftovers.Any(x => this.apps.Ticked.Contains(x.Path)))
        {
            this.Children.Add(new HorizontalStackLayout
            {
                HorizontalOptions = LayoutOptions.End,
                Children = { Ui.Chip(this.l.MoveToTrashFormat(this.TickedSize(leftovers, 0)), this.apps.AskToTrashOrphans, selected: true, tint: Ui.Red, symbol: "trash.fill", id: "Uninstall trash orphans") }
            });
        }
    }

    // The confirmation, the run and what it did

    /// <summary>Everything that's about to go, the app first, each with its size, the total, what to expect, and Cancel or Move to Trash.</summary>
    void BuildConfirm(UninstallPlan plan)
    {
        var name = this.apps.Picked?.Name ?? "";
        var title = this.apps.Mode switch
        {
            UninstallMode.Reset => this.l.ConfirmResetFormat(name),
            UninstallMode.Orphans => this.l.ConfirmOrphans,
            _ => plan.App != null ? this.l.ConfirmUninstallFormat(name) : this.l.ConfirmOrphans
        };
        this.Children.Add(Ui.Label(title, 13, bold: true, color: Ui.Text));

        var lines = new List<(string What, long Bytes)>();
        if (plan.App is { } app)
            lines.Add((app.Path ?? app.Name, app.Bytes));
        lines.AddRange(plan.Leftovers.Select(x => (Home(x.Path), x.Bytes)));
        var list = new VerticalStackLayout { Spacing = 2 };
        foreach (var (what, bytes) in lines)
        {
            var label = Ui.Label(what, 11, color: Ui.Text);
            label.MaxLines = 1;
            label.LineBreakMode = LineBreakMode.MiddleTruncation;
            var size = Ui.Label(Size(bytes), 11, color: Ui.Secondary);
            size.HorizontalTextAlignment = TextAlignment.End;
            list.Children.Add(new Grid
            {
                ColumnSpacing = 8,
                ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(70)],
                Children = { label.At(column: 0), size.At(column: 1) }
            });
        }
        var scroller = GrowingList.Attach(this, list, Math.Min(lines.Count, RowsShown) * 18);
        this.Children.Add(Ui.Card(scroller, new Thickness(12, 6)));

        var notes = new List<string> { plan.QuitFirst != null ? this.l.ConfirmNoteFormat(name) : this.l.TrashNote };
        if (plan.Leftovers.Any(x => x.NeedsAdmin))
            notes.Add(this.l.AdminNote);
        if (plan.HasSystemExtensions || plan.Leftovers.Any(UninstallRun.NeedsRestart))
            notes.Add(this.l.RestartNote);
        foreach (var text in notes)
            this.Children.Add(Note(text));

        var total = lines.Sum(x => Math.Max(0, x.Bytes));
        this.Children.Add(new HorizontalStackLayout
        {
            Spacing = 8,
            HorizontalOptions = LayoutOptions.End,
            Children =
            {
                Ui.Chip(this.l.Cancel, this.apps.Cancel, id: "Uninstall cancel"),
                Ui.Chip(this.l.MoveToTrashFormat(ByteText.Bytes(total)), () => _ = this.apps.ConfirmAsync(), selected: true, tint: Ui.Red, symbol: "trash.fill", id: "Uninstall confirm")
            }
        });
    }

    View Working()
    {
        var name = this.apps.Picked?.Name ?? "";
        var text = this.apps.Step switch
        {
            UninstallStep.Quitting => this.l.StepQuittingFormat(name),
            UninstallStep.App when this.apps.RunsUninstallers => this.l.StepUninstaller,
            UninstallStep.App => this.l.StepApp,
            UninstallStep.Leftovers => this.l.StepLeftovers,
            UninstallStep.Administrator => this.l.StepAdmin,
            _ => this.l.StepStarting
        };
        return Spinner(text);
    }

    void BuildResult(UninstallResult result)
    {
        var name = this.apps.Picked?.Name ?? "";
        var lines = new List<string>();
        switch (result.Stopped)
        {
            case UninstallStop.WontQuit:
                lines.Add(this.l.ResultWontQuitFormat(name));
                break;
            case UninstallStop.AppLeft:
                lines.Add(result.AdminDeclined ? this.l.ResultAdminDeclined : this.l.ResultAppLeftFormat(name));
                break;
            case UninstallStop.AppRefused:
                lines.Add(this.l.ResultAppRefusedFormat(name));
                break;
            default:
                lines.Add(this.l.ResultMovedFormat(this.Items(result.Moved), ByteText.Bytes(result.Bytes)));
                if (result.Left.Count > 0)
                    lines.Add(this.l.ResultLeftFormat(this.Items(result.Left.Count)));
                if (result.AdminDeclined)
                    lines.Add(this.l.ResultAdminDeclined);
                if (result.RestartMayBeNeeded)
                    lines.Add(this.l.RestartNote);
                break;
        }
        if (result.Refused.Count > 0 && result.Stopped != UninstallStop.AppRefused)
            lines.Add(this.l.ResultRefusedFormat(this.Items(result.Refused.Count)));
        var tint = result.Stopped == UninstallStop.None && result.Left.Count == 0 ? Ui.Green : Ui.Orange;
        this.Children.Add(new HorizontalStackLayout
        {
            Spacing = 8,
            Children =
            {
                Ui.Symbol(tint == Ui.Green ? "checkmark.circle.fill" : "exclamationmark.triangle.fill", 16, tint).CenteredVertically(),
                Ui.Label(lines[0], 13, bold: true, color: Ui.Text).CenteredVertically()
            }
        });
        foreach (var line in lines.Skip(1))
            this.Children.Add(Note(line));
        this.Children.Add(new HorizontalStackLayout
        {
            HorizontalOptions = LayoutOptions.End,
            Children = { Ui.Chip(this.l.Done, this.apps.Finish, selected: true, tint: Ui.Blue, id: "Uninstall done") }
        });
    }

    // Parts

    string TickedSize(IReadOnlyList<Leftover> leftovers, long more)
        => ByteText.Bytes(more + leftovers.Where(x => this.apps.Ticked.Contains(x.Path)).Sum(x => Math.Max(0, x.Bytes)));

    string Items(int count) => count == 1 ? this.l.OneItem : this.l.ItemsFormat(count.ToString("N0"));

    static string Size(long bytes) => bytes < 0 ? "—" : ByteText.Bytes(bytes);

    /// <summary>The app's icon from the file manager, read once; a plain symbol where there's none (a Windows program).</summary>
    static View Icon(InstalledApp app, double size = 20)
    {
        var png = app.Path is { } path && !app.Path.Contains('\\') ? IconOf(path) : null;
        if (png == null)
        {
            var symbol = Ui.Symbol("app", size * 0.8, Ui.Secondary);
            symbol.VerticalOptions = LayoutOptions.Center;
            return symbol;
        }
        return new Image
        {
            Source = ImageSource.FromStream(() => new MemoryStream(png)),
            WidthRequest = size,
            HeightRequest = size,
            Aspect = Aspect.AspectFit,
            VerticalOptions = LayoutOptions.Center
        };
    }

    static byte[]? IconOf(string path)
    {
        if (!icons.TryGetValue(path, out var png))
        {
            png = Ui.Platform.FileIcon(path, 64);
            icons[path] = png;
        }
        return png;
    }

    static View Spinner(string text)
    {
        var label = Ui.Label(text, 11, color: Ui.Tertiary);
        label.VerticalOptions = LayoutOptions.Center;
        return new HorizontalStackLayout
        {
            Spacing = 8,
            Padding = new Thickness(0, 4),
            Children = { new ActivityIndicator { IsRunning = true, Color = Ui.Secondary, WidthRequest = 14, HeightRequest = 14, VerticalOptions = LayoutOptions.Center }, label }
        };
    }

    static Label Note(string text)
    {
        var label = Ui.Label(text, 11, color: Ui.Secondary);
        label.LineBreakMode = LineBreakMode.WordWrap;
        label.Padding = new Thickness(0, 2);
        return label;
    }

    /// <summary>A path with the home folder as <c>~</c>, as it's read.</summary>
    static string Home(string path)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return home.Length > 0 && path.StartsWith(home, StringComparison.Ordinal) ? "~" + path[home.Length..] : path;
    }
}

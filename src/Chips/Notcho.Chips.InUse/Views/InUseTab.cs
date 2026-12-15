using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// The In Use tab. With nothing asked about: the disks that can be ejected, each with what has it open and Eject, and a
/// file or folder to choose. Asked about something: the programs that have it open, each with Quit and a force quit that
/// takes two clicks (the first turns the row red and asks), and Eject once a disk is let go of.
/// </summary>
/// <remarks>Built again whole whenever <see cref="InUseService.Changed"/> is raised.</remarks>
sealed class InUseTab : VerticalStackLayout
{
    const double RowHeight = 34;
    /// <summary>Rows shown before the list scrolls.</summary>
    const int RowsShown = 6;

    readonly InUseService inUse;
    readonly IFileDialogs? dialogs;
    readonly InUseTabLocalized l;

    public InUseTab(InUseService inUse, IEnumerable<IFileDialogs> dialogs, InUseTabLocalized l)
    {
        this.inUse = inUse;
        this.dialogs = dialogs.FirstOrDefault();
        this.l = l;
        this.Spacing = 8;

        if (inUse.Target is { } target)
            this.ShowTarget(target);
        else
            this.ShowDisks();
    }

    // ---------------------------------------------------------------------------------------------
    // The disks
    // ---------------------------------------------------------------------------------------------

    void ShowDisks()
    {
        var header = new Grid
        {
            ColumnSpacing = 6,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto)],
            Children = { Ui.Caption(this.l.Disks).At(column: 0) }
        };
        if (this.dialogs is { } pick)
        {
            header.Children.Add(Ui.Chip(this.l.ChooseFile, () => _ = this.ChooseAsync(pick.PickAnyAsync(this.l.ChooseTitle)), symbol: "doc.fill", id: "InUse choose file").At(column: 1));
            header.Children.Add(Ui.Chip(this.l.ChooseFolder, () => _ = this.ChooseAsync(pick.PickFolderAsync(this.l.ChooseTitle)), symbol: "folder.fill", id: "InUse choose folder").At(column: 2));
        }
        this.Children.Add(header);

        var disks = this.inUse.Disks;
        if (disks.Count == 0)
            this.Children.Add(Ui.Card(this.Note(this.l.NoDisks), new Thickness(12, 6)));
        else
            this.Children.Add(List(disks.Select(this.DiskRow).ToList()));

        this.AddOutcome();
        this.Children.Add(this.Note(this.l.Hint));
    }

    async Task ChooseAsync(Task<string?> choosing)
    {
        if (await choosing is { Length: > 0 } path)
            this.inUse.Look([path]);
    }

    View DiskRow(VolumeReading disk)
    {
        var icon = Ui.Symbol("externaldrive.fill", 14, Ui.Secondary);
        icon.VerticalOptions = LayoutOptions.Center;

        var buttons = new HorizontalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center };
        buttons.Children.Add(Ui.Chip(this.l.WhoHasIt, () => this.inUse.Look(disk), id: $"InUse look {disk.Name}"));
        if (!this.inUse.Ejecting)
            buttons.Children.Add(Ui.Chip(this.l.Eject, () => _ = this.inUse.EjectAsync(disk), tint: Ui.Blue, id: $"InUse eject {disk.Name}"));

        return this.Line(icon, disk.Name, disk.Mount, buttons);
    }

    // ---------------------------------------------------------------------------------------------
    // What has it open
    // ---------------------------------------------------------------------------------------------

    void ShowTarget(InUseTarget target)
    {
        var back = Ui.SymbolButton("chevron.left", this.inUse.Back, 12, Ui.Secondary, this.l.Back, Ui.Raised, new Thickness(7, 5));
        back.VerticalOptions = LayoutOptions.Center;

        var title = Ui.Label(this.Title(target), 13, bold: true, color: Ui.Text);
        title.MaxLines = 1;
        title.LineBreakMode = LineBreakMode.MiddleTruncation;
        var where = Ui.Label(target.Paths.Count == 1 ? target.Paths[0] : "", 10, color: Ui.Tertiary);
        where.MaxLines = 1;
        where.LineBreakMode = LineBreakMode.MiddleTruncation;
        var heading = new VerticalStackLayout { Spacing = 0, VerticalOptions = LayoutOptions.Center, Children = { title, where } };

        View status = this.inUse.Looking
            ? Ui.Label(this.l.Looking, 11, color: Ui.Tertiary)
            : Ui.Chip(this.l.LookAgain, this.inUse.LookAgain, symbol: "arrow.clockwise", id: "InUse look again");
        status.VerticalOptions = LayoutOptions.Center;

        this.Children.Add(new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { back.At(column: 0), heading.At(column: 1), status.At(column: 2) }
        });

        if (this.inUse.Holders is { Count: > 0 } holders)
            this.Children.Add(List(holders.Select(h => this.HolderRow(h, target)).ToList()));
        else if (this.inUse.Holders != null)
            this.Children.Add(Ui.Card(this.Note(this.inUse.OwnProcessesOnly ? this.l.NothingOfYoursHasIt : this.l.NothingHasIt), new Thickness(12, 6)));

        this.AddOutcome();
        this.AddFooter(target);
    }

    string Title(InUseTarget target)
    {
        if (target.Volume is { } disk)
            return disk.Name;
        if (target.Paths.Count == 1)
            return Path.GetFileName(target.Paths[0].TrimEnd('/', '\\')) is { Length: > 0 } name ? name : target.Paths[0];
        return this.l.ItemsFormat(target.Paths.Count);
    }

    View HolderRow(FileHolder holder, InUseTarget target)
    {
        var self = holder.Pid == Environment.ProcessId;
        var armed = holder.Pid == this.inUse.ArmedPid;
        var icon = Ui.Symbol(holder.WorkingFolder ? "folder.fill" : "doc.fill", 13, armed ? Ui.Red : Ui.Secondary);
        icon.VerticalOptions = LayoutOptions.Center;

        var buttons = new HorizontalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center };
        if (!self)
        {
            buttons.Children.Add(Ui.Chip(this.l.Quit, () => this.inUse.Quit(holder), id: $"InUse quit {holder.Pid}"));
            var force = Ui.SymbolButton("xmark", () => this.inUse.ForceQuit(holder), 9, armed ? Ui.Red : Ui.Tertiary, this.l.ForceQuit, padding: new Thickness(6), id: $"InUse force quit {holder.Pid}");
            force.VerticalOptions = LayoutOptions.Center;
            buttons.Children.Add(force);
        }

        var name = armed ? this.l.ForceQuitConfirmFormat(holder.Name) : holder.Name;
        return this.Line(icon, name, this.Detail(holder, target), buttons, armed ? Ui.Red : null);
    }

    /// <summary>
    /// What of it the program has open: its working folder, or the first thing it has open (where it is within what was
    /// asked about), and how many more.
    /// </summary>
    string Detail(FileHolder holder, InUseTarget target)
    {
        if (holder.WorkingFolder)
            return this.l.WorkingIn;
        if (holder.Paths.Count == 0)
            return "";

        var first = Within(holder.Paths[0], target);
        return holder.Paths.Count == 1 ? first : this.l.AndMoreFormat(first, holder.Paths.Count - 1);
    }

    /// <summary>A path written from what was asked about ("Photos/IMG_0001.jpg"), or its own name when it's that itself.</summary>
    static string Within(string path, InUseTarget target)
    {
        var root = target.Paths.FirstOrDefault(p => path.StartsWith(p, StringComparison.OrdinalIgnoreCase) && path.Length > p.Length);
        return root == null ? Path.GetFileName(path) : path[root.Length..].TrimStart('/', '\\');
    }

    void AddFooter(InUseTarget target)
    {
        var notes = new List<string>();
        if (this.inUse.OwnProcessesOnly)
            notes.Add(this.l.OwnOnly);
        if (this.inUse.FolderFileLimit is { } limit && target.Paths.Any(Directory.Exists))
            notes.Add(this.l.FolderLimitFormat(limit));

        var note = this.Note(String.Join(" ", notes));
        note.VerticalOptions = LayoutOptions.Center;
        var grid = new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { note.At(column: 0) }
        };

        // Eject is offered once it can work: nothing (that can be seen) has the disk open.
        if (target.Volume is { } disk && this.inUse.CanEject(disk) && this.inUse.Holders is { Count: 0 } && !this.inUse.Looking)
        {
            View eject = this.inUse.Ejecting
                ? Ui.Label(this.l.Ejecting, 11, color: Ui.Tertiary)
                : Ui.Chip(this.l.Eject, () => _ = this.inUse.EjectAsync(disk), selected: true, tint: Ui.Blue, id: "InUse eject");
            eject.VerticalOptions = LayoutOptions.Center;
            grid.Children.Add(eject.At(column: 1));
        }
        this.Children.Add(grid);
    }

    // ---------------------------------------------------------------------------------------------
    // Both
    // ---------------------------------------------------------------------------------------------

    /// <summary>How the last eject or quit went, when there's something to say.</summary>
    void AddOutcome()
    {
        var text = this.inUse.Outcome switch
        {
            InUseOutcome.Ejected => this.l.EjectedFormat(this.inUse.OutcomeName),
            InUseOutcome.EjectFailed => this.l.EjectFailedFormat(this.inUse.OutcomeName),
            InUseOutcome.QuitFailed => this.l.QuitFailedFormat(this.inUse.OutcomeName),
            InUseOutcome.LookFailed => this.l.LookFailed,
            _ => null
        };
        if (text == null)
            return;

        var label = Ui.Label(text, 11, color: this.inUse.Outcome == InUseOutcome.Ejected ? Ui.Secondary : Ui.Orange);
        label.LineBreakMode = LineBreakMode.WordWrap;
        label.MaxLines = 3;
        this.Children.Add(label);
    }

    /// <summary>The rows in a card that scrolls past <see cref="RowsShown"/>.</summary>
    static View List(IReadOnlyList<View> rows)
    {
        // Clear of the scroll bar, which is drawn over the content at the right.
        var list = new VerticalStackLayout { Spacing = 0, Padding = new Thickness(0, 0, 16, 0) };
        foreach (var row in rows)
            list.Children.Add(row);
        var scroller = new ScrollView
        {
            Content = list,
            HeightRequest = Math.Min(rows.Count, RowsShown) * RowHeight,
            VerticalScrollBarVisibility = ScrollBarVisibility.Default
        };
        return Ui.Card(scroller, new Thickness(12, 4, 4, 4));
    }

    /// <summary>A row: its icon, a name over a second line, and its buttons at the end.</summary>
    View Line(View icon, string name, string detail, View buttons, Color? nameColor = null)
    {
        var title = Ui.Label(name, 12, color: nameColor ?? Ui.Text);
        title.MaxLines = 1;
        title.LineBreakMode = LineBreakMode.TailTruncation;
        var note = Ui.Label(detail, 10, color: Ui.Tertiary);
        note.MaxLines = 1;
        note.LineBreakMode = LineBreakMode.MiddleTruncation;
        var text = new VerticalStackLayout { Spacing = 0, VerticalOptions = LayoutOptions.Center, Children = { title, note } };

        return new Grid
        {
            HeightRequest = RowHeight,
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(18), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { icon.At(column: 0), text.At(column: 1), buttons.At(column: 2) }
        };
    }

    Label Note(string text)
    {
        var label = Ui.Label(text, 11, color: Ui.Tertiary);
        label.LineBreakMode = LineBreakMode.WordWrap;
        label.Padding = new Thickness(0, 4);
        return label;
    }
}

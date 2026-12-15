using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// The Hosts tab: the hosts file's entries, a row each with its names, address and comment, ticked when it's on; a tap
/// turns one on or off. The system's own are shown locked, and a row with a problem says what it is, in red (or orange
/// for a warning). Below, where the file stands, and Revert and Save once something has changed. Adding, editing and
/// removing are in Settings, which has the room to type and to show each field's problem.
/// </summary>
/// <remarks>Built again whole when the file is read again, an entry changes, or a save starts or ends.</remarks>
sealed class HostsTab : VerticalStackLayout
{
    const double RowHeight = 32;
    /// <summary>Rows shown before the list scrolls.</summary>
    const int RowsShown = 7;

    readonly HostsService hosts;
    readonly HostsText text;
    readonly ChipTabHost host;
    readonly HostsTabLocalized l;

    public HostsTab(HostsService hosts, HostsText text, ChipTabHost host, HostsTabLocalized l)
    {
        this.hosts = hosts;
        this.text = text;
        this.host = host;
        this.l = l;
        this.Spacing = 8;

        this.Children.Add(this.Header());
        var entries = hosts.Document.Entries.ToList();
        if (entries.Count == 0)
            this.Children.Add(this.Note(hosts.IsLoaded ? l.NoEntries : l.Reading));
        else
            this.Children.Add(this.List(entries));
        this.Children.Add(this.Footer());
    }

    /// <summary>The file's path, and Reload when another app changed it under edits made here.</summary>
    View Header()
    {
        var path = Ui.Label(this.hosts.HostsPath, 11, color: Ui.Tertiary);
        path.VerticalOptions = LayoutOptions.Center;
        path.LineBreakMode = LineBreakMode.MiddleTruncation;
        var grid = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            ColumnSpacing = 8,
            Children = { Ui.Caption(this.l.Entries).At(column: 0), path.At(column: 1) }
        };
        if (this.hosts.ChangedOnDisk)
        {
            var reload = Ui.Chip(this.l.Reload, this.hosts.Reload, tint: Ui.Orange, symbol: "arrow.clockwise", id: "Hosts reload");
            reload.VerticalOptions = LayoutOptions.Center;
            grid.Children.Add(reload.At(column: 2));
        }
        return grid;
    }

    View List(IReadOnlyList<HostsLine> entries)
    {
        var list = new VerticalStackLayout { Spacing = 0 };
        foreach (var line in entries)
            list.Children.Add(this.Row(line));
        var scroller = new ScrollView
        {
            Content = list,
            HeightRequest = Math.Min(entries.Count, RowsShown) * RowHeight,
            VerticalScrollBarVisibility = ScrollBarVisibility.Default
        };
        return Ui.Card(scroller, new Thickness(12, 4, 8, 4));
    }

    /// <summary>
    /// A row: its tick (a lock for the system's), its names, and its address and comment or its first problem; tapping
    /// it turns it on or off, unless it's the system's, or it's wrong (commented out, it would be lost as a comment).
    /// </summary>
    View Row(HostsLine line)
    {
        var entry = line.Entry!;
        var problems = this.hosts.ProblemsOn(line.Id);
        var error = problems.FirstOrDefault(p => !p.IsWarning);
        var shown = error ?? problems.FirstOrDefault();
        var canToggle = this.hosts.CanWrite && !entry.IsSystem && error == null && !this.hosts.Saving;

        var symbol = entry.IsSystem ? "lock.fill" : error != null ? "exclamationmark.triangle.fill" : entry.Enabled ? "checkmark.circle.fill" : "circle";
        var tint = error != null ? Ui.Red : entry.IsSystem ? Ui.Tertiary : entry.Enabled ? Ui.Blue : Ui.Tertiary;
        var tick = Ui.Symbol(symbol, 14, tint);
        tick.VerticalOptions = LayoutOptions.Center;

        var title = Ui.Label(entry.NamesText.Length > 0 ? entry.NamesText : "—", 12, color: entry.Enabled ? Ui.Text : Ui.Secondary);
        title.MaxLines = 1;
        title.LineBreakMode = LineBreakMode.TailTruncation;
        var detail = shown != null
            ? Ui.Label(this.text.Problem(shown), 10, color: shown.IsWarning ? Ui.Orange : Ui.Red)
            : Ui.Label(entry.Comment is { } comment ? $"{entry.Address} · {comment}" : entry.Address, 10, color: Ui.Tertiary);
        detail.MaxLines = 1;
        detail.LineBreakMode = LineBreakMode.TailTruncation;
        var words = new VerticalStackLayout { Spacing = 0, VerticalOptions = LayoutOptions.Center, Children = { title, detail } };

        var mark = Ui.Label(line.Edited ? "•" : "", 12, color: Ui.Blue);
        mark.VerticalOptions = LayoutOptions.Center;

        var row = new Border
        {
            StrokeThickness = 0,
            BackgroundColor = Colors.Transparent,
            HeightRequest = RowHeight,
            AutomationId = $"Hosts {line.Id}",
            Content = new Grid
            {
                ColumnSpacing = 8,
                ColumnDefinitions = [new ColumnDefinition(18), new ColumnDefinition(GridLength.Star), new ColumnDefinition(10)],
                Children = { tick.At(column: 0), words.At(column: 1), mark.At(column: 2) }
            }
        };
        var state = entry.IsSystem ? this.l.System : entry.Enabled ? this.l.On : this.l.Off;
        SemanticProperties.SetDescription(row, $"{entry.NamesText}, {entry.Address}, {state}");
        return canToggle ? row.Pressable(() => this.hosts.Toggle(line.Id)) : row;
    }

    /// <summary>Where the file stands (or the hint), Revert and Save once there's something to save, and Settings.</summary>
    View Footer()
    {
        var status = this.text.Status(this.hosts);
        var hint = Ui.Label(status?.Text ?? (this.hosts.CanWrite ? this.l.Hint : this.l.ReadOnlyHint), 11, color: status?.Color ?? Ui.Secondary);
        hint.LineBreakMode = LineBreakMode.WordWrap;
        hint.MaxLines = 3;
        hint.VerticalOptions = LayoutOptions.Center;

        var grid = new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto)],
            Children = { hint.At(column: 0) }
        };
        if (this.hosts.IsDirty && !this.hosts.Saving)
        {
            var revert = Ui.Chip(this.l.Revert, this.hosts.Revert, symbol: "arrow.uturn.backward", id: "Hosts revert");
            revert.VerticalOptions = LayoutOptions.Center;
            grid.Children.Add(revert.At(column: 1));
        }
        if (this.hosts.CanSave)
        {
            var save = Ui.Chip(this.l.Save, () => _ = this.hosts.SaveAsync(), selected: true, tint: Ui.Blue, symbol: "lock.open.fill", id: "Hosts save");
            save.VerticalOptions = LayoutOptions.Center;
            grid.Children.Add(save.At(column: 2));
        }
        var gear = Ui.SymbolButton("gearshape.fill", () => this.host.OpenSettings(), 13, Ui.Secondary, this.l.Settings, Ui.Raised, new Thickness(7, 5));
        grid.Children.Add(gear.At(column: 3));
        return grid;
    }

    Label Note(string words)
    {
        var label = Ui.Label(words, 11, color: Ui.Tertiary);
        label.LineBreakMode = LineBreakMode.WordWrap;
        label.Padding = new Thickness(0, 4);
        return label;
    }
}

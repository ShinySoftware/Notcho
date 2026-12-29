using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// The Ports tab: what's listening on this computer, a row per process and port, the user's own servers first and the
/// rest (the system's, helpers' and Notcho's own) folded under. A row has its port, its process, and the project it was
/// started in (the folder's name, its full path on hover), with buttons to open it in the browser, show the project in the
/// file manager, and stop it, and, when Uptime runs, to watch it (<see cref="IPortWatches"/>). Stop takes two clicks: the
/// first names the process and asks, the second stops it.
/// </summary>
/// <remarks>Built again whole when the list changes, a stop is asked for or answered, or the fold opens.</remarks>
sealed class PortsTab : VerticalStackLayout, ILiveView
{
    const double RowHeight = 38;
    /// <summary>Rows shown before the list scrolls, at the tab's own size.</summary>
    const int RowsShown = 6;
    /// <summary>The list is read again every this many seconds while the tab shows.</summary>
    const int RefreshEvery = 3;

    readonly PortsService ports;
    readonly PortsTabLocalized l;
    int ticks;

    public PortsTab(PortsService ports, PortsTabLocalized l)
    {
        this.ports = ports;
        this.l = l;
        this.Spacing = 8;

        var rows = ports.Rows;
        var servers = rows?.Where(r => r.IsDevServer).ToList() ?? [];
        var others = rows?.Where(r => !r.IsDevServer).ToList() ?? [];
        this.Children.Add(this.Header(servers.Count, rows?.Count ?? 0));
        if (rows is null)
            this.Children.Add(Note(l.Reading));
        else if (rows.Count == 0)
            this.Children.Add(Note(l.NothingListening));
        else
            this.Children.Add(this.List(servers, others));
        if (this.Outcome() is { } outcome)
            this.Children.Add(outcome);
    }

    public void Tick()
    {
        this.ticks++;
        if (this.ticks % RefreshEvery == 0)
            _ = this.ports.RefreshAsync();
    }

    View Header(int servers, int all)
    {
        var count = Ui.Label(all == 0 ? "" : this.l.CountFormat(servers, all), 10, color: Ui.Tertiary);
        count.HorizontalOptions = LayoutOptions.End;
        count.VerticalOptions = LayoutOptions.Center;
        return new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { Ui.Caption(this.l.ListeningHere).At(column: 0), count.At(column: 1) }
        };
    }

    /// <summary>The user's servers, then the fold and, when it's open, everything else.</summary>
    View List(IReadOnlyList<PortRow> servers, IReadOnlyList<PortRow> others)
    {
        var list = new VerticalStackLayout { Spacing = 0 };
        if (servers.Count == 0)
            list.Children.Add(Note(this.l.NoServers));
        foreach (var row in servers)
            list.Children.Add(this.Row(row));
        var shown = servers.Count;
        if (others.Count > 0)
        {
            list.Children.Add(this.Fold(others.Count));
            shown++;
        }
        if (this.ports.ShowOthers)
        {
            foreach (var row in others)
                list.Children.Add(this.Row(row));
            shown += others.Count;
        }
        var height = Math.Max(1, Math.Min(shown, RowsShown)) * RowHeight;
        return Ui.Card(GrowingList.Attach(this, list, height), new Thickness(12, 4, 6, 4));
    }

    /// <summary>The fold over the ports people don't usually come for: how many, opened and closed with a click.</summary>
    View Fold(int count)
    {
        var open = this.ports.ShowOthers;
        var chevron = Ui.Symbol(open ? "chevron.down" : "chevron.right", 10, Ui.Secondary);
        chevron.VerticalOptions = LayoutOptions.Center;
        var label = Ui.Label(this.l.OthersFormat(count), 11, bold: true, color: Ui.Secondary);
        label.VerticalOptions = LayoutOptions.Center;
        var fold = new Border
        {
            StrokeThickness = 0,
            BackgroundColor = Colors.Transparent,
            HeightRequest = RowHeight,
            AutomationId = "Ports others",
            Content = new HorizontalStackLayout { Spacing = 6, Children = { chevron, label } }
        };
        SemanticProperties.SetDescription(fold, this.l.OthersFormat(count));
        return fold.Pressable(this.ports.ToggleOthers);
    }

    /// <summary>
    /// A port: its number, its process (or, while Stop waits for the second click, the question), its project and
    /// whether the network can reach it, and the buttons.
    /// </summary>
    View Row(PortRow row)
    {
        var armed = row.Pid != 0 && row.Pid == this.ports.ArmedPid;
        var stopping = row.Pid != 0 && row.Pid == this.ports.StoppingPid;
        var name = row.ProcessName ?? this.l.UnknownProcess;

        var port = Ui.Label(row.Port.ToString(), 13, bold: true, color: row.IsDevServer ? Ui.Teal : Ui.Secondary);
        port.VerticalOptions = LayoutOptions.Center;

        var title = Ui.Label(
            armed ? this.l.StopConfirmFormat(name, row.Port)
            : stopping ? this.l.StoppingFormat(name)
            : row.Pid > 0 ? this.l.ProcessFormat(name, row.Pid) : name,
            12,
            color: armed ? Ui.Red : Ui.Text);
        title.MaxLines = 1;
        title.LineBreakMode = LineBreakMode.TailTruncation;

        var where = row.Project is { } project ? FolderName(project) : this.l.NoProject;
        var reach = row.OnNetwork ? this.l.OnNetwork : this.l.ThisComputerOnly;
        var detail = Ui.Label($"{where} · {reach}", 10, color: Ui.Tertiary);
        detail.MaxLines = 1;
        detail.LineBreakMode = LineBreakMode.MiddleTruncation;
        var words = new VerticalStackLayout { Spacing = 0, VerticalOptions = LayoutOptions.Center, Children = { title, detail } };
        if ((row.Project ?? row.Folder) is { } path)
            ToolTipProperties.SetText(words, path);

        var grid = new Grid
        {
            ColumnSpacing = 6,
            HeightRequest = RowHeight,
            AutomationId = $"Ports {row.Port} {row.Pid}",
            ColumnDefinitions =
            [
                new ColumnDefinition(48),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(26),
                new ColumnDefinition(26),
                new ColumnDefinition(26)
            ],
            Children = { port.At(column: 0), words.At(column: 1) }
        };
        grid.Children.Add(Ui.SymbolButton("globe", () => this.ports.Open(row), 12, Ui.Secondary, this.l.OpenInBrowser, id: $"Ports open {row.Port}").At(column: 2));
        if (this.ports.CanReveal && (row.Project ?? row.Folder) is not null)
            grid.Children.Add(Ui.SymbolButton("folder", () => this.ports.Reveal(row), 12, Ui.Secondary, this.l.ShowFolder, id: $"Ports folder {row.Port}").At(column: 3));
        // Notcho's own process, and one the system wouldn't name, have no Stop.
        if (row.Pid > 0 && !row.IsNotcho && !stopping)
            grid.Children.Add(Ui.SymbolButton("stop.fill", () => this.ports.StopTapped(row), 11, armed ? Ui.Red : Ui.Tertiary, this.l.Stop, id: $"Ports stop {row.Port}").At(column: 4));

        // Watch has a column only where something can watch a port, so the row is as it was without.
        if (this.ports.CanWatch)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(26));
            grid.Children.Add(this.WatchButton(row).At(column: 5));
        }

        SemanticProperties.SetDescription(grid, $"{row.Port}, {name}, {where}, {reach}");
        return grid;
    }

    /// <summary>
    /// Watch, when something can watch a port (Uptime): pressed, the port is watched from then on and the notch goes red
    /// when it stops answering. A port watched already shows it, green, and pressing it does nothing more.
    /// </summary>
    View WatchButton(PortRow row)
    {
        var watched = this.ports.IsWatched(row);
        return Ui.SymbolButton("waveform.path.ecg", () => this.ports.Watch(row), 12, watched ? Ui.Green : Ui.Tertiary, watched ? this.l.Watched : this.l.Watch, id: $"Ports watch {row.Port}");
    }

    /// <summary>What the last stop came to: done, or the system wouldn't allow it.</summary>
    View? Outcome()
    {
        if (this.ports.LastStop is not { } last)
            return null;
        var refused = last.Result == PortStop.Refused;
        var label = Ui.Label(refused ? this.l.RefusedFormat(last.Name) : this.l.StoppedFormat(last.Name), 11, color: refused ? Ui.Red : Ui.Secondary);
        label.LineBreakMode = LineBreakMode.WordWrap;
        label.MaxLines = 2;
        return label;
    }

    static string FolderName(string path)
        => Path.GetFileName(Path.TrimEndingDirectorySeparator(path)) is { Length: > 0 } name ? name : path;

    static Label Note(string words)
    {
        var label = Ui.Label(words, 11, color: Ui.Tertiary);
        label.LineBreakMode = LineBreakMode.WordWrap;
        label.Padding = new Thickness(0, 4);
        return label;
    }
}

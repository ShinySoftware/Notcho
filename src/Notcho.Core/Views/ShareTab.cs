using Microsoft.Maui.Controls.Shapes;
using Shiny.Net.HttpServer.Ssh;
using Notcho.Services;
using Notcho.Share.Server;

namespace Notcho.Views;

/// <summary>
/// Sharing a folder. The controls on the left: on or off, which folder, read only or read and write, the
/// access code, and the two addresses (this network, and the public link) with a copy button each. On the
/// right, what's happening: files going either way with their progress, speed and time left, then every
/// request since sharing started. The activity redraws in place each tick; the controls are built again
/// when something about them changes.
/// </summary>
sealed class ShareTab : Grid, ILiveView
{
    const double TabHeight = 5 * 34 + 4 * 6;
    const double RowHeight = 26;
    const double ControlsWidth = 300;
    const int MaxTransfersShown = 2;

    static readonly string Monospace = OperatingSystem.IsWindows() ? "Consolas" : OperatingSystem.IsLinux() ? "Monospace" : "Menlo";

    readonly ShareService share;
    readonly ShareTabLocalized l;
    readonly VerticalStackLayout transfers = new() { Spacing = 6 };
    readonly VerticalStackLayout requests = new() { Spacing = 0 };
    readonly Label activityTitle;
    ShareRequest? newestShown;
    int requestCountShown = -1;
    /// <summary>The transfer rows showing, each with what brings its numbers up to date in place.</summary>
    readonly List<TransferLine> transferLines = [];

    /// <summary>A transfer's row, and what fills its progress, speed and state in again.</summary>
    sealed record TransferLine(ShareTransfer Transfer, View View, Action Show);

    public ShareTab(ShareService share, ShareTabLocalized l)
    {
        this.share = share;
        this.l = l;
        this.HeightRequest = TabHeight;
        this.ColumnSpacing = 14;
        this.ColumnDefinitions = [new ColumnDefinition(ControlsWidth), new ColumnDefinition(GridLength.Star)];

        this.Children.Add(this.Controls().At(column: 0));

        this.activityTitle = Ui.Label(l.Activity, 12, bold: true);
        var scroll = new ScrollView { Content = this.requests };
        var activity = new Grid
        {
            RowSpacing = 6,
            RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star)],
            Children = { this.activityTitle.At(row: 0), this.transfers.At(row: 1), scroll.At(row: 2) }
        };
        this.Children.Add(Ui.Card(activity, new Thickness(10, 8)).At(column: 1));

        this.Tick();
    }

    // ---------------------------------------------------------------------------------------------
    // The controls
    // ---------------------------------------------------------------------------------------------

    View Controls()
    {
        var rows = new VerticalStackLayout { Spacing = 7, VerticalOptions = LayoutOptions.Start };

        // On or off, and how it's going.
        var running = this.share.IsRunning;
        var toggle = Ui.Chip(running ? this.l.StopSharing : this.l.StartSharing, () => _ = running ? this.share.StopAsync() : this.share.StartAsync(),
            selected: true, tint: running ? Ui.Red : Ui.Green, symbol: running ? "stop.fill" : "play.fill");
        if (this.share.IsBusy)
        {
            toggle.Opacity = 0.5;
            toggle.InputTransparent = true;
        }
        var status = Ui.Label(this.StatusText(), 11, color: this.share.Error != null ? Ui.Orange : running ? Ui.Green : Ui.Secondary);
        status.HorizontalTextAlignment = TextAlignment.End;
        rows.Children.Add(Row(toggle, status));

        // The folder.
        var folderIcon = Ui.Symbol("folder.fill", 14, Ui.Blue);
        var folder = Ui.Label(this.share.FolderName, 12, bold: true, color: String.IsNullOrEmpty(this.share.Folder) ? Ui.Tertiary : Ui.Text);
        folder.LineBreakMode = LineBreakMode.MiddleTruncation;
        ToolTipProperties.SetText(folder, this.share.Folder);
        rows.Children.Add(Row(folderIcon, folder, Ui.Chip(this.l.Choose, () => _ = this.share.ChooseFolderAsync())));

        // Read only, or read and write.
        var readOnly = Ui.Chip(this.l.ReadOnly, () => this.share.SetAllowWrite(false), selected: !this.share.AllowWrite, tint: Ui.Teal, symbol: "arrow.down.circle.fill");
        var readWrite = Ui.Chip(this.l.ReadWrite, () => this.share.SetAllowWrite(true), selected: this.share.AllowWrite, tint: Ui.Orange, symbol: "arrow.up.circle.fill");
        SemanticProperties.SetDescription(readOnly, this.l.ReadOnlyHint);
        SemanticProperties.SetDescription(readWrite, this.l.ReadWriteHint);
        rows.Children.Add(new HorizontalStackLayout { Spacing = 6, HeightRequest = RowHeight, Children = { readOnly, readWrite } });

        // The access code.
        var codeChip = Ui.Chip(this.share.UseCode ? this.l.Code : this.l.NoCode, this.share.ToggleCode, selected: this.share.UseCode, tint: Ui.Yellow, symbol: "lock.fill");
        SemanticProperties.SetDescription(codeChip, this.share.UseCode ? this.l.CodeOnHint : this.l.CodeOffHint);
        var code = new Label
        {
            Text = this.share.UseCode ? this.share.Code : this.l.AnyoneWithAddress,
            FontFamily = this.share.UseCode ? Monospace : null,
            FontSize = this.share.UseCode ? 15 : 11,
            FontAttributes = this.share.UseCode ? FontAttributes.Bold : FontAttributes.None,
            TextColor = this.share.UseCode ? Ui.Text : Ui.Orange,
            VerticalTextAlignment = TextAlignment.Center,
            LineBreakMode = LineBreakMode.TailTruncation,
            MaxLines = 1
        };
        View? newCode = null;
        if (this.share.UseCode)
        {
            var button = Ui.SymbolButton("arrow.clockwise", this.share.NewCode, 11, Ui.Secondary, this.l.NewCode, Ui.Raised, new Thickness(7));
            button.StrokeShape = new RoundRectangle { CornerRadius = 7 };
            newCode = button;
        }
        rows.Children.Add(Row(codeChip, code, newCode));

        // This network's address.
        var local = this.share.LocalUrl;
        rows.Children.Add(Row(Pill(this.l.ThisNetwork, Ui.Blue), UrlLabel(local ?? this.l.StartToGetAddress), local != null ? this.CopyButton(local, false, this.l.CopyLocalInvite) : null));

        // The public link.
        var tunnel = this.share.TunnelState;
        var open = tunnel is QuickTunnelState.Connected or QuickTunnelState.Connecting or QuickTunnelState.Reconnecting;
        var linkChip = Ui.Chip(this.l.PublicLink, this.share.ToggleTunnel, selected: open, tint: Ui.Purple, symbol: "link");
        if (!running)
        {
            linkChip.Opacity = 0.4;
            linkChip.InputTransparent = true;
        }
        var publicUrl = this.share.PublicUrl;
        var linkText = UrlLabel(this.TunnelText(publicUrl), publicUrl == null && this.share.TunnelError != null ? Ui.Orange : null);
        rows.Children.Add(Row(linkChip, linkText, publicUrl != null && tunnel == QuickTunnelState.Connected ? this.CopyButton(publicUrl, true, this.l.CopyPublicInvite) : null));

        return rows;
    }

    /// <summary>One row of the controls: what it is, its value taking the room, and a button at the end.</summary>
    static Grid Row(View start, View middle, View? end = null)
    {
        start.HorizontalOptions = LayoutOptions.Start;
        start.VerticalOptions = LayoutOptions.Center;
        middle.VerticalOptions = LayoutOptions.Center;
        var row = new Grid
        {
            HeightRequest = RowHeight,
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { start.At(column: 0), middle.At(column: 1) }
        };
        if (end != null)
        {
            end.HorizontalOptions = LayoutOptions.End;
            end.VerticalOptions = LayoutOptions.Center;
            row.Children.Add(end.At(column: 2));
        }
        return row;
    }

    string StatusText()
    {
        if (this.share.Error is { } error)
            return error;
        if (this.share.IsBusy)
            return this.share.IsRunning ? this.l.Stopping : this.l.Starting;
        if (!this.share.IsRunning)
            return this.l.NotSharing;
        var https = this.share.IsHttps ? "HTTPS" : "HTTP";
        return this.share.AllowWrite ? this.l.SharingReadWriteFormat(https) : this.l.SharingReadOnlyFormat(https);
    }

    string TunnelText(string? url) => this.share.TunnelState switch
    {
        QuickTunnelState.Connected when url != null => url,
        QuickTunnelState.Connecting => this.l.OpeningLink,
        QuickTunnelState.Reconnecting => this.l.Reconnecting,
        QuickTunnelState.Failed => this.share.TunnelError ?? this.l.LinkFailed,
        _ when !this.share.IsRunning => this.l.Off,
        _ when this.share.TunnelError is { } error => error,
        _ => this.share.UseCode ? this.l.OffAnyoneWithCode : this.l.OffAnyone
    };

    static View Pill(string text, Color tint)
    {
        var label = Ui.Label(text, 10, bold: true, color: tint).Centered();
        label.VerticalOptions = LayoutOptions.Center;
        return new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            BackgroundColor = tint.WithAlpha(0.16f),
            HeightRequest = 20,
            Padding = new Thickness(8, 0),
            VerticalOptions = LayoutOptions.Center,
            Content = label
        };
    }

    static Label UrlLabel(string text, Color? color = null)
    {
        var label = Ui.Label(text, 11, color: color ?? Ui.Secondary);
        label.LineBreakMode = LineBreakMode.MiddleTruncation;
        ToolTipProperties.SetText(label, text);
        return label;
    }

    /// <summary>Copies an invitation (the address, the code, what they can do), then shows a tick for a moment so it's clear it happened.</summary>
    View CopyButton(string url, bool isPublic, string hint)
    {
        Border? button = null;
        button = Ui.SymbolButton("doc.on.doc", () =>
        {
            this.share.Copy(url, isPublic);
            button!.SetSymbol("checkmark", 11, Ui.Green);
            button.Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(1.2), () => button.SetSymbol("doc.on.doc", 11, Ui.Text));
        }, 11, Ui.Text, hint, Ui.Raised, new Thickness(7));
        button.StrokeShape = new RoundRectangle { CornerRadius = 7 };
        return button;
    }

    // ---------------------------------------------------------------------------------------------
    // The activity
    // ---------------------------------------------------------------------------------------------

    public void Tick()
    {
        var activity = this.share.Activity;
        var all = activity.Transfers;
        var shown = all.Where(t => !t.IsFinished).Concat(all.Where(t => t.IsFinished)).Take(MaxTransfersShown).ToList();
        // Rows are built again only when other transfers show; otherwise the numbers move in place, every second.
        if (!shown.SequenceEqual(this.transferLines.Select(t => t.Transfer)))
        {
            this.transferLines.Clear();
            this.transfers.Children.Clear();
            foreach (var transfer in shown)
            {
                var line = this.TransferRow(transfer);
                this.transferLines.Add(line);
                this.transfers.Children.Add(line.View);
            }
        }
        foreach (var line in this.transferLines)
            line.Show();

        var going = all.Count(t => !t.IsFinished);
        var list = activity.Requests;
        this.activityTitle.Text = going > 0 ? (going == 1 ? this.l.ActivityTransfer : this.l.ActivityTransfersFormat(going))
            : list.Count > 0 ? (list.Count == 1 ? this.l.ActivityRequest : this.l.ActivityRequestsFormat(list.Count))
            : this.l.Activity;

        // The requests only change when there's a new one: drawn again then, not every tick.
        var newest = list.FirstOrDefault();
        if (ReferenceEquals(newest, this.newestShown) && list.Count == this.requestCountShown)
            return;
        this.newestShown = newest;
        this.requestCountShown = list.Count;
        this.requests.Children.Clear();
        if (list.Count == 0)
        {
            var empty = Ui.Label(this.share.IsRunning ? this.l.NobodyYet : this.l.Intro, 11, color: Ui.Tertiary);
            empty.LineBreakMode = LineBreakMode.WordWrap;
            empty.MaxLines = 4;
            this.requests.Children.Add(empty);
            return;
        }
        foreach (var request in list.Take(60))
            this.requests.Children.Add(this.RequestRow(request));
    }

    TransferLine TransferRow(ShareTransfer transfer)
    {
        var upload = transfer.Direction == ShareTransferDirection.Upload;
        var symbol = upload ? "arrow.up.circle.fill" : "arrow.down.circle.fill";
        Color Tint() => transfer.State switch
        {
            ShareTransferState.Done => Ui.Green,
            ShareTransferState.Failed => Ui.Red,
            ShareTransferState.Interrupted or ShareTransferState.Stalled => Ui.Orange,
            _ => upload ? Ui.Orange : Ui.Teal
        };
        var icon = Ui.Symbol(symbol, 13, Tint()).CenteredVertically();
        var name = Ui.Label(transfer.Name, 11, bold: true);
        name.LineBreakMode = LineBreakMode.MiddleTruncation;
        var percent = Ui.Label("", 11, bold: true);

        var fill = new BoxView { CornerRadius = 2, HorizontalOptions = LayoutOptions.Start, WidthRequest = 0 };
        var bar = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 2 },
            BackgroundColor = Ui.Separator,
            HeightRequest = 4,
            Content = fill
        };
        // Read as it is now, not as it was when the row was made: the row stays while the transfer moves.
        bar.SizeChanged += (_, _) => fill.WidthRequest = bar.Width * transfer.Progress;

        var stats = Ui.Label("", 10, color: Ui.Secondary);
        stats.LineBreakMode = LineBreakMode.TailTruncation;

        void Show()
        {
            var tint = Tint();
            icon.SetSymbol(symbol, 13, tint);
            percent.Text = this.l.PercentFormat((transfer.Progress * 100).ToString("0"));
            percent.TextColor = tint;
            fill.Color = tint;
            if (bar.Width > 0)
                fill.WidthRequest = bar.Width * transfer.Progress;
            stats.Text = this.Stats(transfer);
        }
        Show();

        var top = new Grid
        {
            ColumnSpacing = 6,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { icon.At(column: 0), name.At(column: 1), percent.At(column: 2) }
        };
        return new TransferLine(transfer, new VerticalStackLayout { Spacing = 3, Children = { top, bar, stats } }, Show);
    }

    /// <summary>"12.3 MB of 40 MB · 4.2 MB/s · 7s left · 192.168.1.20", or how it ended.</summary>
    string Stats(ShareTransfer transfer)
    {
        var amount = this.l.AmountOfFormat(this.Size(transfer.Transferred), this.Size(transfer.Total));
        var state = transfer.State switch
        {
            ShareTransferState.Active when transfer.Remaining is { } left => this.l.SpeedLeftFormat(this.Size((long)transfer.BytesPerSecond), this.Left(left)),
            ShareTransferState.Active => transfer.BytesPerSecond > 0 ? this.l.PerSecondFormat(this.Size((long)transfer.BytesPerSecond)) : this.l.StateStarting,
            ShareTransferState.Stalled => this.l.StatePaused,
            ShareTransferState.Done => this.l.StateDone,
            ShareTransferState.Interrupted => this.l.StateInterrupted,
            _ => this.l.StateFailed
        };
        return this.l.TransferStatsFormat(amount, state, transfer.Client);
    }

    View RequestRow(ShareRequest request)
    {
        var (verb, tint) = request.Kind switch
        {
            ShareRequestKind.Opened => (this.l.Opened, Ui.Secondary),
            ShareRequestKind.Browsed => (this.l.BrowsedFormat(request.Detail), Ui.Secondary),
            ShareRequestKind.Downloaded => (this.l.DownloadedFormat(request.Detail), Ui.Teal),
            ShareRequestKind.UploadStarted => (this.l.UploadingFormat(request.Detail), Ui.Orange),
            ShareRequestKind.Uploaded => (this.l.UploadedFormat(request.Detail), Ui.Green),
            ShareRequestKind.FolderCreated => (this.l.MadeFolderFormat(request.Detail), Ui.Orange),
            ShareRequestKind.Deleted => (this.l.DeletedFormat(request.Detail), Ui.Red),
            ShareRequestKind.Entered => (this.l.EnteredCode, Ui.Green),
            ShareRequestKind.WrongCode => (this.l.WrongCode, Ui.Red),
            _ => (this.l.RefusedFormat(request.Detail), Ui.Red)
        };
        var time = Ui.Label(request.Time.ToLocalTime().ToString("t"), 10, color: Ui.Tertiary, width: 52);
        var what = Ui.Label(verb, 11, color: tint == Ui.Secondary ? Ui.Text : tint);
        what.LineBreakMode = LineBreakMode.MiddleTruncation;
        var who = Ui.Label(request.Client, 10, color: Ui.Tertiary);
        who.HorizontalTextAlignment = TextAlignment.End;
        return new Grid
        {
            HeightRequest = 20,
            ColumnSpacing = 6,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { time.At(column: 0), what.At(column: 1), who.At(column: 2) }
        };
    }

    string Size(long bytes)
    {
        string[] units = ["B", this.l.KB, this.l.MB, this.l.GB, this.l.TB];
        double value = bytes;
        var unit = 0;
        while (value >= 1000 && unit < units.Length - 1)
        {
            value /= 1000;
            unit++;
        }
        return unit == 0 ? this.l.BytesFormat(bytes) : $"{value:0.#} {units[unit]}";
    }

    string Left(TimeSpan left) => left.TotalSeconds < 60
        ? this.l.SecondsLeftFormat(Math.Max(1, (int)Math.Round(left.TotalSeconds)))
        : left.TotalHours < 1 ? this.l.MinutesLeftFormat((int)Math.Round(left.TotalMinutes)) : this.l.HoursLeftFormat((int)left.TotalHours, left.Minutes);

}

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
    readonly VerticalStackLayout transfers = new() { Spacing = 6 };
    readonly VerticalStackLayout requests = new() { Spacing = 0 };
    readonly Label activityTitle;
    ShareRequest? newestShown;
    int requestCountShown = -1;

    public ShareTab(ShareService share)
    {
        this.share = share;
        this.HeightRequest = TabHeight;
        this.ColumnSpacing = 14;
        this.ColumnDefinitions = [new ColumnDefinition(ControlsWidth), new ColumnDefinition(GridLength.Star)];

        this.Children.Add(this.Controls().At(column: 0));

        this.activityTitle = Ui.Label("Activity", 12, bold: true);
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
        var toggle = Ui.Chip(running ? "Stop sharing" : "Start sharing", () => _ = running ? this.share.StopAsync() : this.share.StartAsync(),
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
        rows.Children.Add(Row(folderIcon, folder, Ui.Chip("Choose…", () => _ = this.share.ChooseFolderAsync())));

        // Read only, or read and write.
        var readOnly = Ui.Chip("Read only", () => this.share.SetAllowWrite(false), selected: !this.share.AllowWrite, tint: Ui.Teal, symbol: "arrow.down.circle.fill");
        var readWrite = Ui.Chip("Read & write", () => this.share.SetAllowWrite(true), selected: this.share.AllowWrite, tint: Ui.Orange, symbol: "arrow.up.circle.fill");
        SemanticProperties.SetDescription(readOnly, "People can only download");
        SemanticProperties.SetDescription(readWrite, "People can upload, make folders and delete");
        rows.Children.Add(new HorizontalStackLayout { Spacing = 6, HeightRequest = RowHeight, Children = { readOnly, readWrite } });

        // The access code.
        var codeChip = Ui.Chip(this.share.UseCode ? "Code" : "No code", this.share.ToggleCode, selected: this.share.UseCode, tint: Ui.Yellow, symbol: "lock.fill");
        SemanticProperties.SetDescription(codeChip, this.share.UseCode ? "Access code on. Turn off" : "Anyone with the address can open it. Turn the code on");
        var code = new Label
        {
            Text = this.share.UseCode ? this.share.Code : "Anyone with the address",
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
            var button = Ui.SymbolButton("arrow.clockwise", this.share.NewCode, 11, Ui.Secondary, "New code (signs everyone out)", Ui.Raised, new Thickness(7));
            button.StrokeShape = new RoundRectangle { CornerRadius = 7 };
            newCode = button;
        }
        rows.Children.Add(Row(codeChip, code, newCode));

        // This network's address.
        var local = this.share.LocalUrl;
        rows.Children.Add(Row(Pill("This network", Ui.Blue), UrlLabel(local ?? "Start sharing to get an address"), local != null ? this.CopyButton(local, false, "Copy an invitation with this network's address") : null));

        // The public link.
        var tunnel = this.share.TunnelState;
        var open = tunnel is QuickTunnelState.Connected or QuickTunnelState.Connecting or QuickTunnelState.Reconnecting;
        var linkChip = Ui.Chip("Public link", this.share.ToggleTunnel, selected: open, tint: Ui.Purple, symbol: "link");
        if (!running)
        {
            linkChip.Opacity = 0.4;
            linkChip.InputTransparent = true;
        }
        var publicUrl = this.share.PublicUrl;
        var linkText = UrlLabel(this.TunnelText(publicUrl), publicUrl == null && this.share.TunnelError != null ? Ui.Orange : null);
        rows.Children.Add(Row(linkChip, linkText, publicUrl != null && tunnel == QuickTunnelState.Connected ? this.CopyButton(publicUrl, true, "Copy an invitation with the public link") : null));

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
            return this.share.IsRunning ? "Stopping…" : "Starting…";
        if (!this.share.IsRunning)
            return "Not sharing";
        var https = this.share.IsHttps ? "HTTPS" : "HTTP";
        return this.share.AllowWrite ? $"Sharing · read & write · {https}" : $"Sharing · read only · {https}";
    }

    string TunnelText(string? url) => this.share.TunnelState switch
    {
        QuickTunnelState.Connected when url != null => url,
        QuickTunnelState.Connecting => "Opening a public link…",
        QuickTunnelState.Reconnecting => "Reconnecting… (the link may change)",
        QuickTunnelState.Failed => this.share.TunnelError ?? "The public link couldn't open",
        _ when !this.share.IsRunning => "Off",
        _ when this.share.TunnelError is { } error => error,
        _ => this.share.UseCode ? "Off · anyone on the internet, with the code" : "Off · anyone on the internet"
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
        this.transfers.Children.Clear();
        foreach (var transfer in shown)
            this.transfers.Children.Add(TransferRow(transfer));

        var going = all.Count(t => !t.IsFinished);
        var list = activity.Requests;
        this.activityTitle.Text = going > 0 ? $"Activity · {going} transfer{(going == 1 ? "" : "s")} going" : list.Count > 0 ? $"Activity · {list.Count} request{(list.Count == 1 ? "" : "s")}" : "Activity";

        // The requests only change when there's a new one: drawn again then, not every tick.
        var newest = list.FirstOrDefault();
        if (ReferenceEquals(newest, this.newestShown) && list.Count == this.requestCountShown)
            return;
        this.newestShown = newest;
        this.requestCountShown = list.Count;
        this.requests.Children.Clear();
        if (list.Count == 0)
        {
            var empty = Ui.Label(this.share.IsRunning ? "Nobody's opened the share yet." : "Share a folder with phones and computers on this network, or with anyone through a public link.", 11, color: Ui.Tertiary);
            empty.LineBreakMode = LineBreakMode.WordWrap;
            empty.MaxLines = 4;
            this.requests.Children.Add(empty);
            return;
        }
        foreach (var request in list.Take(60))
            this.requests.Children.Add(RequestRow(request));
    }

    static View TransferRow(ShareTransfer transfer)
    {
        var upload = transfer.Direction == ShareTransferDirection.Upload;
        var tint = transfer.State switch
        {
            ShareTransferState.Done => Ui.Green,
            ShareTransferState.Failed => Ui.Red,
            ShareTransferState.Interrupted or ShareTransferState.Stalled => Ui.Orange,
            _ => upload ? Ui.Orange : Ui.Teal
        };
        var icon = Ui.Symbol(upload ? "arrow.up.circle.fill" : "arrow.down.circle.fill", 13, tint).CenteredVertically();
        var name = Ui.Label(transfer.Name, 11, bold: true);
        name.LineBreakMode = LineBreakMode.MiddleTruncation;
        var percent = Ui.Label($"{transfer.Progress * 100:0}%", 11, bold: true, color: tint);

        var fill = new BoxView { Color = tint, CornerRadius = 2, HorizontalOptions = LayoutOptions.Start, WidthRequest = 0 };
        var bar = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 2 },
            BackgroundColor = Ui.Separator,
            HeightRequest = 4,
            Content = fill
        };
        var progress = transfer.Progress;
        bar.SizeChanged += (_, _) => fill.WidthRequest = bar.Width * progress;

        var stats = Ui.Label(Stats(transfer), 10, color: Ui.Secondary);
        stats.LineBreakMode = LineBreakMode.TailTruncation;

        var top = new Grid
        {
            ColumnSpacing = 6,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { icon.At(column: 0), name.At(column: 1), percent.At(column: 2) }
        };
        return new VerticalStackLayout { Spacing = 3, Children = { top, bar, stats } };
    }

    /// <summary>"12.3 MB of 40 MB · 4.2 MB/s · 7s left · 192.168.1.20", or how it ended.</summary>
    static string Stats(ShareTransfer transfer)
    {
        var amount = $"{Size(transfer.Transferred)} of {Size(transfer.Total)}";
        var state = transfer.State switch
        {
            ShareTransferState.Active when transfer.Remaining is { } left => $"{Size((long)transfer.BytesPerSecond)}/s · {Left(left)}",
            ShareTransferState.Active => transfer.BytesPerSecond > 0 ? $"{Size((long)transfer.BytesPerSecond)}/s" : "starting",
            ShareTransferState.Stalled => "paused, can resume",
            ShareTransferState.Done => "done",
            ShareTransferState.Interrupted => "stopped part way, can resume",
            _ => "failed"
        };
        return $"{amount} · {state} · {transfer.Client}";
    }

    static View RequestRow(ShareRequest request)
    {
        var (verb, tint) = request.Kind switch
        {
            ShareRequestKind.Opened => ("Opened the share", Ui.Secondary),
            ShareRequestKind.Browsed => ($"Browsed {request.Detail}", Ui.Secondary),
            ShareRequestKind.Downloaded => ($"Downloaded {request.Detail}", Ui.Teal),
            ShareRequestKind.UploadStarted => ($"Uploading {request.Detail}", Ui.Orange),
            ShareRequestKind.Uploaded => ($"Uploaded {request.Detail}", Ui.Green),
            ShareRequestKind.FolderCreated => ($"Made folder {request.Detail}", Ui.Orange),
            ShareRequestKind.Deleted => ($"Deleted {request.Detail}", Ui.Red),
            ShareRequestKind.Entered => ("Entered the code", Ui.Green),
            ShareRequestKind.WrongCode => ("Wrong code", Ui.Red),
            _ => ($"Refused: {request.Detail}", Ui.Red)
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

    static string Size(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1000 && unit < units.Length - 1)
        {
            value /= 1000;
            unit++;
        }
        return unit == 0 ? $"{bytes} B" : $"{value:0.#} {units[unit]}";
    }

    static string Left(TimeSpan left) => left.TotalSeconds < 60
        ? $"{Math.Max(1, (int)Math.Round(left.TotalSeconds))}s left"
        : left.TotalHours < 1 ? $"{(int)Math.Round(left.TotalMinutes)} min left" : $"{(int)left.TotalHours} h {left.Minutes} min left";
}

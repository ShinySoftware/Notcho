using Microsoft.Maui.Controls.Shapes;
using Shiny.Maui.Controls.Barcodes;
using Shiny.Net.HttpServer.Ssh;
using Notcho.Services;
using Notcho.Share.Server;

namespace Notcho.Views;

/// <summary>
/// Sharing a folder, or a set of files. The controls on the left: on or off, the folder or the files, which folder
/// (or how many files, and adding more), read only or read and write (a set is always read only), the
/// access code, the two addresses (this network, and the public link) with a copy button each, and what to copy to
/// send someone: the whole message, the address alone or the code alone. On the
/// right, what's happening: files going either way with their progress, speed and time left, then every
/// request since sharing started, with who made it (their address; through the public link, the address the tunnel
/// saw). The log can run to thousands, so it only draws the rows in view, and can be cleared; dragging the panel
/// taller gives it the room. While files are shared, the files sit over the activity, each with a button to take it off
/// the share. The address can show as a QR code in the activity's place, for a phone to scan. The activity redraws in
/// place each tick; the controls are built again when something about them changes.
/// </summary>
sealed class ShareTab : Grid, ILiveView
{
    const double RowHeight = 26;
    const double RowSpacing = 7;
    /// <summary>Eight rows of controls.</summary>
    const double TabHeight = 8 * RowHeight + 7 * RowSpacing + 10;
    /// <summary>The shared files shown before the list scrolls.</summary>
    const int FilesShown = 3;
    const double FileRowHeight = 22;
    const double CodeSize = 150;
    const double ControlsWidth = 300;
    const int MaxTransfersShown = 2;
    const double LogRowHeight = 20;
    /// <summary>How much taller dragging can make the tab: plenty of log, without a panel taller than a screen.</summary>
    const double MaxGrowth = 520;

    static readonly string Monospace = OperatingSystem.IsWindows() ? "Consolas" : OperatingSystem.IsLinux() ? "Monospace" : "Menlo";

    readonly ShareService share;
    readonly ShareTabLocalized l;
    readonly VerticalStackLayout transfers = new() { Spacing = 6 };
    readonly Label activityTitle;
    readonly RequestLog log;
    /// <summary>While the public link is open: how long it has left, and that visitors meet the tunnel's warning page first.</summary>
    readonly Label linkNotice;
    /// <summary>The activity's version last drawn: the log is drawn again only when it changes, or it's scrolled.</summary>
    long versionShown = -1;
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
        this.activityTitle.VerticalOptions = LayoutOptions.Center;
        // A small button like the copy buttons, rather than another chip.
        var clear = Ui.SymbolButton("trash", share.ClearLog, 11, Ui.Secondary, l.ClearLogHint, Ui.Raised, new Thickness(7));
        clear.StrokeShape = new RoundRectangle { CornerRadius = 7 };
        ToolTipProperties.SetText(clear, l.ClearLogHint);
        var heading = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { this.activityTitle.At(column: 0), clear.At(column: 1) }
        };
        this.log = new RequestLog(this);
        this.linkNotice = Ui.Label("", 11, color: Ui.Yellow);
        this.linkNotice.LineBreakMode = LineBreakMode.WordWrap;
        this.linkNotice.MaxLines = 3;
        this.linkNotice.IsVisible = false;
        var activity = new Grid
        {
            RowSpacing = 6,
            RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star)],
            Children = { heading.At(row: 0), this.linkNotice.At(row: 1), this.transfers.At(row: 2), this.log.View.At(row: 3) }
        };
        var activityCard = Ui.Card(activity, new Thickness(10, 8));
        var right = new Grid
        {
            RowSpacing = 8,
            RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star)]
        };
        right.Children.Add(activityCard.At(row: 1));
        if (share.ShowingCode && share.Address is { } address)
        {
            // The code in the activity's place; the activity goes on counting underneath, for when it's back.
            activityCard.IsVisible = false;
            var code = this.CodeCard(address.Url, address.IsPublic);
            Grid.SetRowSpan(code, 2);
            right.Children.Add(code);
        }
        else if (share.SharesFiles)
            right.Children.Add(this.FilesCard().At(row: 0));
        this.Children.Add(right.At(column: 1));

        // Dragging the panel taller gives the log the room, as far as it has rows to fill it.
        GrowingList.Attach(this, () => Math.Min(MaxGrowth, Math.Max(0, this.share.Activity.RequestCount * LogRowHeight - this.log.View.Height)), extra =>
        {
            this.HeightRequest = TabHeight + extra;
            return extra;
        });

        this.Tick();
    }

    // ---------------------------------------------------------------------------------------------
    // The controls
    // ---------------------------------------------------------------------------------------------

    View Controls()
    {
        var rows = new VerticalStackLayout { Spacing = RowSpacing, VerticalOptions = LayoutOptions.Start };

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

        // The folder, or a set of files: one at a time, and a tap moves between them at once.
        var files = this.share.SharesFiles;
        var folderChip = Ui.Chip(this.l.Folder, () => _ = this.share.ShareFolderAsync(), selected: !files, tint: Ui.Blue, symbol: "folder.fill", id: "ShareFolder");
        var filesChip = Ui.Chip(this.l.Files, () => _ = this.share.ShareFilesAsync(), selected: files, tint: Ui.Blue, symbol: "doc.on.doc.fill", id: "ShareFiles");
        ToolTipProperties.SetText(folderChip, this.l.FolderHint);
        ToolTipProperties.SetText(filesChip, this.l.FilesHint);
        rows.Children.Add(new HorizontalStackLayout { Spacing = 6, HeightRequest = RowHeight, Children = { folderChip, filesChip } });

        if (files)
        {
            // How many files, and more to add; each is listed beside, where it can be taken off.
            var count = this.share.Files.Count;
            var what = Ui.Label(count == 0 ? this.l.NoFiles : this.share.SharedName, 12, bold: true, color: count == 0 ? Ui.Tertiary : Ui.Text);
            what.LineBreakMode = LineBreakMode.MiddleTruncation;
            ToolTipProperties.SetText(what, String.Join(Environment.NewLine, this.share.Files.Select(f => f.Path)));
            rows.Children.Add(Row(Ui.Symbol("doc.on.doc.fill", 14, Ui.Blue), what, Ui.Chip(this.l.AddFiles, () => _ = this.share.AddFilesAsync(), id: "ShareAddFiles")));

            // Always read only: said, rather than offered.
            var readOnlyNote = Ui.Label(this.l.FilesReadOnly, 11, color: Ui.Secondary);
            readOnlyNote.LineBreakMode = LineBreakMode.TailTruncation;
            rows.Children.Add(Row(Ui.Symbol("arrow.down.circle.fill", 14, Ui.Teal), readOnlyNote));
        }
        else
        {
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
        }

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
        rows.Children.Add(Row(Pill(this.l.ThisNetwork, Ui.Blue), UrlLabel(local ?? this.l.StartToGetAddress), local != null ? this.CopyButton(local, this.l.CopyLocalInvite) : null));

        // The public link.
        var tunnel = this.share.TunnelState;
        var open = tunnel is QuickTunnelState.Connected or QuickTunnelState.Connecting or QuickTunnelState.Reconnecting;
        var linkChip = Ui.Chip(this.l.PublicLink, this.share.ToggleTunnel, selected: open, tint: Ui.Purple, symbol: "link");
        if (!running)
        {
            linkChip.Opacity = 0.4;
            linkChip.InputTransparent = true;
            ToolTipProperties.SetText(linkChip, this.l.StartForPublicLink);
        }
        else
        {
            // Said before it's opened: a public link lasts an hour, and visitors see the tunnel's own warning page first.
            ToolTipProperties.SetText(linkChip, this.l.PublicLinkNote);
        }
        var publicUrl = this.share.PublicUrl;
        // Not sharing yet: the link can't open, and the row says so rather than just "Off", on two lines if it needs them.
        var linkText = UrlLabel(this.TunnelText(publicUrl), !running ? Ui.Yellow : publicUrl == null && this.share.TunnelError != null ? Ui.Orange : null);
        if (!running)
        {
            linkText.LineBreakMode = LineBreakMode.WordWrap;
            linkText.MaxLines = 2;
            linkText.FontSize = 10;
        }
        rows.Children.Add(Row(linkChip, linkText, publicUrl != null && tunnel == QuickTunnelState.Connected ? this.CopyButton(publicUrl, this.l.CopyPublicInvite) : null));

        rows.Children.Add(this.CopyRow());
        return rows;
    }

    /// <summary>
    /// What to copy to send someone, as small buttons like the rest of the copy buttons: the message (the public link
    /// while it's open, this network's address otherwise, and the code when there is one), and the code alone while
    /// there is one. Each address alone is the copy button at the end of its own row. Each says what it copies when
    /// pointed at, and shows a tick once it has.
    /// </summary>
    View CopyRow()
    {
        var address = this.share.Address;
        var caption = Ui.Label(this.l.CopyCaption, 11, color: Ui.Secondary);
        var buttons = new HorizontalStackLayout { Spacing = 6 };

        var messageHint = address is { IsPublic: true }
            ? (this.share.UseCode ? this.l.CopyMessagePublicCodeHint : this.l.CopyMessagePublicHint)
            : (this.share.UseCode ? this.l.CopyMessageLocalCodeHint : this.l.CopyMessageLocalHint);
        // No address until sharing starts: nothing to send yet but the code.
        buttons.Children.Add(this.CopySymbol("envelope.fill", address == null ? this.l.StartToGetAddress : messageHint,
            address == null ? null : () => this.share.Invitation(address.Value.Url, address.Value.IsPublic)));
        if (this.share.UseCode)
            buttons.Children.Add(this.CopySymbol("key.fill", this.l.CopyCodeHint, () => this.share.Code));
        // The address as a QR code, in the activity's place, while there's an address to show.
        var showing = this.share.ShowingCode && address != null;
        var qr = Ui.SymbolButton("qrcode", this.share.ToggleCodeShown, 11, showing ? Ui.Blue : Ui.Text, showing ? this.l.HideCodeHint : this.l.ShowCodeHint, showing ? Ui.Blue.WithAlpha(0.22f) : Ui.Raised, new Thickness(7));
        qr.StrokeShape = new RoundRectangle { CornerRadius = 7 };
        ToolTipProperties.SetText(qr, address == null ? this.l.StartToGetAddress : showing ? this.l.HideCodeHint : this.l.ShowCodeHint);
        if (address == null)
        {
            qr.Opacity = 0.4;
            qr.InputTransparent = true;
        }
        buttons.Children.Add(qr);
        // In the end column, lined up under the copy buttons above them.
        return Row(caption, new ContentView(), buttons);
    }

    // ---------------------------------------------------------------------------------------------
    // The files, and the QR code
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// The files shared, each with its size and a button to take it off the share; a few show, and the rest scroll. A
    /// file that's been moved or deleted isn't listed, as it isn't on the page.
    /// </summary>
    View FilesCard()
    {
        var shared = this.share.Files;
        var list = new VerticalStackLayout { Spacing = 0 };
        foreach (var file in shared)
        {
            var icon = Ui.Symbol(file.IsFolder ? "folder.fill" : "doc.fill", 11, file.IsFolder ? Ui.Blue : Ui.Secondary);
            var name = Ui.Label(file.Name, 11);
            name.LineBreakMode = LineBreakMode.MiddleTruncation;
            ToolTipProperties.SetText(name, file.Path);
            var size = Ui.Label(file.IsFolder ? this.l.AsZip : this.Size(FileLength(file.Path)), 10, color: Ui.Tertiary);
            var remove = Ui.SymbolButton("xmark", () => this.share.RemoveFile(file.Path), 9, Ui.Tertiary, this.l.RemoveFile, padding: new Thickness(4));
            ToolTipProperties.SetText(remove, this.l.RemoveFile);
            list.Children.Add(new Grid
            {
                HeightRequest = FileRowHeight,
                ColumnSpacing = 6,
                ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto)],
                Children = { icon.CenteredVertically().At(column: 0), name.CenteredVertically().At(column: 1), size.CenteredVertically().At(column: 2), remove.CenteredVertically().At(column: 3) }
            });
        }

        View body = shared.Count == 0
            ? WrappedNote(this.l.NoFilesHint)
            : new ScrollView { Content = list, HeightRequest = Math.Min(shared.Count, FilesShown) * FileRowHeight };
        var title = Ui.Label(shared.Count == 1 ? this.l.SharedFileOne : this.l.SharedFilesFormat(shared.Count), 12, bold: true);
        return Ui.Card(new VerticalStackLayout { Spacing = 4, Children = { title, body } }, new Thickness(10, 8));
    }

    /// <summary>The address as a QR code for a phone's camera, with the address under it and which one it is.</summary>
    View CodeCard(string url, bool isPublic)
    {
        var code = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            BackgroundColor = Colors.White,
            Padding = 6,
            HorizontalOptions = LayoutOptions.Center,
            Content = new QRCodeView { Value = url, Size = (int)CodeSize, WidthRequest = CodeSize, HeightRequest = CodeSize, BackgroundColor = Colors.White }
        };
        var caption = Ui.Label(isPublic ? this.l.ScanPublic : this.l.ScanLocal, 11, color: Ui.Secondary).Centered();
        var address = UrlLabel(url);
        address.HorizontalTextAlignment = TextAlignment.Center;
        var close = Ui.SymbolButton("xmark", this.share.ToggleCodeShown, 10, Ui.Tertiary, this.l.HideCodeHint, padding: new Thickness(4));
        ToolTipProperties.SetText(close, this.l.HideCodeHint);
        close.HorizontalOptions = LayoutOptions.End;
        close.VerticalOptions = LayoutOptions.Start;
        var stack = new VerticalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center, Children = { code, caption, address } };
        return Ui.Card(new Grid { Children = { stack, close } }, new Thickness(10, 8));
    }

    static Label WrappedNote(string text)
    {
        var note = Ui.Label(text, 11, color: Ui.Tertiary);
        note.LineBreakMode = LineBreakMode.WordWrap;
        note.MaxLines = 3;
        return note;
    }

    /// <summary>A file's size, or nothing once it's gone.</summary>
    static long FileLength(string path)
    {
        var file = new FileInfo(path);
        return file.Exists ? file.Length : 0;
    }

    /// <summary>A small copy button: copies what <paramref name="text"/> gives, then shows a tick for a moment. Dimmed with nothing to copy.</summary>
    View CopySymbol(string symbol, string hint, Func<string>? text)
    {
        Border? button = null;
        button = Ui.SymbolButton(symbol, () =>
        {
            if (text == null)
                return;
            this.share.CopyText(text());
            button!.SetSymbol("checkmark", 11, Ui.Green);
            button.Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(1.2), () => button.SetSymbol(symbol, 11, Ui.Text));
        }, 11, Ui.Text, hint, Ui.Raised, new Thickness(7));
        button.StrokeShape = new RoundRectangle { CornerRadius = 7 };
        ToolTipProperties.SetText(button, hint);
        if (text == null)
        {
            button.Opacity = 0.4;
            button.InputTransparent = true;
        }
        return button;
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
        _ when !this.share.IsRunning => this.l.StartForPublicLink,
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

    /// <summary>
    /// Copies the address beside it, alone, then shows a tick for a moment so it's clear it happened. The whole
    /// message, with the code, is the Copy to send row's.
    /// </summary>
    View CopyButton(string url, string hint)
    {
        Border? button = null;
        button = Ui.SymbolButton("doc.on.doc", () =>
        {
            this.share.CopyText(url);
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
        this.ShowLinkNotice();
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
        var count = activity.RequestCount;
        this.activityTitle.Text = going > 0 ? (going == 1 ? this.l.ActivityTransfer : this.l.ActivityTransfersFormat(going))
            : count > 0 ? (count == 1 ? this.l.ActivityRequest : this.l.ActivityRequestsFormat(count.ToString("N0")))
            : this.l.Activity;

        // The requests only change when there's a new one: drawn again then, not every tick.
        var version = activity.Version;
        if (version == this.versionShown)
            return;
        this.versionShown = version;
        this.log.Show(this.share.IsRunning ? this.l.NobodyYet : this.l.Intro);
    }

    /// <summary>
    /// The public link's notice, each tick: opening, how many minutes it has left, or that its hour is up. Hidden while
    /// the link is off.
    /// </summary>
    void ShowLinkNotice()
    {
        var state = this.share.TunnelState;
        var open = state is QuickTunnelState.Connecting or QuickTunnelState.Connected or QuickTunnelState.Reconnecting;
        this.linkNotice.IsVisible = open;
        if (!open)
            return;
        var left = this.share.PublicLinkLeft;
        this.linkNotice.Text = left switch
        {
            null => this.l.PublicLinkNote,
            { TotalMinutes: < 1 } => this.l.PublicLinkEnded,
            { } time => this.l.PublicLinkLeftFormat((int)Math.Ceiling(time.TotalMinutes))
        };
    }

    /// <summary>
    /// The log of requests, newest first, drawing only the rows in view: a few rows made once, moved down the list and
    /// filled in again as it scrolls, inside a space as tall as the whole log. Thousands of requests cost no more than
    /// the rows that show.
    /// </summary>
    sealed class RequestLog
    {
        readonly ShareTab tab;
        readonly ScrollView scroll = new();
        readonly Grid canvas = new() { VerticalOptions = LayoutOptions.Start };
        readonly List<LogRow> rows = [];
        readonly Label empty;

        public RequestLog(ShareTab tab)
        {
            this.tab = tab;
            this.empty = Ui.Label("", 11, color: Ui.Tertiary);
            this.empty.LineBreakMode = LineBreakMode.WordWrap;
            this.empty.MaxLines = 4;
            this.empty.VerticalOptions = LayoutOptions.Start;
            this.canvas.Children.Add(this.empty);
            this.scroll.Content = this.canvas;
            this.scroll.Scrolled += (_, _) => this.Draw();
            this.scroll.SizeChanged += (_, _) => this.Draw();
        }

        public View View => this.scroll;

        /// <summary>The log as it is now, or <paramref name="emptyText"/> while there's nothing in it.</summary>
        public void Show(string emptyText)
        {
            this.empty.Text = emptyText;
            this.Draw();
        }

        void Draw()
        {
            var activity = this.tab.share.Activity;
            var count = activity.RequestCount;
            this.empty.IsVisible = count == 0;
            // Empty, it's as tall as the words saying so; otherwise as tall as every row, though only a few are drawn.
            this.canvas.HeightRequest = count == 0 ? -1 : count * LogRowHeight;

            // Enough rows for the height in view and one more, made as the log first gets that tall.
            var needed = (int)Math.Ceiling(Math.Max(this.scroll.Height, LogRowHeight) / LogRowHeight) + 1;
            while (this.rows.Count < needed)
            {
                var row = this.tab.NewLogRow();
                this.rows.Add(row);
                this.canvas.Children.Add(row.View);
            }

            var first = Math.Max(0, (int)(this.scroll.ScrollY / LogRowHeight));
            var shown = activity.RequestsAt(first, this.rows.Count);
            for (var i = 0; i < this.rows.Count; i++)
            {
                var row = this.rows[i];
                row.View.IsVisible = i < shown.Count;
                if (i < shown.Count)
                {
                    row.View.TranslationY = (first + i) * LogRowHeight;
                    this.tab.Fill(row, shown[i]);
                }
            }
        }
    }

    /// <summary>A row of the log, made once and filled in again with whichever request scrolls into it.</summary>
    sealed record LogRow(Grid View, Label Time, Label What, Label Who);

    LogRow NewLogRow()
    {
        var time = Ui.Label("", 10, color: Ui.Tertiary, width: 52);
        var what = Ui.Label("", 11);
        what.LineBreakMode = LineBreakMode.MiddleTruncation;
        var who = Ui.Label("", 10, color: Ui.Tertiary);
        who.HorizontalTextAlignment = TextAlignment.End;
        who.LineBreakMode = LineBreakMode.TailTruncation;
        who.MaximumWidthRequest = 170;
        var view = new Grid
        {
            HeightRequest = LogRowHeight,
            VerticalOptions = LayoutOptions.Start,
            ColumnSpacing = 6,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { time.At(column: 0), what.At(column: 1), who.At(column: 2) }
        };
        return new LogRow(view, time, what, who);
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
        return this.l.TransferStatsFormat(amount, state, this.Who(transfer.Client));
    }

    void Fill(LogRow row, ShareRequest request)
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
        row.Time.Text = request.Time.ToLocalTime().ToString("t");
        row.What.Text = verb;
        row.What.TextColor = tint == Ui.Secondary ? Ui.Text : tint;
        var who = this.Who(request.Client);
        row.Who.Text = who;
        ToolTipProperties.SetText(row.Who, who);
    }

    /// <summary>Who made a request or a transfer: their address, marked when it came through the public link.</summary>
    string Who(string client) => ShareActivity.IsPublicLink(client)
        ? this.l.ViaPublicLinkFormat(ShareActivity.AddressOf(client))
        : client;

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

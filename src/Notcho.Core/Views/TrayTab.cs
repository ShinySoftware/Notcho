using Notcho.Tray;
using Microsoft.Maui.Controls.Shapes;
using Notcho.Drop;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>Where files dragged over the notch can go.</summary>
public enum DropTargetKind
{
    Tray,
    /// <summary>The Converter tab.</summary>
    Convert,
    /// <summary>Trust the apps (see <see cref="Platform.IFileActions.RemoveQuarantineAsync"/>).</summary>
    Trust
}

/// <summary>A drag over the notch: which targets it's offered besides the tray.</summary>
/// <param name="Convert">The Converter tab is shown, so the files can go there.</param>
/// <param name="App">An app is in the drag, so it can be trusted.</param>
public sealed record TrayDrag(bool Convert, bool App);

/// <summary>The shelf: a drop target when empty, otherwise the files as tiles with their actions.</summary>
/// <remarks>
/// While files are being dragged in, targets slide in beside the tray's: Convert (the Converter tab) and,
/// for an app, one to trust it. The drop lands on the window as a whole, so the controller asks
/// <see cref="TargetAt"/> where it fell.
/// </remarks>
sealed class TrayTab : VerticalStackLayout, ILiveView
{
    const int Columns = 6;
    const int MaxShown = 12;
    const double DropHeight = 112;
    const int PeerColumns = 3;

    readonly List<(DropTargetKind Kind, Border Target, Color Tint)> targets = [];
    /// <summary>Each transfer's row, which moves in place every second (see <see cref="Tick"/>).</summary>
    readonly List<Action> transferLines = [];
    readonly TrayTabLocalized l;

    public TrayTab(FileTrayService tray, DropService drop, TrayTabLocalized l, TrayDrag? drag = null)
    {
        this.l = l;
        this.Spacing = 10;
        var files = tray.Files;

        if (tray.Notice is { } notice)
            this.Children.Add(this.Notice(tray, notice));

        // Another Notcho offering files: answered here, before anything else.
        if (drag == null && drop.Pending is { } offer)
            this.Children.Add(this.Offer(drop, offer));

        if (drag is { Convert: true } or { App: true })
        {
            this.targets.Add((DropTargetKind.Tray, DropTarget("tray.and.arrow.down.fill", Ui.Teal, l.AddToTray, l.AddToTrayDetail), Ui.Teal));
            if (drag.Convert)
                this.targets.Add((DropTargetKind.Convert, DropTarget("arrow.triangle.2.circlepath", Ui.Purple, l.Convert, l.ConvertDetail), Ui.Purple));
            if (drag.App)
                this.targets.Add((DropTargetKind.Trust, DropTarget("checkmark.shield.fill", Ui.Green, l.RemoveQuarantine, l.RemoveQuarantineDetail), Ui.Green));

            var row = new Grid { ColumnSpacing = 10 };
            for (var i = 0; i < this.targets.Count; i++)
            {
                row.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
                row.Children.Add(this.targets[i].Target.At(column: i));
            }
            // The others slide in beside the tray's.
            foreach (var (_, target, _) in this.targets.Skip(1))
            {
                target.Opacity = 0;
                target.TranslationX = 40;
                target.Loaded += (_, _) =>
                {
                    _ = target.FadeToAsync(1, 220, Easing.CubicOut);
                    _ = target.TranslateToAsync(0, 0, 220, Easing.CubicOut);
                };
            }
            this.Children.Add(row);
            this.DragMoved(new Point(-1, -1));
            return;
        }

        // Transfers to and from other Notchos, on both ends: how far along, how fast, how it ended.
        foreach (var transfer in drop.Transfers)
            this.Children.Add(this.TransferRow(drop, transfer));

        if (drop.Picking is { } picking)
        {
            this.Children.Add(this.Picker(drop, picking));
            return;
        }

        if (files.Count == 0)
        {
            this.Children.Add(new Border
            {
                Stroke = Ui.Separator,
                StrokeThickness = 1.5,
                StrokeDashArray = [5, 4],
                StrokeShape = new RoundRectangle { CornerRadius = Ui.CardRadius },
                BackgroundColor = Ui.Surface.WithAlpha(0.5f),
                HeightRequest = DropHeight,
                Content = new VerticalStackLayout
                {
                    Spacing = 6,
                    VerticalOptions = LayoutOptions.Center,
                    Children =
                    {
                        Centre(Ui.Symbol("tray.and.arrow.down.fill", 24, Ui.Teal)),
                        Ui.Label(l.DropFiles, 13, bold: true).Centered(),
                        Ui.Label(tray.Actions.ShareName is { } share ? l.DropThenShareFormat(share) : l.DropThen, 11, color: Ui.Secondary).Centered()
                    }
                }
            });
            return;
        }

        var grid = new Grid { ColumnSpacing = 8, RowSpacing = 8 };
        for (var c = 0; c < Columns; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));

        var shown = files.Take(MaxShown).ToList();
        for (var i = 0; i < shown.Count; i++)
        {
            if (i % Columns == 0)
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            grid.Children.Add(this.Tile(tray, drop, shown[i]).At(row: i / Columns, column: i % Columns));
        }
        this.Children.Add(grid);

        var buttons = new HorizontalStackLayout { Spacing = 6 };
        buttons.Children.Add(Ui.Chip(l.Copy, () => tray.Actions.Copy(tray.Files), selected: true, symbol: "doc.on.doc.fill"));
        if (drop.IsSupported)
        {
            var send = Ui.Chip(l.SendTo, () => drop.Pick(tray.Files), symbol: "paperplane.fill");
            ToolTipProperties.SetText(send, l.SendToHint);
            buttons.Children.Add(send);
        }
        if (tray.Actions.ShareName is { } shareName)
            buttons.Children.Add(Ui.Chip(shareName, () => tray.Actions.Share(tray.Files), symbol: tray.Actions.ShareSymbol));
        buttons.Children.Add(Ui.Chip(l.Reveal, () => tray.Actions.Reveal(tray.Files), symbol: "folder.fill"));
        buttons.Children.Add(Ui.Chip(l.Clear, tray.Clear, tint: Ui.Red, symbol: "trash.fill"));

        var count = files.Count == 1 ? l.OneFile : l.FilesFormat(files.Count);
        var actions = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children =
            {
                Ui.Label(files.Count > MaxShown ? l.NotShownFormat(count, files.Count - MaxShown) : count, 11, color: Ui.Secondary).At(column: 0),
                buttons.At(column: 1)
            }
        };
        this.Children.Add(actions);
    }

    /// <summary>The target at <paramref name="point"/> in the window: the tray's when it's over none.</summary>
    public DropTargetKind TargetAt(Point point)
    {
        var over = this.targets.Where(t => WindowBounds(t.Target).Contains(point)).Select(t => (DropTargetKind?)t.Kind).FirstOrDefault();
        return over ?? DropTargetKind.Tray;
    }

    /// <summary>Lights up the target the drag is over.</summary>
    public void DragMoved(Point point)
    {
        var over = this.TargetAt(point);
        foreach (var (kind, target, tint) in this.targets)
            Light(target, tint, kind == over);
    }

    static void Light(Border target, Color tint, bool on)
    {
        target.Stroke = on ? tint : Ui.Separator;
        target.BackgroundColor = on ? tint.WithAlpha(0.14f) : Ui.Surface.WithAlpha(0.5f);
    }

    /// <summary>Where a view is in its window: its bounds offset by every parent's, up to the page.</summary>
    static Rect WindowBounds(VisualElement view)
    {
        double x = 0, y = 0;
        for (Element? e = view; e is VisualElement v and not Page; e = e.Parent)
        {
            x += v.X + v.TranslationX;
            y += v.Y + v.TranslationY;
        }
        return new Rect(x, y, view.Width, view.Height);
    }

    static Border DropTarget(string symbol, Color tint, string title, string detail)
    {
        var target = new Border
        {
            Stroke = Ui.Separator,
            StrokeThickness = 1.5,
            StrokeDashArray = [5, 4],
            StrokeShape = new RoundRectangle { CornerRadius = Ui.CardRadius },
            BackgroundColor = Ui.Surface.WithAlpha(0.5f),
            HeightRequest = DropHeight,
            Content = new VerticalStackLayout
            {
                Spacing = 6,
                VerticalOptions = LayoutOptions.Center,
                Children =
                {
                    Centre(Ui.Symbol(symbol, 24, tint)),
                    Ui.Label(title, 13, bold: true).Centered(),
                    Ui.Label(detail, 11, color: Ui.Secondary).Centered()
                }
            }
        };
        return target;
    }

    View Notice(FileTrayService tray, TrayNotice notice)
    {
        var (symbol, tint) = notice switch
        {
            { Working: true } => ("hourglass", Ui.Secondary),
            { Failed: true } => ("exclamationmark.triangle.fill", Ui.Orange),
            _ => ("checkmark.shield.fill", Ui.Green)
        };
        var message = Ui.Label(notice.Message, 12);
        message.MaxLines = 2;
        message.LineBreakMode = LineBreakMode.WordWrap;

        return Ui.Card(new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children =
            {
                Ui.Symbol(symbol, 13, tint).CenteredVertically().At(column: 0),
                message.At(column: 1),
                Ui.SymbolButton("xmark", tray.DismissNotice, 10, Ui.Tertiary, this.l.Dismiss, padding: new Thickness(3)).CenteredVertically().At(column: 2)
            }
        }, new Thickness(10, 8));
    }

    static View Centre(View view)
    {
        view.HorizontalOptions = LayoutOptions.Center;
        return view;
    }

    View Tile(FileTrayService tray, DropService drop, string path)
    {
        var icon = Ui.Platform.FileIcon(path, 64);
        var image = new Image
        {
            Source = icon == null ? null : ImageSource.FromStream(() => new MemoryStream(icon)),
            WidthRequest = 40,
            HeightRequest = 40,
            Aspect = Aspect.AspectFit,
            HorizontalOptions = LayoutOptions.Center
        };
        image.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(() => tray.Actions.Open(path)) });

        var name = Ui.Label(System.IO.Path.GetFileName(path), 10, color: Ui.Secondary, width: 60);
        name.HorizontalOptions = LayoutOptions.Center;
        name.HorizontalTextAlignment = TextAlignment.Center;
        name.LineBreakMode = LineBreakMode.MiddleTruncation;

        var actions = new HorizontalStackLayout
        {
            Spacing = 0,
            HorizontalOptions = LayoutOptions.Center,
            Children =
            {
                Ui.SymbolButton("doc.on.doc", () => tray.Actions.Copy([path]), 10, Ui.Secondary, this.l.Copy, padding: new Thickness(3)),
                Ui.SymbolButton("magnifyingglass", () => tray.Actions.Reveal([path]), 10, Ui.Secondary, this.l.RevealInFormat(tray.Actions.FileManagerName), padding: new Thickness(3)),
                Ui.SymbolButton("xmark", () => tray.Remove(path), 10, Ui.Tertiary, this.l.Remove, padding: new Thickness(3))
            }
        };

        var tile = Ui.Card(new VerticalStackLayout { Spacing = 3, Children = { image, name, actions } }, new Thickness(4, 8, 4, 4), radius: 12);
        FlyoutBase.SetContextFlyout(tile, this.Menu(tray, drop, path));
        return tile;
    }

    /// <summary>The tile's right-click menu: its buttons, and more that have no room on it.</summary>
    MenuFlyout Menu(FileTrayService tray, DropService drop, string path)
    {
        static MenuFlyoutItem Item(string text, Action clicked)
            => new() { Text = text, Command = new Command(clicked) };

        var actions = tray.Actions;
        var menu = new MenuFlyout
        {
            Item(this.l.Open, () => actions.Open(path)),
            Item(this.l.Copy, () => actions.Copy([path])),
            Item(this.l.RevealInFormat(actions.FileManagerName), () => actions.Reveal([path]))
        };
        if (drop.IsSupported)
            menu.Add(Item(this.l.SendTo, () => drop.Pick([path])));
        if (actions.ShareName is { } share)
            menu.Add(Item(share, () => actions.Share([path])));
        if (actions.CanRemoveQuarantine(path))
        {
            menu.Add(new MenuFlyoutSeparator());
            menu.Add(Item(this.l.RemoveQuarantineFlags, () => _ = tray.RemoveQuarantineAsync(path)));
        }
        menu.Add(new MenuFlyoutSeparator());
        menu.Add(Item(this.l.RemoveFromTray,
 () => tray.Remove(path)));
        return menu;
    }

    // ---------------------------------------------------------------------------------------------
    // Notcho Drop
    // ---------------------------------------------------------------------------------------------

    public void Tick()
    {
        foreach (var show in this.transferLines)
            show();
    }

    string Count(int files) => files == 1 ? this.l.OneFile : this.l.FilesFormat(files);

    /// <summary>"Allan's Mac wants to send 3 files (24 MB)", with Accept, Always accept and Decline.</summary>
    View Offer(DropService drop, DropOfferRequest offer)
    {
        var message = Ui.Label(this.l.WantsToSendFormat(offer.SenderName, this.Count(offer.Files.Count), ConverterService.Bytes(offer.TotalBytes)), 13, bold: true);
        message.LineBreakMode = LineBreakMode.WordWrap;
        message.MaxLines = 2;
        var names = Ui.Label(String.Join(", ", offer.Files.Take(4).Select(f => f.Name)) + (offer.Files.Count > 4 ? "…" : ""), 11, color: Ui.Secondary);
        names.LineBreakMode = LineBreakMode.TailTruncation;

        var always = Ui.Chip(this.l.AlwaysAccept, () => drop.Answer(true, trust: true), symbol: "checkmark.seal.fill");
        ToolTipProperties.SetText(always, this.l.AlwaysAcceptHint);
        var buttons = new HorizontalStackLayout
        {
            Spacing = 6,
            Children =
            {
                Ui.Chip(this.l.Accept, () => drop.Answer(true), selected: true, tint: Ui.Green, symbol: "checkmark"),
                always,
                Ui.Chip(this.l.Decline, () => drop.Answer(false), tint: Ui.Red, symbol: "xmark")
            }
        };

        return Ui.Card(new Grid
        {
            ColumnSpacing = 10,
            RowSpacing = 6,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto)],
            Children =
            {
                Ui.Symbol("square.and.arrow.down.fill", 20, Ui.Teal).At(row: 0, column: 0),
                message.At(row: 0, column: 1),
                names.At(row: 1, column: 1),
                buttons.At(row: 2, column: 1)
            }
        }, new Thickness(12, 10));
    }

    /// <summary>The Notchos nearby, as they come and go; one clicked is sent the files.</summary>
    View Picker(DropService drop, IReadOnlyList<string> paths)
    {
        var header = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children =
            {
                Ui.Caption(this.l.SendFormat(this.Count(paths.Count))).CenteredVertically().At(column: 0),
                Ui.Chip(this.l.Cancel, drop.ClosePicker).At(column: 1)
            }
        };

        var peers = drop.Peers;
        View body;
        if (peers.Count == 0)
        {
            var hint = Ui.Label(this.l.LookingHint, 11, color: Ui.Tertiary);
            hint.LineBreakMode = LineBreakMode.WordWrap;
            hint.HorizontalTextAlignment = TextAlignment.Center;
            body = new VerticalStackLayout
            {
                Spacing = 6,
                Padding = new Thickness(0, 14),
                Children =
                {
                    new ActivityIndicator { IsRunning = true, Color = Ui.Secondary, WidthRequest = 18, HeightRequest = 18, HorizontalOptions = LayoutOptions.Center },
                    Ui.Label(this.l.LookingForNotchos, 13, bold: true).Centered(),
                    hint
                }
            };
        }
        else
        {
            var grid = new Grid { ColumnSpacing = 8, RowSpacing = 8 };
            for (var c = 0; c < PeerColumns; c++)
                grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            for (var i = 0; i < peers.Count; i++)
            {
                if (i % PeerColumns == 0)
                    grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                grid.Children.Add(this.PeerTile(drop, peers[i]).At(row: i / PeerColumns, column: i % PeerColumns));
            }
            body = grid;
        }

        return Ui.Card(new VerticalStackLayout { Spacing = 10, Children = { header, body } }, new Thickness(12, 10));
    }

    View PeerTile(DropService drop, DropPeer peer)
    {
        var symbol = peer.Os switch
        {
            "macos" => "laptopcomputer",
            "windows" => "pc",
            _ => "desktopcomputer"
        };
        var detail = !peer.Compatible ? this.l.NeedsNewer : drop.IsTrusted(peer.Fingerprint) ? this.l.TrustedMachine : "";
        var name = Ui.Label(peer.Name, 12, bold: true, color: peer.Compatible ? Ui.Text : Ui.Tertiary);
        name.LineBreakMode = LineBreakMode.TailTruncation;
        var text = new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center, Children = { name } };
        if (detail.Length > 0)
            text.Children.Add(Ui.Label(detail, 10, color: Ui.Secondary));

        var tile = new Border
        {
            AutomationId = $"drop-peer-{peer.Id}",
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            BackgroundColor = Ui.Raised,
            Padding = new Thickness(10, 8),
            Content = new Grid
            {
                ColumnSpacing = 8,
                ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
                Children =
                {
                    Ui.Symbol(symbol, 18, peer.Compatible ? Ui.Blue : Ui.Tertiary).CenteredVertically().At(column: 0),
                    text.At(column: 1)
                }
            }
        };
        return peer.Compatible ? tile.Pressable(() => drop.SendTo(peer)) : tile;
    }

    /// <summary>A transfer, either way: who to or from, a bar, and "12 MB of 40 MB · 4 MB/s · 0:07 left" or how it ended.</summary>
    View TransferRow(DropService drop, DropTransfer transfer)
    {
        var sending = transfer.Direction == DropDirection.Sending;
        var symbol = sending ? "arrow.up.circle.fill" : "arrow.down.circle.fill";
        Color Tint() => transfer.State switch
        {
            DropTransferState.Done => Ui.Green,
            DropTransferState.Failed or DropTransferState.Refused => Ui.Red,
            DropTransferState.Cancelled => Ui.Secondary,
            _ => sending ? Ui.Orange : Ui.Teal
        };

        var icon = Ui.Symbol(symbol, 14, Tint()).CenteredVertically();
        var who = sending ? this.l.ToFormat(transfer.PeerName) : this.l.FromFormat(transfer.PeerName);
        var title = Ui.Label(transfer.Files.Count > 0 ? $"{who} · {this.Count(transfer.Files.Count)}" : who, 12, bold: true);
        title.LineBreakMode = LineBreakMode.TailTruncation;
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
        bar.SizeChanged += (_, _) => fill.WidthRequest = bar.Width * transfer.Progress;
        var stats = Ui.Label("", 10, color: Ui.Secondary);
        stats.LineBreakMode = LineBreakMode.TailTruncation;

        void Show()
        {
            var tint = Tint();
            icon.SetSymbol(symbol, 14, tint);
            percent.Text = transfer.State == DropTransferState.Moving ? this.l.PercentFormat((transfer.Progress * 100).ToString("0")) : "";
            percent.TextColor = tint;
            fill.Color = tint;
            if (bar.Width > 0)
                fill.WidthRequest = bar.Width * transfer.Progress;
            stats.Text = this.Stats(transfer);
        }
        Show();
        this.transferLines.Add(Show);

        var top = new Grid
        {
            ColumnSpacing = 6,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Auto)],
            Children = { icon.At(column: 0), title.At(column: 1), percent.CenteredVertically().At(column: 2) }
        };
        if (sending && transfer.IsActive)
            top.Children.Add(Ui.SymbolButton("xmark", () => drop.Cancel(transfer), 10, Ui.Tertiary, this.l.Cancel, padding: new Thickness(3)).CenteredVertically().At(column: 3));

        return Ui.Card(new VerticalStackLayout { Spacing = 4, Children = { top, bar, stats } }, new Thickness(10, 8));
    }

    string Stats(DropTransfer transfer)
    {
        switch (transfer.State)
        {
            case DropTransferState.Waiting:
                return transfer.Files.Count == 0 ? this.l.Preparing : this.l.WaitingFormat(transfer.PeerName);
            case DropTransferState.Moving:
                var amount = this.l.AmountOfFormat(ConverterService.Bytes(transfer.BytesDone), ConverterService.Bytes(transfer.TotalBytes));
                if (transfer.BytesPerSecond <= 0)
                    return amount;
                var speed = this.l.PerSecondFormat(ConverterService.Bytes((long)transfer.BytesPerSecond));
                var left = TimeSpan.FromSeconds(Math.Max(0, transfer.TotalBytes - transfer.BytesDone) / transfer.BytesPerSecond);
                return $"{amount} · {speed} · {this.l.LeftFormat(Left(left))}";
            case DropTransferState.Done:
                return transfer.Direction == DropDirection.Sending ? this.l.Sent : this.l.Received;
            default:
                return transfer.Reason switch
                {
                    DropReasons.Declined => this.l.ReasonDeclined,
                    DropReasons.Off => this.l.ReasonOff,
                    DropReasons.TrustedOnly => this.l.ReasonTrustedOnly,
                    DropReasons.Busy => this.l.ReasonBusy,
                    DropReasons.NoRoom => this.l.ReasonNoRoom,
                    DropReasons.TimedOut => this.l.ReasonTimedOut,
                    DropReasons.Unreachable => this.l.ReasonUnreachable,
                    DropReasons.Cancelled => this.l.ReasonCancelled,
                    _ => this.l.ReasonFailed
                };
        }
    }

    /// <summary>"0:07", "3:05", "1:02:10".</summary>
    static string Left(TimeSpan left) => left.TotalHours >= 1
        ? $"{(int)left.TotalHours}:{left.Minutes:00}:{left.Seconds:00}"
        : $"{left.Minutes}:{left.Seconds:00}";
}

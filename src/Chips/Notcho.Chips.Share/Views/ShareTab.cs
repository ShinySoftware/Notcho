using Microsoft.Maui.Controls.Shapes;
using Shiny.Maui.Controls.Barcodes;
using Shiny.Net.HttpServer.Ssh;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Share.Server;

namespace Notcho.Views;

/// <summary>
/// Sharing a folder, a set of files or the photo library, in two bands: the controls along the top, and what's happening
/// across the whole width under them, taking the rest of the panel's height. Before sharing, the controls are a small
/// form (the folder, the files or the photos, read only or read and write (a set and the photos are always read only),
/// the access code, then one button to start), beside what sharing does, the files picked or the albums to pick from.
/// While sharing, what to give someone: what's shared and how, with Stop; the address card (this network's or the public
/// link, picked as a choice, in a field with its copy button); the invitation card (the code, the language and the whole
/// message to send); and beside them the address as a QR code, for a phone to scan. Under them, the files shared (each
/// with a button to take it off the share) or the albums, then the activity: files
/// going either way with their progress, speed and time left, then every request since sharing started, with who made it
/// (their address; through the public link, the address the tunnel saw). The log can run to thousands, so it only draws
/// the rows in view, and can be cleared. The activity redraws in place each tick; the controls are built again when
/// something about them changes.
/// </summary>
sealed class ShareTab : Grid, ILiveView
{
    const double RowHeight = 26;
    const double RowGap = 7;
    /// <summary>The shared files shown before the list scrolls.</summary>
    const int FilesShown = 5;
    const double FileRowHeight = 22;
    const double CodeSize = 150;
    /// <summary>The controls' column; what's beside them (the QR code, the files picked, what sharing does) has the rest.</summary>
    const double ControlsWidth = 392;
    /// <summary>The column of the form's row names: Share, Access, Code, Language.</summary>
    const double LabelWidth = 62;
    const int MaxTransfersShown = 3;
    const double LogRowHeight = 20;
    /// <summary>The log's column for who made a request: an IPv6 address through the public link fits.</summary>
    const double WhoWidth = 220;
    /// <summary>What a scroll bar floating over the log covers of the end of its rows.</summary>
    const double FloatingScrollBar = 14;
    /// <summary>The log at the tab's own size: a few rows, and whatever height the panel has besides.</summary>
    const double LogShortest = 4 * LogRowHeight;
    /// <summary>How much taller than its own size the tab gets: the panel's height, without one taller than a screen.</summary>
    const double MaxGrowth = 600;

    static readonly string Monospace = OperatingSystem.IsWindows() ? "Consolas" : OperatingSystem.IsLinux() ? "Monospace" : "Menlo";

    readonly ShareService share;
    readonly ShareTabLocalized l;
    readonly IShareSheet? sheet;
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

    public ShareTab(ShareService share, ShareTabLocalized l, IEnumerable<IShareSheet> sheets)
    {
        this.share = share;
        this.l = l;
        this.sheet = sheets.FirstOrDefault();
        this.RowSpacing = 10;
        this.RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star)];

        // Made before the controls: it's the address card's, and each tick says how long the link has left.
        this.linkNotice = Ui.Label("", 10.5, color: Ui.Yellow);
        this.linkNotice.LineBreakMode = LineBreakMode.WordWrap;
        this.linkNotice.MaxLines = 3;
        this.linkNotice.IsVisible = false;
        this.Children.Add(this.Top().At(row: 0));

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
        this.log.View.HeightRequest = LogShortest;
        var activity = new Grid
        {
            RowSpacing = 6,
            RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star)],
            Children = { heading.At(row: 0), this.transfers.At(row: 1), this.log.View.At(row: 2) }
        };
        // While a set is shared, its files sit over the activity; before, they're beside the form. The albums the same.
        share.EnsureAlbums();
        if (share.IsRunning && share.SharesFiles)
            this.Children.Add(this.FilesCard().At(row: 1));
        else if (share.IsRunning && share.SharesPhotos)
            this.Children.Add(this.AlbumsCard().At(row: 1));
        this.Children.Add(Ui.Card(activity, new Thickness(10, 8)).At(row: 2));

        // The tab fills the panel's height: the controls keep their size, and the log takes the rest, so the panel is never
        // half empty under a short log.
        GrowingList.Attach(this, () => MaxGrowth, extra =>
        {
            this.log.View.HeightRequest = LogShortest + extra;
            return extra;
        });

        this.Tick();
    }

    // ---------------------------------------------------------------------------------------------
    // The controls
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// The band along the top: the controls, and beside them the address as a QR code while sharing; before, the files
    /// picked, or what sharing does.
    /// </summary>
    View Top()
    {
        var top = new Grid { ColumnSpacing = 12, ColumnDefinitions = [new ColumnDefinition(ControlsWidth), new ColumnDefinition(GridLength.Star)] };
        if (this.share.IsRunning)
        {
            top.Children.Add(this.Sharing().At(column: 0));
            if (this.share.Address is { } address)
                top.Children.Add(this.CodeCard(address.Url, address.IsPublic).At(column: 1));
        }
        else
        {
            top.Children.Add(this.Setup().At(column: 0));
            var beside = this.share.SharesPhotos ? this.AlbumsCard() : this.share.SharesFiles ? this.FilesCard() : this.IntroCard();
            top.Children.Add(beside.At(column: 1));
        }
        return top;
    }

    /// <summary>Before sharing a folder: what sharing does, beside the form.</summary>
    View IntroCard()
    {
        var note = WrappedNote(this.l.Intro);
        note.MaxLines = 6;
        note.TextColor = Ui.Secondary;
        return Ui.Card(new VerticalStackLayout
        {
            Spacing = 8,
            VerticalOptions = LayoutOptions.Center,
            Children = { Ui.Symbol("folder.badge.person.crop", 22, Ui.Blue), note }
        }, new Thickness(12, 10));
    }

    /// <summary>
    /// Before sharing: what to share, who may change it and whether it takes a code, each a labelled row of choices,
    /// and one button to start. Each choice is a segmented control, so what's picked reads apart from what's a button.
    /// </summary>
    View Setup()
    {
        var form = new Grid
        {
            RowSpacing = RowGap,
            ColumnSpacing = 10,
            ColumnDefinitions = [new ColumnDefinition(LabelWidth), new ColumnDefinition(GridLength.Star)],
            RowDefinitions = [new RowDefinition(RowHeight), new RowDefinition(RowHeight), new RowDefinition(RowHeight), new RowDefinition(RowHeight)]
        };

        // The folder, a set of files, or the photo library where there's one: one at a time, and a tap moves between them
        // at once.
        var files = this.share.SharesFiles;
        var photos = this.share.SharesPhotos;
        var choices = new List<Segment>
        {
            new(this.l.Folder, "folder.fill", !files && !photos, Ui.Blue, () => _ = this.share.ShareFolderAsync(), this.l.FolderHint, "ShareFolder"),
            new(this.l.Files, "doc.on.doc.fill", files, Ui.Blue, () => _ = this.share.ShareFilesAsync(), this.l.FilesHint, "ShareFiles")
        };
        if (this.share.CanSharePhotos)
            choices.Add(new(this.l.Photos, "photo.on.rectangle", photos, Ui.Blue, () => _ = this.share.SharePhotosAsync(), this.l.PhotosHint, "SharePhotos"));
        var what = Segmented([.. choices]);
        form.Children.Add(FormLabel(this.l.ShareLabel).At(row: 0));
        form.Children.Add(what.At(row: 0, column: 1));

        if (photos)
        {
            // Which albums, picked beside; and access, asked for here while it never has been.
            var name = Ui.Label(this.AlbumsSummary(), 12, bold: true, color: this.share.HasPhotoAccess ? Ui.Text : Ui.Tertiary);
            name.LineBreakMode = LineBreakMode.TailTruncation;
            View? allow = this.share.PhotoAccess == PhotoAccess.NotDetermined
                ? Ui.Chip(this.l.AllowPhotos, () => _ = this.share.RequestPhotoAccessAsync(), id: "ShareAllowPhotos")
                : null;
            form.Children.Add(Row(Ui.Symbol("photo.on.rectangle", 13, Ui.Blue), name, allow).At(row: 1, column: 1));

            // Always read only: said, rather than offered.
            var note = Ui.Label(this.l.PhotosReadOnly, 11, color: Ui.Secondary);
            note.LineBreakMode = LineBreakMode.TailTruncation;
            note.VerticalOptions = LayoutOptions.Center;
            ToolTipProperties.SetText(note, this.l.PhotosReadOnly);
            form.Children.Add(note.At(row: 2, column: 1));
        }
        else if (files)
        {
            // How many files, and more to add; each is listed beside, where it can be taken off.
            var count = this.share.Files.Count;
            var name = Ui.Label(count == 0 ? this.l.NoFiles : this.share.SharedName, 12, bold: true, color: count == 0 ? Ui.Tertiary : Ui.Text);
            name.LineBreakMode = LineBreakMode.MiddleTruncation;
            ToolTipProperties.SetText(name, String.Join(Environment.NewLine, this.share.Files.Select(f => f.Path)));
            form.Children.Add(Row(Ui.Symbol("doc.on.doc.fill", 13, Ui.Blue), name, Ui.Chip(this.l.AddFiles, () => _ = this.share.AddFilesAsync(), id: "ShareAddFiles")).At(row: 1, column: 1));

            // Always read only: said, rather than offered.
            var note = Ui.Label(this.l.FilesReadOnly, 11, color: Ui.Secondary);
            note.LineBreakMode = LineBreakMode.TailTruncation;
            note.VerticalOptions = LayoutOptions.Center;
            ToolTipProperties.SetText(note, this.l.FilesReadOnly);
            form.Children.Add(note.At(row: 2, column: 1));
        }
        else
        {
            var name = Ui.Label(this.share.FolderName, 12, bold: true, color: String.IsNullOrEmpty(this.share.Folder) ? Ui.Tertiary : Ui.Text);
            name.LineBreakMode = LineBreakMode.MiddleTruncation;
            ToolTipProperties.SetText(name, this.share.Folder);
            form.Children.Add(Row(Ui.Symbol("folder.fill", 13, Ui.Blue), name, Ui.Chip(this.l.Choose, () => _ = this.share.ChooseFolderAsync())).At(row: 1, column: 1));

            // Read only, or read and write.
            var access = Segmented(
                new Segment(this.l.ReadOnly, null, !this.share.AllowWrite, Ui.Teal, () => this.share.SetAllowWrite(false), this.l.ReadOnlyHint),
                new Segment(this.l.ReadWrite, null, this.share.AllowWrite, Ui.Orange, () => this.share.SetAllowWrite(true), this.l.ReadWriteHint));
            form.Children.Add(access.At(row: 2, column: 1));
        }
        form.Children.Add(FormLabel(this.l.AccessLabel).At(row: 2));

        form.Children.Add(FormLabel(this.l.Code).At(row: 3));
        form.Children.Add(this.CodeRow().At(row: 3, column: 1));

        // One way in: the button, and under it only what's wrong or what's happening.
        var start = Ui.Chip(this.l.StartSharing, () => _ = this.share.StartAsync(), selected: true, tint: Ui.Green, symbol: "play.fill");
        start.HeightRequest = 32;
        if (this.share.IsBusy)
        {
            start.Opacity = 0.5;
            start.InputTransparent = true;
        }
        var layout = new VerticalStackLayout { Spacing = RowGap, VerticalOptions = LayoutOptions.Start, Children = { form, new BoxView { HeightRequest = 4, Color = Colors.Transparent }, start } };
        if (this.share.Error != null || this.share.IsBusy)
        {
            var status = Ui.Label(this.StatusText(), 11, color: this.share.Error != null ? Ui.Orange : Ui.Secondary);
            status.LineBreakMode = LineBreakMode.WordWrap;
            status.MaxLines = 2;
            status.HorizontalTextAlignment = TextAlignment.Center;
            layout.Children.Add(status);
        }
        return layout;
    }

    /// <summary>
    /// While sharing: what's shared and how, with Stop; then the address card (which address to give, this network's or
    /// the public link, which opening is all it takes; that address with its copy button; the link's time left) and the
    /// invitation card (the code, the language, and what to send).
    /// </summary>
    View Sharing()
    {
        // What's shared, and how: a dot, the name, the way it's shared under it, and Stop.
        var dot = new Ellipse { Fill = this.share.Error != null ? Ui.Orange : Ui.Green, WidthRequest = 8, HeightRequest = 8, VerticalOptions = LayoutOptions.Center };
        var name = Ui.Label(this.share.SharedName, 13, bold: true);
        name.LineBreakMode = LineBreakMode.MiddleTruncation;
        ToolTipProperties.SetText(name, this.share.SharesPhotos ? this.AlbumsSummary() : this.share.SharesFiles ? String.Join(Environment.NewLine, this.share.Files.Select(f => f.Path)) : this.share.Folder);
        var how = Ui.Label(this.SharingText(), 10, color: this.share.Error != null || this.share.TunnelState == QuickTunnelState.Failed ? Ui.Orange : Ui.Secondary);
        how.LineBreakMode = LineBreakMode.TailTruncation;
        ToolTipProperties.SetText(how, how.Text);
        // Outlined rather than filled: the button to reach for while sharing is Copy invitation.
        var stop = Ui.Chip(this.l.StopSharing, () => _ = this.share.StopAsync(), tint: Ui.Red, symbol: "stop.fill");
        if (this.share.IsBusy)
        {
            stop.Opacity = 0.5;
            stop.InputTransparent = true;
        }
        var status = new Grid
        {
            Padding = new Thickness(4, 0, 0, 0),
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children =
            {
                dot.At(column: 0),
                new VerticalStackLayout { Spacing = 0, VerticalOptions = LayoutOptions.Center, Children = { name, how } }.At(column: 1),
                stop.CenteredVertically().At(column: 2)
            }
        };

        return new VerticalStackLayout { Spacing = 10, VerticalOptions = LayoutOptions.Start, Children = { status, this.AddressCard(), this.InvitationCard() } };
    }

    /// <summary>
    /// Which address, and the address in a field with its copy button, and how long the public link has left.
    /// </summary>
    View AddressCard()
    {
        var rows = new VerticalStackLayout { Spacing = RowGap + 1 };

        // Which address: this network's, or the public link (choosing it opens it; going back closes it).
        var tunnel = this.share.TunnelState;
        var open = tunnel is QuickTunnelState.Connected or QuickTunnelState.Connecting or QuickTunnelState.Reconnecting;
        rows.Children.Add(Segmented(
            new Segment(this.l.ThisNetwork, "wifi", !open, Ui.Blue, () => { if (open) this.share.ToggleTunnel(); }, this.l.CopyLocalInvite),
            new Segment(this.l.PublicLink, "link", open, Ui.Purple, () => { if (!open) this.share.ToggleTunnel(); }, this.l.PublicLinkNote)));

        // The address itself, in a field, with its copy button.
        var url = open ? (tunnel == QuickTunnelState.Connected ? this.share.PublicUrl : null) : this.share.LocalUrl;
        var text = UrlLabel(url ?? (open ? this.TunnelText(this.share.PublicUrl) : this.l.StartToGetAddress), url == null ? Ui.Tertiary : Ui.Text);
        text.FontFamily = url == null ? null : Monospace;
        var field = new Grid
        {
            ColumnSpacing = 6,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { text.CenteredVertically().At(column: 0) }
        };
        if (url != null)
            field.Children.Add(this.CopyButton(url, open ? this.l.CopyPublicInvite : this.l.CopyLocalInvite).At(column: 1));
        rows.Children.Add(new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 8 },
            BackgroundColor = Ui.Raised,
            HeightRequest = 32,
            Padding = new Thickness(10, 0, 3, 0),
            Content = field
        });
        rows.Children.Add(this.linkNotice);
        return Ui.Card(rows, new Thickness(10, 10));
    }

    /// <summary>The code and the language, each beside its own label as before sharing, and what to send.</summary>
    View InvitationCard()
    {
        Grid Labelled(string label, View value) => new()
        {
            ColumnSpacing = 10,
            ColumnDefinitions = [new ColumnDefinition(LabelWidth), new ColumnDefinition(GridLength.Star)],
            Children = { FormLabel(label).At(column: 0), value.At(column: 1) }
        };

        var rows = new VerticalStackLayout
        {
            Spacing = RowGap + 1,
            Children = { Labelled(this.l.Code, this.CodeRow()), Labelled(this.l.LanguageLabel, this.LanguageRow()), this.SendRow() }
        };
        return Ui.Card(rows, new Thickness(10, 10));
    }

    /// <summary>
    /// The language the invitation is copied and sent in: each Notcho writes in, named in itself so the person it's for
    /// can be thought of rather than the sender, or all of them, one after another.
    /// </summary>
    View LanguageRow()
    {
        var picked = this.share.InviteLanguage;
        var segments = Languages.Supported
            .Select(language => new Segment(language.Name, null, picked == language.Code, Ui.Blue, () => this.share.SetInviteLanguage(language.Code), this.l.LanguageHintFormat(language.Name), "ShareLanguage." + language.Code))
            .Append(new Segment(this.l.AllLanguages, "globe", picked == ShareService.AllLanguages, Ui.Blue, () => this.share.SetInviteLanguage(ShareService.AllLanguages), this.l.AllLanguagesHint, "ShareLanguage.all"))
            .ToArray();
        return Segmented(segments);
    }

    /// <summary>The code on or off, and the code itself with a button for a new one; or who can open it without one.</summary>
    View CodeRow()
    {
        var use = this.share.UseCode;
        var toggle = Segmented(
            new Segment(this.l.CodeOn, "lock.fill", use, Ui.Yellow, () => { if (!use) this.share.ToggleCode(); }, this.l.CodeOffHint),
            new Segment(this.l.CodeOff, null, !use, Ui.Orange, () => { if (use) this.share.ToggleCode(); }, this.l.CodeOnHint));
        toggle.WidthRequest = 116;
        var value = new Label
        {
            Text = use ? this.share.Code : this.l.AnyoneWithAddress,
            FontFamily = use ? Monospace : null,
            FontSize = use ? 13 : 10,
            FontAttributes = use ? FontAttributes.Bold : FontAttributes.None,
            TextColor = use ? Ui.Text : Ui.Orange,
            VerticalTextAlignment = TextAlignment.Center,
            // Without a code, who can open it, on two lines when it needs them.
            LineBreakMode = use ? LineBreakMode.TailTruncation : LineBreakMode.WordWrap,
            MaxLines = use ? 1 : 2
        };
        View? newCode = null;
        if (use)
        {
            var button = Ui.SymbolButton("arrow.clockwise", this.share.NewCode, 10, Ui.Secondary, this.l.NewCode, padding: new Thickness(5));
            ToolTipProperties.SetText(button, this.l.NewCode);
            newCode = button;
        }
        return Row(toggle, value, newCode);
    }

    /// <summary>
    /// What to send someone: the whole message (the public link while it's open, this network's address otherwise,
    /// and the code when there is one), copied or handed to the system's share sheet (Messages, Mail, AirDrop) where
    /// there is one, and the code alone while there is one. Each says what it does when pointed at, and the copies show a tick once they have.
    /// </summary>
    View SendRow()
    {
        var address = this.share.Address;
        var buttons = new HorizontalStackLayout { Spacing = 6, HorizontalOptions = LayoutOptions.End };

        var messageHint = address is { IsPublic: true }
            ? (this.share.UseCode ? this.l.CopyMessagePublicCodeHint : this.l.CopyMessagePublicHint)
            : (this.share.UseCode ? this.l.CopyMessageLocalCodeHint : this.l.CopyMessageLocalHint);
        View invite = this.CopyChip(this.l.CopyInvitation, "envelope.fill", messageHint,
            address == null ? null : () => this.share.Invitation(address.Value.Url, address.Value.IsPublic));

        if (this.sheet != null && address != null)
        {
            var (url, isPublic) = address.Value;
            Border? send = null;
            send = Ui.SymbolButton("square.and.arrow.up", () =>
            {
                Usage.Action("share.send");
                this.sheet.ShareText(send!, this.share.InvitationSubject(), this.share.Invitation(url, isPublic));
            }, 11, Ui.Text, this.l.SendInvitationHint, Ui.Raised, new Thickness(7), "ShareSendInvitation");
            send.StrokeShape = new RoundRectangle { CornerRadius = 7 };
            ToolTipProperties.SetText(send, this.l.SendInvitationHint);
            buttons.Children.Add(send);
        }
        if (this.share.UseCode)
            buttons.Children.Add(this.CopySymbol("key.fill", this.l.CopyCodeHint, () => this.share.Code));

        return new Grid
        {
            ColumnSpacing = 6,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { invite.At(column: 0), buttons.At(column: 1) }
        };
    }

    /// <summary>A labelled copy button, filled: copies what <paramref name="text"/> gives, then says so for a moment.</summary>
    View CopyChip(string label, string symbol, string hint, Func<string>? text)
    {
        var icon = Ui.Symbol(symbol, 11, Colors.Black);
        var caption = new Label { Text = label, FontSize = 12, FontAttributes = FontAttributes.Bold, TextColor = Colors.Black, VerticalTextAlignment = TextAlignment.Center };
        var chip = new Border
        {
            AutomationId = "ShareCopyInvitation",
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 7 },
            BackgroundColor = Ui.Blue,
            HeightRequest = 28,
            Padding = new Thickness(12, 0),
            Content = new HorizontalStackLayout { Spacing = 6, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center, Children = { icon, caption } }
        };
        ToolTipProperties.SetText(chip, hint);
        SemanticProperties.SetDescription(chip, hint);
        chip.Pressable(() =>
        {
            if (text == null)
                return;
            this.share.CopyText(text());
            icon.SetSymbol("checkmark", 11, Colors.Black);
            chip.Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(1.2), () => icon.SetSymbol(symbol, 11, Colors.Black));
        });
        if (text == null)
        {
            chip.Opacity = 0.4;
            chip.InputTransparent = true;
        }
        return chip;
    }

    /// <summary>One choice of a <see cref="Segmented"/> control.</summary>
    sealed record Segment(string Text, string? Symbol, bool Selected, Color Tint, Action Tapped, string? Hint = null, string? Id = null);

    /// <summary>
    /// Choices side by side in one rounded track, the one picked filled in its colour: so a choice never looks like a
    /// button that does something, and a button never looks like a choice.
    /// </summary>
    static Border Segmented(params Segment[] segments)
    {
        var track = new Grid { ColumnSpacing = 2 };
        for (var i = 0; i < segments.Length; i++)
        {
            var segment = segments[i];
            var ink = segment.Selected ? Colors.Black : Ui.Secondary;
            var content = new HorizontalStackLayout { Spacing = 5, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
            if (segment.Symbol != null)
                content.Children.Add(Ui.Symbol(segment.Symbol, 10, ink));
            content.Children.Add(new Label { Text = segment.Text, FontSize = 11.5, FontAttributes = FontAttributes.Bold, TextColor = ink, VerticalTextAlignment = TextAlignment.Center, LineBreakMode = LineBreakMode.TailTruncation, MaxLines = 1 });
            var part = new Border
            {
                AutomationId = segment.Id ?? segment.Text,
                StrokeThickness = 0,
                StrokeShape = new RoundRectangle { CornerRadius = 11 },
                BackgroundColor = segment.Selected ? segment.Tint : Colors.Transparent,
                Padding = new Thickness(6, 0),
                Content = content
            }.Pressable(segment.Tapped);
            if (segment.Hint != null)
                ToolTipProperties.SetText(part, segment.Hint);
            track.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            track.Children.Add(part.At(column: i));
        }
        return new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 13 },
            BackgroundColor = Ui.Raised,
            HeightRequest = RowHeight,
            Padding = 2,
            Content = track
        };
    }

    /// <summary>A form row's name, small and quiet, so the eye goes to the choices.</summary>
    static Label FormLabel(string text)
    {
        var label = Ui.Label(text.ToUpper(System.Globalization.CultureInfo.CurrentUICulture), 9.5, bold: true, color: Ui.Tertiary);
        label.VerticalOptions = LayoutOptions.Center;
        label.LineBreakMode = LineBreakMode.TailTruncation;
        return label;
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
        title.VerticalOptions = LayoutOptions.Center;
        // More can be added while sharing too, where the form's Add files isn't.
        var add = Ui.SymbolButton("plus", () => _ = this.share.AddFilesAsync(), 10, Ui.Secondary, this.l.AddFiles, Ui.Raised, new Thickness(6));
        add.StrokeShape = new RoundRectangle { CornerRadius = 7 };
        ToolTipProperties.SetText(add, this.l.AddFiles);
        var heading = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { title.At(column: 0), add.At(column: 1) }
        };
        return Ui.Card(new VerticalStackLayout { Spacing = 4, Children = { heading, body } }, new Thickness(10, 8));
    }

    /// <summary>"All albums", the one album's name, or how many are picked.</summary>
    string AlbumsSummary()
    {
        if (this.share.AllAlbums)
            return this.l.AllAlbums;
        var picked = this.share.PickedAlbums;
        var one = picked.Count == 1 ? this.share.Albums.FirstOrDefault(a => a.Id == picked[0]) : null;
        return one?.Name ?? this.l.AlbumsCountFormat(picked.Count);
    }

    /// <summary>
    /// The albums to share: every one (the way it starts), or the few ticked here, each with how many photos and videos
    /// it holds; a tap applies at once, while sharing too. Without access, what to do about it instead. A few show, and
    /// the rest scroll, as the files do.
    /// </summary>
    View AlbumsCard()
    {
        var title = Ui.Label(this.l.Albums, 12, bold: true);
        title.VerticalOptions = LayoutOptions.Center;
        var heading = new Grid
        {
            ColumnSpacing = 6,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { title.At(column: 0) }
        };

        View body;
        if (!this.share.HasPhotoAccess)
        {
            var note = WrappedNote(this.share.PhotoAccess == PhotoAccess.NotDetermined ? this.l.PhotosAskHint : this.l.PhotosDeniedHint);
            body = this.share.PhotoAccess == PhotoAccess.NotDetermined
                ? new VerticalStackLayout { Spacing = 6, Children = { note, Ui.Chip(this.l.AllowPhotos, () => _ = this.share.RequestPhotoAccessAsync(), id: "ShareAllowPhotosCard") } }
                : note;
        }
        else if (this.share.Albums.Count == 0)
            body = WrappedNote(this.share.ReadingAlbums ? this.l.ReadingAlbums : this.l.NoAlbums);
        else
        {
            heading.Children.Add(Ui.Chip(this.l.AllAlbums, this.share.PickAllAlbums, selected: this.share.AllAlbums, symbol: "photo.on.rectangle", id: "ShareAllAlbums").At(column: 1));
            var picked = this.share.PickedAlbums.ToHashSet(StringComparer.Ordinal);
            var list = new VerticalStackLayout { Spacing = 0 };
            foreach (var album in this.share.Albums)
                list.Children.Add(this.AlbumRow(album, picked.Contains(album.Id)));
            body = new ScrollView { Content = list, HeightRequest = Math.Min(this.share.Albums.Count, FilesShown) * FileRowHeight };
        }
        return Ui.Card(new VerticalStackLayout { Spacing = 4, Children = { heading, body } }, new Thickness(10, 8));
    }

    /// <summary>
    /// An album: ticked when it's one of the few picked, its name, and how many it holds. Named for breadcrumbs by what it
    /// is, never by the album.
    /// </summary>
    View AlbumRow(PhotoAlbum album, bool picked)
    {
        var tick = Ui.Symbol(picked ? "checkmark.circle.fill" : "circle", 11, picked ? Ui.Blue : Ui.Tertiary);
        var name = Ui.Label(album.Name, 11);
        name.LineBreakMode = LineBreakMode.TailTruncation;
        var count = Ui.Label(album.Count.ToString("N0", System.Globalization.CultureInfo.CurrentCulture), 10, color: Ui.Tertiary);
        var row = new Border
        {
            StrokeThickness = 0,
            BackgroundColor = Colors.Transparent,
            HeightRequest = FileRowHeight,
            Content = new Grid
            {
                ColumnSpacing = 6,
                ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
                Children = { tick.CenteredVertically().At(column: 0), name.CenteredVertically().At(column: 1), count.CenteredVertically().At(column: 2) }
            }
        }.Pressable(() => this.share.ToggleAlbum(album.Id)).Named("share.album");
        ToolTipProperties.SetText(row, picked ? this.l.AlbumUnpickHint : this.l.AlbumPickHint);
        return row;
    }

    /// <summary>The address as a QR code for a phone's camera, beside the controls while sharing, with which address it is under it.</summary>
    View CodeCard(string url, bool isPublic)
    {
        var code = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            BackgroundColor = Colors.White,
            Padding = 6,
            HorizontalOptions = LayoutOptions.Center,
            Content = QrCode(url, CodeSize)
        };
        var caption = Ui.Label(isPublic ? this.l.ScanPublic : this.l.ScanLocal, 11, color: Ui.Secondary).Centered();
        caption.HorizontalTextAlignment = TextAlignment.Center;
        caption.LineBreakMode = LineBreakMode.WordWrap;
        caption.MaxLines = 2;
        var stack = new VerticalStackLayout { Spacing = 8, VerticalOptions = LayoutOptions.Center, Children = { code, caption } };
        return Ui.Card(stack, new Thickness(10, 10));
    }

    /// <summary>
    /// The address as a QR code filling <paramref name="size"/> points: drawn at three times that in pixels so it's sharp
    /// on any display, with a quiet zone of two modules (the white card round it adds the rest) rather than the renderer's
    /// ten, which left a small code mostly margin.
    /// </summary>
    static QRCodeView QrCode(string url, double size) => new()
    {
        Value = url,
        Size = (int)(size * 3),
        MarginPixels = 2,
        WidthRequest = size,
        HeightRequest = size,
        BackgroundColor = Colors.White
    };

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
            button!.Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(1.2), () => button.SetSymbol(symbol, 11, Ui.Text));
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

    /// <summary>How it's being shared, under its name: or what's wrong, the public link's trouble included.</summary>
    string SharingText() => this.share.Error == null && !this.share.IsBusy && this.share.TunnelState == QuickTunnelState.Failed
        ? this.share.TunnelError ?? this.l.LinkFailed
        : this.StatusText();

    string StatusText()
    {
        if (this.share.Error is { } error)
            return error;
        if (this.share.IsBusy)
            return this.share.IsRunning ? this.l.Stopping : this.l.Starting;
        if (!this.share.IsRunning)
            return this.l.NotSharing;
        var https = this.share.IsHttps ? "HTTPS" : "HTTP";
        return this.share.CanWrite ? this.l.SharingReadWriteFormat(https) : this.l.SharingReadOnlyFormat(https);
    }

    string TunnelText(string? url) => this.share.TunnelState switch
    {
        QuickTunnelState.Connected when url != null => url,
        QuickTunnelState.Connecting => this.l.OpeningLink,
        QuickTunnelState.Reconnecting => this.l.Reconnecting,
        _ => this.share.TunnelError ?? this.l.LinkFailed
    };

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
            button!.Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(1.2), () => button.SetSymbol("doc.on.doc", 11, Ui.Text));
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
        // What sharing does is beside the form already.
        this.log.Show(this.share.IsRunning ? this.l.NobodyYet : this.l.NotSharing);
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
            this.scroll.SizeChanged += (_, _) =>
            {
                // Clear of the scroll bar, so who made a request, at the end of each row, isn't under it: one that's always
                // shown takes its width, and one that floats over the rows (a Mac's) still covers their last few points.
                this.canvas.Margin = new Thickness(0, 0, Math.Max(Ui.Platform?.ScrollBarRoom ?? 0, FloatingScrollBar), 0);
                this.Draw();
            };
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
        who.LineBreakMode = LineBreakMode.MiddleTruncation;
        // A column of its own, as wide as an address through the public link: the rows are made once and filled in as the
        // log scrolls, so a column sized to the first text in it would cut the later ones short.
        var view = new Grid
        {
            HeightRequest = LogRowHeight,
            VerticalOptions = LayoutOptions.Start,
            ColumnSpacing = 6,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(WhoWidth)],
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

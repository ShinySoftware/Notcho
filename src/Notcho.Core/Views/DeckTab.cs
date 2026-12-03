using Microsoft.Maui.Controls.Shapes;
using Shiny.Maui.Controls.Barcodes;
using Notcho.Deck;
using Notcho.Deck.Server;
using Notcho.Services;
using Notcho.Services.Deck;

namespace Notcho.Views;

/// <summary>
/// The deck in the notch: the grid of keys (and dials) fills the tab, and they run right here. A slim bar
/// above it has the folder (with Back), Edit, and the Remote switch with how many phones are connected.
/// With Remote on, a card over the grid holds the QR code and pairing code for a phone. Present turns presentation
/// mode on and off, as set up in Settings ▸ Presentation (the button beside it goes there); while it runs, anything
/// it couldn't do shows under the bar.
/// </summary>
sealed class DeckTab : VerticalStackLayout, ILiveView, IDisposable
{
    /// <summary>Whether the pairing card shows; kept across rebuilds of the tab.</summary>
    static bool showPairing;
    /// <summary>The slot picked in edit mode, waiting for a second tap to move it there.</summary>
    static DeckSlot? picked;

    readonly DeckService deck;
    readonly DeckRemote remote;
    readonly PresentationService presentation;
    readonly AppSettings settings;
    readonly Action rebuild;
    readonly DeckGridView grid;
    readonly Label? countdown;
    readonly Label? pairedNote;

    public DeckTab(DeckService deck, DeckRemote remote, PresentationService presentation, AppSettings settings, Action openSettings, Action rebuild)
    {
        this.deck = deck;
        this.remote = remote;
        this.presentation = presentation;
        this.settings = settings;
        this.rebuild = rebuild;
        this.Spacing = 10;

        var layout = deck.Layout;
        var folder = layout.Folder(deck.NotchFolderId) ?? layout.Root;
        if (!deck.NotchEditing)
            picked = null;
        if (!remote.IsOn)
            showPairing = false;
        // A first phone: the card comes up by itself.
        var cardShows = remote.IsOn && (showPairing || remote.Devices.Count == 0 || remote.PendingPairing != null || remote.Status == DeckServerStatus.Failed);

        this.Children.Add(this.Bar(folder, openSettings));
        if (presentation.IsOn && presentation.Problems.Count > 0)
            this.Children.Add(Wrapped(String.Join(" · ", presentation.Problems), Ui.Orange));

        this.grid = new DeckGridView(deck, folder, Ui.ContentWidth, deck.NotchEditing ? DeckGridMode.Edit : DeckGridMode.Play, picked, this.OnEditTap);
        if (cardShows)
        {
            var card = this.PairingCard(out this.countdown, out this.pairedNote);
            this.Children.Add(new Grid { Children = { this.grid, card } });
        }
        else
        {
            this.Children.Add(this.grid);
        }

        if (deck.NotchEditing)
            this.Children.Add(Ui.Label("Drag a key onto another slot to move it, or tap a key and then where it should go. Hold it over a folder to put it inside. Change what keys do in Settings ▸ Deck.", 11, color: Ui.Secondary).Centered());
        this.Tick();
    }

    View Bar(DeckFolder folder, Action openSettings)
    {
        var left = new HorizontalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center };
        if (!folder.IsRoot)
            left.Children.Add(Ui.SymbolButton("chevron.left", () => this.deck.OpenNotchFolder(folder.ParentId), 13, Ui.Text, "Back", Ui.Raised));
        left.Children.Add(Ui.Caption(folder.IsRoot ? "Deck" : folder.Name));

        var right = new HorizontalStackLayout { Spacing = 6, HorizontalOptions = LayoutOptions.End, VerticalOptions = LayoutOptions.Center };
        if (this.deck.NotchEditing)
        {
            right.Children.Add(Ui.Chip("Settings", openSettings, symbol: "gearshape.fill"));
            right.Children.Add(Ui.Chip("Done", () => this.deck.SetNotchEditing(false), selected: true, tint: Ui.Blue));
        }
        else
        {
            right.Children.Add(Ui.Chip("Edit", () => this.deck.SetNotchEditing(true), symbol: "square.and.pencil"));
            // Presentation mode on and off from the deck; what it does is set up in Settings ▸ Presentation.
            var present = Ui.Chip(this.presentation.IsOn ? "Presenting" : "Present", () => { this.presentation.Toggle(); this.rebuild(); },
                selected: this.presentation.IsOn, tint: Ui.Orange, symbol: this.presentation.IsOn ? "stop.fill" : "play.rectangle.fill");
            ToolTipProperties.SetText(present, this.presentation.IsOn ? "Stop presenting: everything it changed is put back" : "Start presentation mode, as set up in Settings ▸ Presentation");
            right.Children.Add(present);
            right.Children.Add(Ui.SymbolButton("slider.horizontal.3", () =>
            {
                SettingsPage.StartOnPresentation();
                openSettings();
            }, 12, Ui.Secondary, "Set up presentation mode", Ui.Raised, new Thickness(7, 5)));
            // A phone moving the pointer and typing: whoever is here sees which, and can stop it.
            if (this.remote.IsOn && this.remote.Driving is { Count: > 0 } driving)
            {
                var who = driving.Count == 1 ? driving[0].Name : $"{driving.Count} phones";
                right.Children.Add(Ui.Chip($"{who} · Stop", this.remote.StopInput, selected: true, tint: Ui.Orange, symbol: "keyboard"));
            }
            if (this.remote.IsOn)
            {
                var connected = this.remote.ConnectedCount;
                right.Children.Add(Ui.Chip(connected > 0 ? connected.ToString() : "Pair", this.TogglePairing, selected: showPairing, tint: connected > 0 ? Ui.Green : Ui.Text, symbol: "qrcode"));
            }
            right.Children.Add(Ui.Chip("Remote", () => _ = this.remote.ToggleAsync(), selected: this.remote.IsOn, tint: Ui.Green, symbol: "dot.radiowaves.up.forward"));
        }

        var bar = new Grid { ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)] };
        bar.Children.Add(left.At(column: 0));
        bar.Children.Add(right.At(column: 1));
        return bar;
    }

    void TogglePairing()
    {
        showPairing = !showPairing;
        this.rebuild();
    }

    /// <summary>The QR code and code for a phone, an Allow / Deny for one waiting, or why Remote couldn't start.</summary>
    View PairingCard(out Label? countdown, out Label? pairedNote)
    {
        countdown = null;
        pairedNote = null;
        var body = new VerticalStackLayout { Spacing = 8, VerticalOptions = LayoutOptions.Center };

        if (this.remote.Status == DeckServerStatus.Failed)
        {
            body.Children.Add(Ui.Label("Remote couldn't start", 15, bold: true));
            body.Children.Add(Wrapped(this.remote.Error ?? "Something went wrong.", Ui.Secondary));
            body.Children.Add(Ui.Chip("Try again", () => _ = this.remote.TurnOnAsync(), tint: Ui.Blue));
            return Card(body, null);
        }

        if (this.remote.PendingPairing is { } name)
        {
            body.Children.Add(Ui.Label($"{name} wants to use the deck", 15, bold: true));
            body.Children.Add(Wrapped("It gave the right code. Allow it?", Ui.Secondary));
            body.Children.Add(new HorizontalStackLayout
            {
                Spacing = 8,
                Children =
                {
                    Ui.Chip("Allow", () => this.remote.Approve(true), selected: true, tint: Ui.Green),
                    Ui.Chip("Deny", () => this.remote.Approve(false), tint: Ui.Red)
                }
            });
            return Card(body, null);
        }

        var url = this.remote.Url;
        body.Children.Add(Ui.Label("Use this deck on your phone", 15, bold: true));
        body.Children.Add(Wrapped(url == null
            ? "No local network found. Connect this computer to Wi-Fi or Ethernet."
            : "Scan with the phone's camera, or open the address on a phone on the same Wi-Fi and enter the code.", Ui.Secondary));
        if (url != null)
            body.Children.Add(Ui.Label(url.TrimEnd('/'), 13, bold: true, color: Ui.Teal));
        if (this.remote.IsHttps && this.remote.CertificateUrl is { } certificate)
            body.Children.Add(Wrapped($"Phones warn until they trust this computer. Get its certificate on the phone at {certificate.Replace("http://", "")} (steps in Settings ▸ Deck).", Ui.Orange));
        if (this.remote.PairingCode is { } code)
            body.Children.Add(Ui.Label($"{code[..3]} {code[3..]}", 26, bold: true));
        countdown = Ui.Label("", 11, color: Ui.Tertiary);
        body.Children.Add(countdown);
        pairedNote = Ui.Label("", 12, bold: true, color: Ui.Green);
        body.Children.Add(pairedNote);
        if (!DeckRemote.HasWebApp)
            body.Children.Add(Wrapped("This build of Notcho has no phone app in it.", Ui.Red));
        body.Children.Add(new HorizontalStackLayout
        {
            Spacing = 8,
            Children =
            {
                Ui.Chip("New code", this.remote.NewCode, symbol: "arrow.counterclockwise"),
                Ui.Chip("Hide", this.TogglePairing)
            }
        });

        View? qr = this.remote.PairingUrl is { } pairing
            ? new QRCodeView { Value = pairing, Size = 150, WidthRequest = 150, HeightRequest = 150, BackgroundColor = Colors.White, VerticalOptions = LayoutOptions.Center }
            : null;
        return Card(body, qr);
    }

    static Label Wrapped(string text, Color color)
    {
        var label = Ui.Label(text, 12, color: color);
        label.MaxLines = 3;
        label.LineBreakMode = LineBreakMode.WordWrap;
        return label;
    }

    static View Card(View body, View? qr)
    {
        var row = new Grid
        {
            ColumnSpacing = 16,
            ColumnDefinitions = qr == null ? [new ColumnDefinition(GridLength.Star)] : [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)]
        };
        if (qr != null)
        {
            var frame = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = 10 }, BackgroundColor = Colors.White, Padding = 8, Content = qr, VerticalOptions = LayoutOptions.Center };
            row.Children.Add(frame.At(column: 0));
        }
        row.Children.Add(body.At(column: qr == null ? 0 : 1));

        var card = Ui.Card(row, new Thickness(16, 14), Ui.Surface.WithAlpha(0.97f), 18);
        card.VerticalOptions = LayoutOptions.Center;
        card.Margin = new Thickness(24, 0);
        card.Stroke = Ui.Separator;
        card.StrokeThickness = 1;
        return card;
    }

    /// <summary>Edit mode: the first tap picks a key, the second moves it there (or swaps).</summary>
    void OnEditTap(DeckSlot slot)
    {
        if (picked is { } from && from != slot)
        {
            picked = null;
            var moved = DeckLayoutEditor.Move(this.deck.Layout, from, slot);
            if (!ReferenceEquals(moved, this.deck.Layout))
            {
                this.deck.Save(moved);
                return;
            }
            this.rebuild();
            return;
        }

        var key = DeckLayoutEditor.KeyAt(this.deck.Layout, slot);
        picked = picked == slot || key == null ? null : slot;
        this.rebuild();
    }

    public void Tick()
    {
        // While the tab shows, the deck is read every second: a timer's countdown, a track's position.
        this.deck.Refresh();
        if (this.countdown != null)
        {
            var left = this.remote.PairingExpiresAt - DateTimeOffset.UtcNow;
            this.countdown.Text = left > TimeSpan.Zero ? $"New code in {(int)left.TotalMinutes}:{left.Seconds:00}" : "";
        }
        if (this.pairedNote != null)
        {
            var recent = this.remote.LastPaired is { } last && DateTimeOffset.UtcNow - last.At < TimeSpan.FromSeconds(8);
            this.pairedNote.Text = recent ? $"{this.remote.LastPaired!.Value.Name} paired" : "";
        }
    }

    public void Dispose() => this.grid.Dispose();
}

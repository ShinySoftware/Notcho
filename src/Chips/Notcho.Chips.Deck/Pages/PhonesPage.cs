using Shiny.Maui.Controls.Barcodes;
using Notcho.Chips;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using CustomCell = Shiny.Maui.Controls.Cells.CustomCell;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// Settings ▸ Paired Devices: Web pairing, for every feature's phone page. Pairing a phone (the QR code and code, Ask first, Allow /
/// Deny), then each phone paired, with what it's allowed (<see cref="IWebGrant"/>) and Remove. Phones pair with the
/// Deck's server, which serves the pages, so the pairing section turns it on when it's off.
/// </summary>
sealed class PhonesPage : ChipSettingsPage
{
    public const string PageId = "Phones";

    /// <summary>The pairing QR code's side: big enough for a phone's camera to catch from across the desk.</summary>
    const int QrSize = 220;

    readonly IWebPairing pairing;
    readonly PhonesPageLocalized l;
    SettingsPageHost page = null!;
    IDispatcherTimer? clock;
    Label? countdown;

    public PhonesPage(IWebPairing pairing, PhonesPageLocalized l)
    {
        this.pairing = pairing;
        this.l = l;
    }

    public override string Id => PageId;
    public override string Title => this.l.Phones;
    public override string Keywords => this.l.Keywords;
    public override string? Description => this.l.Description;
    public override SettingsGroup Group => SettingsGroup.Deck;
    public override bool ShowsInPanel => false;
    public override string? Symbol => "iphone";
    public override int Order => 11;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.page = page;
        sections.Add(this.PairSection());
        sections.Add(this.PhonesSection());
    }

    public override void Appearing(SettingsPageHost page)
    {
        this.pairing.Changed += this.OnChanged;
        // The code's countdown, each second; a new code redraws the page through Changed.
        this.clock = page.Dispatcher.CreateTimer();
        this.clock.Interval = TimeSpan.FromSeconds(1);
        this.clock.Tick += (_, _) => this.ShowCountdown();
        this.clock.Start();
    }

    public override void Disappearing()
    {
        this.pairing.Changed -= this.OnChanged;
        this.clock?.Stop();
        this.clock = null;
    }

    void OnChanged(object? sender, EventArgs e) => this.page.RebuildPage();

    void ShowCountdown()
    {
        if (this.countdown == null)
            return;
        var left = this.pairing.CodeExpiresAt - DateTimeOffset.UtcNow;
        this.countdown.Text = left > TimeSpan.Zero ? this.l.NewCodeInFormat((int)left.TotalMinutes, left.Seconds.ToString("00")) : "";
    }

    /// <summary>The QR code and code while phones can pair, with Ask first and a waiting phone's Allow / Deny; a way to turn it on otherwise.</summary>
    TableSection PairSection()
    {
        var section = Section(this.l.PairTitle, this.l.PairFooter);
        this.countdown = null;
        if (!this.pairing.IsOn)
        {
            section.Cells.Add(new LabelCell { Title = this.l.NotOn, IsSelectable = false, TitleColor = Ui.Secondary });
            section.Cells.Add(Button(this.l.TurnOn, () => _ = this.pairing.TurnOnAsync()));
        }
        else if (this.pairing.Pending is { } waiting)
        {
            section.Cells.Add(new LabelCell { Title = this.l.WantsToPairFormat(waiting), IsSelectable = false });
            section.Cells.Add(Button(this.l.Allow, () => this.pairing.Approve(true)));
            var deny = Button(this.l.Deny, () => this.pairing.Approve(false));
            deny.ButtonTextColor = Ui.Red;
            section.Cells.Add(deny);
        }
        else if (this.pairing.Code is { } code)
        {
            this.countdown = Ui.Label("", 12, color: Ui.Secondary);
            this.ShowCountdown();
            var words = new VerticalStackLayout
            {
                Spacing = 6,
                VerticalOptions = LayoutOptions.Center,
                Children =
                {
                    Ui.Label(this.l.ScanOrType, 13, color: Ui.Secondary),
                    Ui.Label($"{code[..3]} {code[3..]}", 30, bold: true),
                    this.countdown
                }
            };
            // As wide as a cell's content, so it starts under the titles rather than being pushed to the cell's end.
            var row = new HorizontalStackLayout { Spacing = 20, Padding = new Thickness(0, 8), WidthRequest = SettingsKit.CellContentWidth, Children = { words } };
            if (this.pairing.PairingUrl is { } url)
                row.Children.Insert(0, new QRCodeView { Value = url, Size = QrSize, WidthRequest = QrSize, HeightRequest = QrSize, BackgroundColor = Colors.White });
            section.Cells.Add(new CustomCell { CustomContent = row, IsSelectable = false });
            section.Cells.Add(Button(this.l.NewCode, this.pairing.NewCode));
        }
        section.Cells.Add(Switch(this.l.AskFirst, "hand.raised.fill", Ui.Orange, this.pairing.AskFirst, on => this.pairing.AskFirst = on));
        return section;
    }

    /// <summary>Each phone, connected first, with a switch for each grant and Remove; and Remove every phone.</summary>
    TableSection PhonesSection()
    {
        var phones = this.pairing.Phones;
        var section = Section(this.l.PairedTitle, phones.Count == 0 ? this.l.NoPhones : this.l.PairedFooter);
        var grants = this.pairing.Grants;
        foreach (var phone in phones.OrderByDescending(p => this.pairing.IsConnected(p.Id)).ThenByDescending(p => p.LastSeen))
        {
            var connected = this.pairing.IsConnected(phone.Id);
            section.Cells.Add(new LabelCell
            {
                Title = phone.Name,
                Description = connected
                    ? this.l.ConnectedPairedFormat(phone.PairedAt.ToLocalTime().ToString("d"))
                    : this.l.LastUsedPairedFormat(phone.LastSeen.ToLocalTime().ToString("g"), phone.PairedAt.ToLocalTime().ToString("d")),
                IconSource = Ui.SymbolSource("iphone", 16, connected ? Ui.Green : Ui.Secondary),
                IsSelectable = false
            });
            foreach (var grant in grants)
            {
                var cell = Switch(grant.Name, grant.Symbol, Ui.Blue, this.pairing.IsAllowed(phone.Id, grant.Id), on => this.pairing.Allow(phone.Id, grant.Id, on));
                cell.Description = grant.Description;
                section.Cells.Add(cell);
            }
            var remove = Button(this.l.RemoveFormat(phone.Name), () => this.pairing.Remove(phone.Id));
            remove.ButtonTextColor = Ui.Red;
            section.Cells.Add(remove);
        }
        if (phones.Count > 1)
        {
            var all = Button(this.l.RemoveEvery, this.pairing.RemoveAll);
            all.ButtonTextColor = Ui.Red;
            section.Cells.Add(all);
        }
        return section;
    }
}

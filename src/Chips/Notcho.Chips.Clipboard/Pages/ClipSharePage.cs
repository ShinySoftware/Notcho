using System.Globalization;
using Notcho.Chips;
using Notcho.ClipShare;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using CustomCell = Shiny.Maui.Controls.Cells.CustomCell;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// Clipboard sharing: on or off, the name the others see, pairing (a code shown here, or one typed for a Notcho nearby)
/// and the Notchos paired with. Built again when what it lists changes; codes being typed survive that.
/// </summary>
sealed class ClipSharePage : ChipSettingsPage
{
    readonly ClipShareSettings settings;
    readonly ClipShareService share;
    readonly ClipSharePageLocalized l;
    readonly Dictionary<string, string> typed = [];
    SettingsPageHost? page;
    string? shown;
    string? message;
    bool pairing;

    public ClipSharePage(ClipShareSettings settings, ClipShareService share, ClipSharePageLocalized l)
    {
        this.settings = settings;
        this.share = share;
        this.l = l;
    }

    public override string Id => "ClipShare";
    public override string Title => this.l.CategoryClipShare;
    public override string Keywords => this.l.Keywords;
    public override int Order => 175;
    public override bool IsShown => this.share.IsSupported;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.page = page;
        this.shown = this.Signature();
        sections.Add(this.ShareSection());
        if (!this.share.IsOn)
            return;
        sections.Add(this.PairSection());
        sections.Add(this.PairedSection());
    }

    public override void Appearing(SettingsPageHost page)
    {
        this.page = page;
        this.share.Changed += this.OnChanged;
    }

    public override void Disappearing()
    {
        this.share.Changed -= this.OnChanged;
        // A code nobody's looking at shouldn't stay usable.
        this.share.EndPairing();
        this.message = null;
    }

    /// <summary>Built again only when what's listed changed, not for every record the browser sees again.</summary>
    void OnChanged(object? sender, EventArgs e)
    {
        var now = this.Signature();
        if (now == this.shown)
            return;
        this.shown = now;
        this.page?.RebuildPage();
    }

    string Signature() => String.Join(";",
        this.share.IsOn, this.share.Error, this.share.AdvertisedName, this.share.PairingCode, this.pairing, this.message,
        String.Join(",", this.share.Unpaired.Select(p => $"{p.Key}:{p.Compatible}")),
        String.Join(",", this.share.Paired.Select(p => $"{p.Fingerprint}:{p.Name}:{this.share.IsOnline(p.Fingerprint)}")));

    TableSection ShareSection()
    {
        var section = Section(this.l.CategoryClipShare, this.l.ClipShareFooter);
        section.Cells.Add(Switch(this.l.ClipShareOn, "doc.on.clipboard", Ui.Blue, this.settings.ClipShareEnabled, on => this.settings.ClipShareEnabled = on).Tour("clipshare.switch"));
        section.Cells.Add(DebouncedEntry(this.l.ClipShareName, this.settings.ClipShareName, ClipShareService.ComputerName, name => this.settings.ClipShareName = name.Trim()));
        section.Cells.Add(new LabelCell
        {
            Title = this.Status(),
            IconSource = Ui.SymbolSource("dot.radiowaves.left.and.right", 16, Ui.Secondary),
            IsSelectable = false
        });
        return section;
    }

    string Status()
    {
        if (!this.settings.ClipShareEnabled)
            return this.l.ClipShareStatusOff;
        if (this.share.Error is { } error)
            return this.l.ClipShareStatusErrorFormat(error);
        if (!this.share.IsOn)
            return this.l.ClipShareStatusStarting;
        return this.l.ClipShareStatusOnFormat(this.share.AdvertisedName ?? this.share.Name);
    }

    /// <summary>The code shown here, or the button that shows one; then the Notchos nearby, each with room for its code.</summary>
    TableSection PairSection()
    {
        var section = Section(this.l.ClipSharePairSection, this.l.ClipSharePairFooter);
        if (this.share.PairingCode is { } code)
        {
            section.Cells.Add(new CustomCell
            {
                Title = this.l.ClipShareCodeHint,
                IconSource = Ui.SymbolSource("number", 16, Ui.Orange),
                IsSelectable = false,
                CustomContent = Ui.Label($"{code[..3]} {code[3..]}", 22, bold: true)
            });
            section.Cells.Add(Button(this.l.ClipShareStopPairing, this.share.EndPairing));
        }
        else
        {
            section.Cells.Add(Button(this.l.ClipShareShowCode, this.share.BeginPairing));
        }

        if (this.message is { } message)
            section.Cells.Add(new LabelCell { Title = message, TitleColor = Ui.Secondary, IsSelectable = false });

        var nearby = this.share.Unpaired;
        if (nearby.Count == 0)
        {
            section.Cells.Add(new LabelCell { Title = this.l.ClipShareNoneNearby, TitleColor = Ui.Secondary, IsSelectable = false });
            return section;
        }
        foreach (var peer in nearby)
            section.Cells.Add(this.NearbyCell(peer));
        return section;
    }

    CustomCell NearbyCell(ClipPeer peer)
    {
        var cell = new CustomCell
        {
            Title = peer.Name,
            Description = peer.Compatible ? "" : this.l.ClipShareNeedsNewer,
            IconSource = Ui.SymbolSource(Symbol(peer.Os), 16, peer.Compatible ? Ui.Blue : Ui.Tertiary),
            IsSelectable = false
        };
        if (!peer.Compatible)
            return cell;

        var entry = new Entry
        {
            Placeholder = this.l.ClipShareCodePlaceholder,
            Text = this.typed.GetValueOrDefault(peer.Fingerprint, ""),
            Keyboard = Keyboard.Numeric,
            MaxLength = 7,
            WidthRequest = 90,
            FontSize = 13,
            VerticalOptions = LayoutOptions.Center,
            IsEnabled = !this.pairing
        };
        entry.TextChanged += (_, e) => this.typed[peer.Fingerprint] = e.NewTextValue ?? "";
        var pair = new Button
        {
            Text = this.pairing ? this.l.ClipSharePairing : this.l.ClipSharePair,
            FontSize = 12,
            Padding = new Thickness(10, 2),
            VerticalOptions = LayoutOptions.Center,
            IsEnabled = !this.pairing
        };
        pair.Clicked += async (_, _) => await this.PairAsync(peer, entry.Text ?? "");
        entry.Completed += async (_, _) => await this.PairAsync(peer, entry.Text ?? "");
        cell.CustomContent = new HorizontalStackLayout { Spacing = 6, Children = { entry, pair } };
        return cell;
    }

    async Task PairAsync(ClipPeer peer, string code)
    {
        if (this.pairing)
            return;
        this.pairing = true;
        this.message = null;
        this.OnChanged(this, EventArgs.Empty);
        var reason = await this.share.PairAsync(peer, code);
        this.pairing = false;
        if (reason == null)
            this.typed.Remove(peer.Fingerprint);
        this.message = reason switch
        {
            null => this.l.ClipSharePairedFormat(peer.Name),
            ClipReasons.WrongCode => this.l.ClipShareWrongCode,
            ClipReasons.NotPairing => this.l.ClipShareNotPairingFormat(peer.Name),
            ClipReasons.Unreachable => this.l.ClipShareUnreachableFormat(peer.Name),
            ClipReasons.Busy => this.l.ClipShareBusy,
            _ => this.l.ClipShareFailed
        };
        this.OnChanged(this, EventArgs.Empty);
    }

    TableSection PairedSection()
    {
        var section = Section(this.l.ClipSharePairedSection, this.l.ClipSharePairedFooter);
        var paired = this.share.Paired;
        if (paired.Count == 0)
        {
            section.Cells.Add(new LabelCell { Title = this.l.ClipShareNonePaired, TitleColor = Ui.Secondary, IsSelectable = false });
            return section;
        }
        foreach (var machine in paired)
        {
            var online = this.share.IsOnline(machine.Fingerprint);
            var since = machine.Paired.ToLocalTime().ToString("d", CultureInfo.CurrentCulture);
            section.Cells.Add(new CustomCell
            {
                Title = machine.Name,
                Description = online ? this.l.ClipShareOnline : this.l.ClipShareOfflineFormat(since),
                IconSource = Ui.SymbolSource("checkmark.seal.fill", 16, online ? Ui.Green : Ui.Tertiary),
                IsSelectable = false,
                CustomContent = this.RemoveButton(machine.Fingerprint)
            });
        }
        return section;
    }

    Button RemoveButton(string fingerprint)
    {
        var button = new Button { Text = this.l.ClipShareRemove, FontSize = 12, Padding = new Thickness(10, 2), VerticalOptions = LayoutOptions.Center };
        button.Clicked += (_, _) => this.share.Unpair(fingerprint);
        return button;
    }

    static string Symbol(string? os) => os switch
    {
        "macos" => "laptopcomputer",
        "windows" or "linux" => "desktopcomputer",
        _ => "display"
    };
}

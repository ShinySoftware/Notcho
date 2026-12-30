using Shiny.Net.Discovery;
using System.Security.Cryptography.X509Certificates;
using Notcho.Pages;
using Notcho.Services;
using Notcho.Services.Deck;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// The Deck: keys and dials on the notch and on phones (Remote), edited in Settings ▸ Deck. Every chip's keys come to it
/// through <see cref="IDeckActionSource"/>; it brings sound and brightness, light or dark mode and locking the screen, the
/// slide keys, opening a tab, several at once and your own. In presentation mode, Remote, the slide keys and phones' mouse and keyboard.
/// </summary>
public sealed class DeckChip : NotchoChip
{
    public override string Id => "deck";

    public override void Configure(ChipBuilder chip)
    {
        // Presentation mode's switch is on its tab.
        chip.Requires("presentation");
        chip.Services.AddDeckChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        // mDNS: Bonjour on macOS; a managed responder on UDP 5353 on Windows and Linux. One for every chip that uses it.
        if (chip.Services.All(d => d.ServiceType != typeof(Shiny.Net.Discovery.IMdnsManager)))
            chip.Services.AddMdns();
        chip.Settings<DeckSettings>();
        chip.GuideStep(DeckGuide.Paired, GuideGoals.Phone, s => s
            .Setup()
            .Order(0)
            .Title<DeckChipLocalized>(l => l.GuidePair)
            .Detail<DeckChipLocalized>(l => l.GuidePairDetail)
            .AvailableWhen(sp => sp.GetServices<IWebPairing>().Any())
            .DoneWhen(sp => sp.GetServices<IWebPairing>().FirstOrDefault()?.Phones.Count > 0)
            .DoItOpens<DeckChipLocalized>(l => l.GuideOpenDeck, "Deck")
            .ShowMe("deck"));
        chip.GuideStep(DeckGuide.PressedOnPhone, GuideGoals.Phone, s => s
            .Order(1)
            .Title<DeckChipLocalized>(l => l.GuidePress)
            .Detail<DeckChipLocalized>(l => l.GuidePressDetail)
            .AvailableWhen(sp => sp.GetServices<IWebPairing>().Any()));
        // One certificate for everything Notcho serves: Share asks for it too.
        chip.Services.AddSingleton<IComputerCertificate, DeckComputerCertificate>();
        // The paired phones belong to this computer: never in a backup or a restore, as their list (DeckDevices) isn't.
        chip.Services.AddSingleton(new LocalSecret(DeckSecrets.TokenHashesKey));
        // The certificate phones trust: restored only where there's none, so phones paired here keep trusting it.
        chip.Services.AddSingleton(new PairingIdentity("DeckCertificate"));
        chip.Tab((sp, host) =>
        {
            return new DeckTab(sp.GetRequiredService<DeckService>(), sp.GetRequiredService<DeckRemote>(), sp.GetRequiredService<IPresentationMode>(), sp.GetRequiredService<DeckSettings>(),
                host.OpenSettings, () => host.OpenTab("Presentation"), host.Rebuild, sp.GetRequiredService<DeckTabLocalized>());
        }, t =>
        {
            t.Id = "Deck";
            t.Symbol = "square.grid.2x2.fill";
            t.Name = sp => sp.GetRequiredService<DeckChipLocalized>().Deck;
            t.Keywords = sp => sp.GetRequiredService<DeckChipLocalized>().DeckKeywords;
            t.About = sp => sp.GetRequiredService<DeckChipLocalized>().DeckAbout;
            t.Group = TabGroup.Now;
            t.GroupOrder = 1;
            t.StripByDefault = 1;
            t.CanBeWidget = false;
            // Presentation mode's card.
            t.RebuildOn<IPresentationMode>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
        });
        chip.SettingsPage<DeckPage>();
        // Light or dark mode and locking the screen, beside sound and brightness.
        chip.DeckActions<SystemDeckActions>();
        // Every action in the catalogue as the Assistant's: found with list_actions, run with run_action where writing's allowed.
        chip.AiTools<DeckAiTools>();
        // Web pairing: the phones paired for every feature's phone page, and what each may do.
        chip.SettingsPage<PhonesPage>();
        chip.WebGrant<InputGrant>();
        chip.Tour("deck", 1, t =>
        {
            t.Named<DeckChipLocalized>(l => l.TourName);
            t.Step("deck.tab", s => s.OnTab("Deck").Title<DeckChipLocalized>(l => l.Deck).Text<DeckChipLocalized>(l => l.TourDeck).Placement(Shiny.Maui.Controls.TooltipPlacement.Bottom));
            t.Step("deck.pair", s => s.OnTab("Deck").Otherwise("deck.remote").Title<DeckChipLocalized>(l => l.TourPairTitle).Text<DeckChipLocalized>(l => l.TourPair).Highlight(Shiny.Maui.Controls.WalkthroughHighlight.RoundedRectangle));
        });
        chip.Notch<DeckNotch>();
        chip.Item<DeckRemoteItem>();
        chip.PresentationStep<RemotePresentationStep>();
        chip.PresentationStep<SlideKeysPresentationStep>();
        chip.PresentationStep<PhoneInputPresentationStep>();
        // The phone app's Deck, Remote and Gamepad pages: the deck, their settings and permissions are the Deck's, so their
        // modules are too.
        chip.DeckPage<KeysModule>();
        chip.DeckPage<InputModule>();
        chip.DeckPage<GamepadModule>();
        chip.Services.AddSingleton<RemoteAtLaunch>();
        chip.Lifecycle<RemoteAtLaunch>();
        chip.UpdateBlocker<DeckUpdateBlocker>();
    }
}

/// <summary>
/// Remote turned on at launch, when Settings asks: once every chip has started, so the server serves the phone page modules
/// of all the chips that are running (theirs are read as it starts), not just those that started before the Deck.
/// </summary>
sealed class RemoteAtLaunch(DeckRemote remote, IChipHost chips) : IChipLifecycle
{
    public Task StartAsync(CancellationToken ct)
    {
        chips.Started += this.OnStarted;
        return Task.CompletedTask;
    }

    void OnStarted(object? sender, EventArgs e)
    {
        chips.Started -= this.OnStarted;
        remote.StartIfAskedAtLaunch();
    }
}

/// <summary>Remote's certificate, made the first time it's asked for.</summary>
sealed class DeckComputerCertificate(DeckRemote remote) : IComputerCertificate
{
    public X509Certificate2? Ensure() => remote.EnsureCertificate();
}

/// <summary>
/// The layout changing builds the tab again, and closes the panel unless the deck's being edited in it. A phone wanting to
/// pair opens the deck, so the Allow / Deny can be answered; both hold the panel open. Keys show a timer's countdown and a
/// track's position, and the pairing code counts down, every second.
/// </summary>
sealed class DeckNotch(DeckService deck, DeckRemote remote) : NotchBehaviour
{
    public override void Attach(INotch notch)
    {
        this.On(h => deck.LayoutChanged += h, h => deck.LayoutChanged -= h, () =>
        {
            notch.Rebuild("Deck");
            if (!deck.NotchEditing)
                notch.CloseSoon();
        });
        this.On(h => remote.Changed += h, h => remote.Changed -= h, () =>
        {
            if (remote.PendingPairing != null && !notch.IsShowing("Deck"))
                notch.Open("Deck");
            else
                notch.Rebuild("Deck");
        });
    }

    public override bool HoldsOpen(INotch notch) => deck.NotchEditing || remote.PendingPairing != null;

    public override bool NeedsSeconds(INotch notch) => notch.IsShowing("Deck");
}

/// <summary>The deck listening for phones: always shown while it is, whatever's turned on; green once one is connected.</summary>
sealed class DeckRemoteItem : NotchItem
{
    readonly DeckRemote remote;
    readonly DeckChipLocalized l;

    public DeckRemoteItem(DeckRemote remote, DeckChipLocalized l)
    {
        this.remote = remote;
        this.l = l;
        remote.Changed += (_, _) => this.RaiseChanged();
    }

    public override string Id => "DeckRemote";
    public override string Name => this.l.Remote;
    public override string Symbol => "dot.radiowaves.up.forward";
    public override Color Color => Ui.Green;
    public override string Tab => "Deck";
    public override bool AlwaysInPeek => true;
    public override int PeekOrder => 130;
    public override bool PlateBadge => true;
    public override int PlateBadgeOrder => 2;

    int? Phones => this.remote.IsOn ? this.remote.ConnectedCount : null;

    public override string Key => this.Phones?.ToString() ?? "";

    public override PeekPart? Peek(PeekKit kit)
        => this.Phones is { } phones ? PeekKit.GlyphPart(this.Symbol, phones > 0 ? Ui.Green : Ui.Secondary) : null;

    public override View? Plate(PlateKit kit)
    {
        if (this.Phones is not { } phones)
            return null;
        return kit.Tile(this, kit.Row(kit.Symbol(this.Symbol, phones > 0 ? Ui.Green : Ui.Secondary), kit.Lines(kit.Main(phones.ToString()), kit.Sub(this.l.Remote))));
    }
}

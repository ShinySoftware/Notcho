using Shiny;
using Shiny.Net.Discovery;
using Notcho.Pages;
using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// Clipboard: what you've copied, as cards to copy again or pin, and shared with paired Notchos nearby (text and
/// images, with its page in Settings).
/// </summary>
public sealed class ClipboardChip : NotchoChip
{
    public override string Id => "clipboard";

    public override void Configure(ChipBuilder chip)
    {
        chip.Requires(ClipboardLibrary.ChipId);
        chip.Services.AddClipboardChipServices();
        // Shared with Drop: computers paired for clipboard sharing know this one by it. Restored only where there's none.
        chip.Services.AddSingleton(new PairingIdentity("DropIdentity"));
        // mDNS: Bonjour on macOS; a managed responder on UDP 5353 on Windows and Linux. One for every chip that uses it.
        if (chip.Services.All(d => d.ServiceType != typeof(IMdnsManager)))
            chip.Services.AddMdns();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<ClipShareSettings>();
        chip.SettingsPage<ClipSharePage>();
        chip.Tour("clipboard", 1, t =>
        {
            t.Trigger = TourTrigger.FirstTabOpen("Clipboard");
            t.Named<ClipboardChipLocalized>(l => l.TourName);
            t.Step("clipboard.tab", s => s.Title<ClipboardChipLocalized>(l => l.Clipboard).Text<ClipboardChipLocalized>(l => l.TourClipboard).Placement(Shiny.Maui.Controls.TooltipPlacement.Bottom));
            t.Step("clipshare.switch", s => s
                .Title<ClipboardChipLocalized>(l => l.TourSharingTitle)
                .Text<ClipboardChipLocalized>(l => l.TourSharing)
                .Prepare((tour, ct) => tour.OpenSettingsAsync("ClipShare", ct)));
        });
        chip.Tour("whats-new", 1, t =>
        {
            t.Trigger = TourTrigger.WhatsNew;
            t.Step("clipshare.switch", s => s
                .Since("5.1")
                .Title<ClipboardChipLocalized>(l => l.TourSharingTitle)
                .Text<ClipboardChipLocalized>(l => l.TourSharing)
                .Prepare((tour, ct) => tour.OpenSettingsAsync("ClipShare", ct)));
        });
        chip.Services.AddSingleton<ClipShareStart>();
        chip.Lifecycle<ClipShareStart>();
        chip.Tab<ClipboardTab>(t =>
        {
            t.Id = "Clipboard";
            t.Symbol = "doc.on.clipboard";
            t.Name = sp => sp.GetRequiredService<ClipboardChipLocalized>().Clipboard;
            t.Keywords = sp => sp.GetRequiredService<ClipboardChipLocalized>().ClipboardKeywords;
            t.Group = TabGroup.Files;
            t.GroupOrder = 2;
            t.RebuildOn<ClipboardService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
        });
    }
}

/// <summary>Clipboard sharing listening for paired Notchos, from launch.</summary>
sealed class ClipShareStart(ClipShareService share) : IChipLifecycle
{
    public Task StartAsync(CancellationToken ct)
    {
        share.Start();
        return Task.CompletedTask;
    }
}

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
        // mDNS: Bonjour on macOS; a managed responder on UDP 5353 on Windows and Linux. One for every chip that uses it.
        if (chip.Services.All(d => d.ServiceType != typeof(IMdnsManager)))
            chip.Services.AddMdns();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<ClipShareSettings>();
        chip.SettingsPage<ClipSharePage>();
        chip.Services.AddSingleton<ClipShareStart>();
        chip.Lifecycle<ClipShareStart>();
        chip.Tab<ClipboardTab>(t =>
        {
            t.Id = "Clipboard";
            t.Symbol = "doc.on.clipboard";
            t.Name = sp => sp.GetRequiredService<ClipboardChipLocalized>().Clipboard;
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

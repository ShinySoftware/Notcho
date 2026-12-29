using Shiny;
using Notcho.Pages;
using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// Clipboard: what you've copied, as cards to copy again or pin, and shared with the computers paired through Notcho
/// pairing (text and images, with a switch per computer in Settings ▸ Computers); and the
/// person's snippets, copied or pasted from the tab or a deck key, and swapped in for their abbreviations as they're
/// typed where the head can watch typing (macOS, Windows).
/// </summary>
public sealed class ClipboardChip : NotchoChip
{
    public override string Id => "clipboard";

    public override void Configure(ChipBuilder chip)
    {
        chip.Requires(ClipboardLibrary.ChipId);
        chip.Requires(ComputersLibrary.ChipId);
        chip.Services.AddClipboardChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        // Sharing is a feature of Notcho pairing: a switch per computer, and the channel copies arrive on.
        chip.NotchoFeature<ClipboardFeature>();
        chip.NotchoChannel<ClipboardChannel>();
        chip.Settings<ClipShareSettings>();
        chip.GuideStep(ClipboardGuide.CopiedAgain, GuideGoals.Files, s => s
            .Order(1)
            .Title<ClipboardChipLocalized>(l => l.GuideAgain)
            .Detail<ClipboardChipLocalized>(l => l.GuideAgainDetail)
            .DoItOpens<ClipboardChipLocalized>(l => l.GuideOpenClipboard, "Clipboard")
            .ShowMe("clipboard"));
        chip.SettingsPage<SnippetsPage>();
        chip.Tour("clipboard", 1, t =>
        {
            t.Named<ClipboardChipLocalized>(l => l.TourName);
            t.Step("clipboard.tab", s => s.OnTab("Clipboard").Title<ClipboardChipLocalized>(l => l.Clipboard).Text<ClipboardChipLocalized>(l => l.TourClipboard).Placement(Shiny.Maui.Controls.TooltipPlacement.Bottom));
            t.Step(ComputersLibrary.OnTour, s => s
                .Title<ClipboardChipLocalized>(l => l.TourSharingTitle)
                .Text<ClipboardChipLocalized>(l => l.TourSharing)
                .Prepare((tour, ct) => tour.OpenSettingsAsync(ComputersLibrary.PageId, ct)));
        });
        chip.Tour("whats-new", 1, t =>
        {
            t.Trigger = TourTrigger.WhatsNew;
            t.Step(ComputersLibrary.OnTour, s => s
                .Since("5.1")
                .Title<ClipboardChipLocalized>(l => l.TourSharingTitle)
                .Text<ClipboardChipLocalized>(l => l.TourSharing)
                .Prepare((tour, ct) => tour.OpenSettingsAsync(ComputersLibrary.PageId, ct)));
        });
        chip.Services.AddSingleton<ClipShareStart>();
        chip.Lifecycle<ClipShareStart>();
        // Snippets: text expansion from launch, and a deck key.
        chip.Lifecycle<SnippetService>();
        chip.DeckActions<SnippetDeckActions>();
        // The Assistant reads what was copied (text only, never what a password manager hid) and copies for the person.
        chip.AiTools<ClipboardAiTools>();
        chip.Tab<ClipboardTab>(t =>
        {
            t.Id = "Clipboard";
            t.Symbol = "doc.on.clipboard";
            t.Name = sp => sp.GetRequiredService<ClipboardChipLocalized>().Clipboard;
            t.Keywords = sp => sp.GetRequiredService<ClipboardChipLocalized>().ClipboardKeywords;
            t.About = sp => sp.GetRequiredService<ClipboardChipLocalized>().ClipboardAbout;
            t.Group = TabGroup.Files;
            t.GroupOrder = 2;
            t.RebuildOn<ClipboardService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
            t.RebuildOn<SnippetService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
        });
    }
}

/// <summary>Clipboard sharing following what's copied, from launch, with its old pairings taken into Notcho pairing.</summary>
sealed class ClipShareStart(ClipShareService share) : IChipLifecycle
{
    public Task StartAsync(CancellationToken ct)
    {
        share.Start();
        return Task.CompletedTask;
    }
}

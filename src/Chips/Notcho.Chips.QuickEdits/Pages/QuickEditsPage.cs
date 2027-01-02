using Notcho.Chips;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>Settings ▸ Quick edits: what it does, and its key.</summary>
sealed class QuickEditsPage(QuickEditsService edits, Notcho.Services.Deck.IPressBindings presses, Notcho.Pages.QuickEditsPageLocalized l) : ChipSettingsPage
{
    public const string PageId = "QuickEdits";

    /// <summary>The shortcuts offered beside the keys held on their own.</summary>
    static readonly IReadOnlyList<string> Shortcuts = ["Control+Option+Command+E", "Control+Option+Command+F"];

    public override string Id => PageId;
    public override string Title => l.Title;
    public override string Keywords => l.Keywords;
    public override string? Description => l.Description;
    public override SettingsGroup Group => SettingsGroup.Tools;
    public override int Order => 40;
    public override string? Symbol => "wand.and.stars";
    public override bool IsShown => edits.IsSupported;
    public override bool ShowsInPanel => true;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        var section = Section(l.Title, l.FooterFormat(edits.FileManager));
        section.Cells.Add(KeysRow.Picker(presses, l.Key, QuickEditsService.OfferId, page.RebuildPage, held: false, shortcuts: Shortcuts, tint: Ui.Purple));
        section.Cells.Add(Button(l.TryIt, () => _ = edits.OfferAsync("settings")));
        sections.Add(section);
    }
}

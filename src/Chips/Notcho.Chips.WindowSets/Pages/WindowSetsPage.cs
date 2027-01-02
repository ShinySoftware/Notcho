using Notcho.Chips;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// Settings ▸ Window sets: Save what's open, and each set with its name (typed behind Save), Open, Save what's open over it, and
/// Delete. A set is opened from a side, the Deck (<c>windowsets.open</c>) or here.
/// </summary>
sealed class WindowSetsPage(WindowSetsService sets, Notcho.Pages.WindowSetsPageLocalized l) : ChipSettingsPage
{
    public const string PageId = "WindowSets";

    /// <summary>The names being typed, kept while the page is built again.</summary>
    static readonly SettingsForm names = new();

    SettingsPageHost page = null!;

    public override string Id => PageId;
    public override string Title => l.WindowSets;
    public override string Keywords => l.Keywords;
    public override string? Description => l.Description;
    public override SettingsGroup Group => SettingsGroup.Screen;
    public override int Order => 17;
    public override string? Symbol => "rectangle.3.group";
    public override bool IsShown => sets.IsSupported;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.page = page;
        var top = Section(l.WindowSets, l.Footer);
        if (!sets.IsTrusted)
        {
            top.Cells.Add(Button(l.Allow, sets.RequestTrust));
            sections.Add(top);
            return;
        }
        top.Cells.Add(Button(l.SaveOpen, () =>
        {
            sets.Save(WindowSetRules.NextName(sets.Sets, n => l.SetFormat(n)));
            page.RebuildPage();
        }));
        sections.Add(top);

        var saved = sets.Sets;
        if (saved.Count == 0)
            return;
        var section = Section(l.Saved, l.SavedFooter);
        names.Begin();
        foreach (var set in saved)
        {
            var name = set.Name;
            section.Cells.Add(names.Entry("name:" + name, l.WindowsFormat(set.Windows.Count), name, l.NamePlaceholder, typed => sets.Rename(name, typed)));
            section.Cells.Add(Button(l.OpenFormat(name), () => _ = sets.OpenAsync(name, "settings")));
            section.Cells.Add(Button(l.ReplaceFormat(name), () => sets.Replace(name)));
            section.Cells.Add(Button(l.DeleteFormat(name), () =>
            {
                sets.Delete(name);
                page.RebuildPage();
            }));
        }
        names.AddSaveRow(section, page.RebuildPage);
        sections.Add(section);
    }
}

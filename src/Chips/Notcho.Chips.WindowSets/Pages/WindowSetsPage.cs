using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// Settings ▸ Window sets: Save what's open, and each set with its name (typed behind Save), Open, Save what's open over it, and
/// Delete. A set is opened from a side, the Deck (<c>windowsets.open</c>) or here.
/// </summary>
sealed class WindowSetsPage(WindowSetsService sets, JoinedWindows joined, WindowSetsSettings settings, Notcho.Pages.WindowSetsPageLocalized l) : ChipSettingsPage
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

    /// <summary>A layout's name in the person's words.</summary>
    public static string LayoutName(JoinLayout layout, string columns, string grid, string mainStack, string bento) => layout switch
    {
        JoinLayout.Grid => grid,
        JoinLayout.MainStack => mainStack,
        JoinLayout.Bento => bento,
        _ => columns
    };

    /// <summary>Joining windows: the switch, the layout a new join takes, and each set joined now with Arrange again and Let go.</summary>
    TableSection JoinedSection(SettingsPageHost page)
    {
        var section = Section(l.Joined, l.JoinedFooter);
        section.Cells.Add(Switch(l.JoinDragged, "rectangle.3.group", Ui.Green, settings.WindowSetsJoin, on => settings.WindowSetsJoin = on));
        var layouts = Enum.GetValues<JoinLayout>();
        var current = JoinedWindows.ReadLayout(settings.WindowSetsJoinLayout);
        var chips = layouts.Select(j => Chip(LayoutName(j, l.LayoutColumns, l.LayoutGrid, l.LayoutMainStack, l.LayoutBento), () =>
        {
            settings.WindowSetsJoinLayout = j.ToString();
            page.RebuildPage();
        }, selected: j == current));
        section.Cells.Add(Captioned(l.Arrange, ChipRows(chips)));
        var joinedNow = joined.Sets;
        foreach (var (index, apps, _) in joinedNow)
        {
            var at = index;
            section.Cells.Add(Button(l.ArrangeAgainFormat(String.Join(", ", apps)), () =>
            {
                joined.Rearrange(at);
                page.RebuildPage();
            }));
            section.Cells.Add(Button(l.LetGoFormat(String.Join(", ", apps)), () =>
            {
                joined.LetGo(at);
                page.RebuildPage();
            }));
        }
        return section;
    }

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
        sections.Add(this.JoinedSection(page));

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

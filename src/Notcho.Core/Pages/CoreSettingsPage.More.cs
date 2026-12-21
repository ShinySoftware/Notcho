using System.Globalization;
using Notcho.Chips;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using CommandCell = Shiny.Maui.Controls.Cells.CommandCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho;

/// <summary>
/// Notcho settings ▸ More: the features no tab's gear opens the settings of (Speech, Computers, Keyboard and Mouse, Paired
/// Devices), each a row that opens its page. The others are a press of the gear away on their own tab.
/// </summary>
sealed partial class CoreSettingsPage
{
    void AddMoreSections(IList<TableSection> sections)
    {
        var pages = MorePages(this.chips);
        var groups = SettingsLayout.Groups(pages.Select(p => new SettingsSidebarPage(p.Id, p.Title, p.Group)), CultureInfo.CurrentUICulture);
        foreach (var (group, members) in groups)
        {
            var section = Section(GroupName(this.l, group), null);
            foreach (var page in members.Select(m => pages.First(p => p.Id == m.Id)))
            {
                section.Cells.Add(new CommandCell
                {
                    Title = page.Title,
                    Description = page.Description ?? "",
                    AutomationId = $"more-{page.Id}",
                    IconSource = Ui.SymbolSource(SymbolOf(this.chips, page), 16, SettingsLook.GroupTint(group)),
                    Command = new Command(() => this.host.ShowPage(page.Id))
                });
            }
            sections.Add(section);
        }
    }

    /// <summary>The features' pages that aren't the one a tab's gear opens.</summary>
    internal static IReadOnlyList<ChipSettingsPage> MorePages(ChipRegistry chips)
    {
        var gears = chips.AvailableTabs()
            .Select(t => chips.Tab(t.Id)?.ChipId)
            .OfType<string>()
            .Distinct()
            .Select(chips.SettingsPageOf)
            .ToHashSet();
        return chips.SettingsPages().Where(p => p.IsShown && !gears.Contains(p.Id)).ToList();
    }

    /// <summary>A group's name, in the language Notcho shows.</summary>
    internal static string GroupName(SettingsPageLocalized l, SettingsGroup group) => group switch
    {
        SettingsGroup.Presenting => l.GroupPresenting,
        SettingsGroup.Deck => l.GroupDeck,
        SettingsGroup.Computers => l.GroupComputers,
        SettingsGroup.Screen => l.GroupScreen,
        SettingsGroup.Voice => l.GroupVoice,
        SettingsGroup.Glance => l.GroupGlance,
        SettingsGroup.Tools => l.GroupTools,
        _ => l.GroupOther
    };

    /// <summary>
    /// A chip page's symbol: its own, or the tab of the same id (a chip's page is named for its tab), or else its own
    /// chip's first tab, or a gear.
    /// </summary>
    internal static string SymbolOf(ChipRegistry chips, ChipSettingsPage page)
        => page.Symbol
            ?? chips.Tab(page.Id)?.Options.Symbol
            ?? chips.Running.FirstOrDefault(c => c.SettingsPages.Contains(page.GetType()))?.Tabs.FirstOrDefault()?.Options.Symbol
            ?? "gearshape.fill";
}

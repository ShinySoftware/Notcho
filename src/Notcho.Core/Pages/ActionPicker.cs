using Notcho.Services.Deck;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// Picking an action for a key or a button, in Settings: its group, then one of its actions, then the choice it takes
/// (a Snap layout, a Draw tool), each a row of chips. What's picked is kept here (a page keeps one in a static field) as
/// the page is built again for every pick. Only actions that need nothing a Deck key's editor alone gives are offered.
/// </summary>
sealed class ActionPicker
{
    string? group;
    string? action;
    string? choice;

    /// <summary>It's open: the rows show, rather than the button that opens them.</summary>
    public bool IsOpen { get; set; }

    public void Reset()
    {
        this.IsOpen = false;
        this.group = null;
        this.action = null;
        this.choice = null;
    }

    /// <summary>
    /// Adds the rows for what's picked so far; hands back the action and its parameters once there's nothing left to
    /// pick, else null.
    /// </summary>
    public (DeckAction Action, IReadOnlyDictionary<string, string>? Parameters)? AddRows(TableSection section, IEnumerable<DeckAction> all, string groupCaption, string actionCaption, Action rebuild)
    {
        var offered = all.Where(a => a.IsAvailable && !a.NeedsPicking).ToList();
        var groups = offered.Select(a => a.Group).Distinct().Order(StringComparer.CurrentCulture).ToList();
        section.Cells.Add(Captioned(groupCaption, ChipRows(groups.Select(g => Chip(g, () =>
        {
            this.group = g;
            this.action = null;
            this.choice = null;
            rebuild();
        }, g == this.group, Ui.Blue)))));
        var inGroup = offered.Where(a => a.Group == this.group).ToList();
        if (inGroup.Count > 0)
        {
            section.Cells.Add(Captioned(actionCaption, ChipRows(inGroup.Select(a => Chip(a.Name, () =>
            {
                this.action = a.Id;
                this.choice = null;
                rebuild();
            }, a.Id == this.action, Ui.Blue)))));
        }
        var picked = inGroup.FirstOrDefault(a => a.Id == this.action);
        var parameter = picked?.Parameters.FirstOrDefault(p => p.Kind == DeckParameterKind.Choice);
        if (parameter != null)
        {
            section.Cells.Add(Captioned(parameter.Title, ChipRows(parameter.Choices().Select(c => Chip(c.Title, () =>
            {
                this.choice = c.Value;
                rebuild();
            }, c.Value == this.choice, Ui.Blue)))));
        }
        if (picked == null || (parameter != null && this.choice == null))
            return null;
        IReadOnlyDictionary<string, string>? parameters = parameter == null ? null : new Dictionary<string, string> { [parameter.Name] = this.choice! };
        return (picked, parameters);
    }
}

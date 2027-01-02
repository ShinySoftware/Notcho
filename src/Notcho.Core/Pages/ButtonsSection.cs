using Notcho.Chips;
using Notcho.Services;
using Notcho.Services.Deck;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using CommandCell = Shiny.Maui.Controls.Cells.CommandCell;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// The quick buttons, for Settings ▸ Notch and Settings ▸ Keys and gestures alike (one store, one section): each button
/// in its order, the bar's then the notch's, and pressed, where it goes (under every tab or on the notch), earlier or later,
/// and Remove; then Add a button, for any action with the choice it takes.
/// </summary>
sealed class ButtonsSection(QuickToolsService quick, Presses presses, ButtonsSectionLocalized l)
{
    /// <summary>The button whose choices are open beneath it; kept as the page is built again.</summary>
    static string? editing;

    /// <summary>A button being added.</summary>
    static readonly ActionPicker adding = new();

    public TableSection Build(SettingsPageHost page, string? footer)
    {
        void Changed(Action change)
        {
            change();
            page.RebuildPage();
        }

        var section = Section(l.Title, footer ?? l.Footer);
        var actions = presses.Actions().GroupBy(a => a.Id).ToDictionary(g => g.Key, g => g.First());
        var all = quick.All.OrderBy(b => b.Trigger == PressTriggers.ButtonNotch).ToList();
        if (all.Count == 0)
            section.Cells.Add(new LabelCell { Title = l.None, IsSelectable = false });
        foreach (var binding in all)
        {
            var action = actions.GetValueOrDefault(binding.ActionId);
            var where = binding.Trigger == PressTriggers.ButtonNotch ? l.OnNotch : l.UnderTabs;
            section.Cells.Add(new CommandCell
            {
                Title = action == null ? binding.ActionId : Presses.DescriptionOf(action, binding),
                Description = action == null ? l.NotHere : action.Group,
                ValueText = where,
                Command = new Command(() => Changed(() =>
                {
                    Breadcrumbs.Tapped("buttons.binding");
                    editing = editing == binding.Id ? null : binding.Id;
                }))
            });
            if (editing == binding.Id)
            {
                section.Cells.Add(ChoiceCell(l.Where, "square.grid.3x3", Ui.Purple, [(PressTriggers.ButtonBar, l.UnderTabs), (PressTriggers.ButtonNotch, l.OnNotch)], binding.Trigger, trigger => Changed(() => quick.MoveTo(binding.Id, trigger))));
                section.Cells.Add(Captioned(l.Order, ChipRows(
                [
                    Chip(l.Earlier, () => Changed(() => quick.Shift(binding.Id, -1)), tint: Ui.Blue),
                    Chip(l.Later, () => Changed(() => quick.Shift(binding.Id, 1)), tint: Ui.Blue)
                ])));
                section.Cells.Add(Button(l.Remove, () => Changed(() =>
                {
                    quick.Remove(binding.Id);
                    editing = null;
                })));
            }
        }
        if (!adding.IsOpen)
        {
            section.Cells.Add(Button(l.Add, () => Changed(() => adding.IsOpen = true)));
            return section;
        }
        if (adding.AddRows(section, actions.Values, l.Group, l.Action, page.RebuildPage) is var (picked, parameters))
        {
            section.Cells.Add(Captioned(l.Where, ChipRows(
            [
                Chip(l.UnderTabs, () => Changed(() => Put(PressTriggers.ButtonBar, picked.Id, parameters)), tint: Ui.Blue),
                Chip(l.OnNotch, () => Changed(() => Put(PressTriggers.ButtonNotch, picked.Id, parameters)), tint: Ui.Blue)
            ])));
        }
        section.Cells.Add(Button(l.Cancel, () => Changed(adding.Reset)));
        return section;
    }

    void Put(string trigger, string actionId, IReadOnlyDictionary<string, string>? parameters)
    {
        quick.Add(trigger, actionId, parameters);
        Usage.Action("buttons.add", ("action", actionId), ("where", PressTriggers.PlaceOf(trigger)));
        adding.Reset();
    }
}

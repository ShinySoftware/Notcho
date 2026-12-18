using Notcho.Chips;
using Notcho.Services;
using static Notcho.Chips.SettingsKit;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Views;

/// <summary>
/// Presentation modes, over the steps' rows on the Presentation tab and on Settings ▸ Presentation: a pill per mode to pick
/// the one the rows below change and the switch starts, its name, and Duplicate, Delete and Add (a new mode, or one of the
/// starters). While presenting only the running mode is shown picked, and nothing can be changed: one mode runs at a time,
/// and another is picked once it's stopped.
/// </summary>
static class PresentModesSection
{
    /// <summary>The mode waiting for its Delete to be confirmed, across the rebuild that asks.</summary>
    static string? confirming;
    /// <summary>The name box's form: saved by Save or Return, never as it's typed. Its fields are by mode.</summary>
    static readonly SettingsForm form = new();

    public static TableSection Build(PresentationService presentation, PresentationTabLocalized l, Action rebuild)
    {
        var on = presentation.IsOn;
        var modes = presentation.Modes;
        var shown = presentation.Running ?? presentation.Selected;
        var section = Section(l.PresentModes, on ? l.PresentModesRunningFormat(presentation.NameOf(shown)) : l.PresentModesFooter);

        var pills = modes.Select(m => Chip(m.Name, () =>
        {
            confirming = null;
            presentation.Select(m.Id);
        }, m.Id == shown, Ui.Orange)).ToList();
        section.Cells.Add(Captioned(l.PresentModePick, ChipRows(pills)));
        if (on)
            return section;

        form.Begin();
        section.Cells.Add(form.Entry(shown + ".name", l.PresentModeName, presentation.NameOf(shown), l.PresentModeNamePlaceholder, name => presentation.Rename(shown, name, announce: false), icon: Ui.SymbolSource("pencil", 16, Ui.Orange)));
        form.AddSaveRow(section, rebuild);

        var actions = new List<View>
        {
            Chip(l.PresentModeDuplicate, () =>
            {
                confirming = null;
                presentation.Duplicate(shown);
            }, symbol: "doc.on.doc")
        };
        if (shown != PresentationProfiles.Default && confirming != shown)
        {
            actions.Add(Chip(l.PresentModeDelete, () =>
            {
                confirming = shown;
                rebuild();
            }, symbol: "trash"));
        }
        if (shown != PresentationProfiles.Default && confirming == shown)
        {
            actions.Add(Chip(l.PresentModeDeleteConfirmFormat(presentation.NameOf(shown)), () =>
            {
                confirming = null;
                presentation.Delete(shown);
            }, selected: true, tint: Ui.Red, symbol: "trash.fill"));
            actions.Add(Chip(l.PresentModeKeep, () =>
            {
                confirming = null;
                rebuild();
            }));
        }
        section.Cells.Add(Captioned(l.PresentModeThis, ChipRows(actions)));

        var adds = new List<View> { Chip(l.PresentModeNew, () => presentation.Add(), symbol: "plus") };
        adds.AddRange(presentation.StartersLeft.Select(s => Chip(presentation.StarterName(s), () => presentation.AddStarter(s.Id), symbol: "plus")));
        section.Cells.Add(Captioned(l.PresentModeAdd, ChipRows(adds), l.PresentModeAddNote));
        return section;
    }
}

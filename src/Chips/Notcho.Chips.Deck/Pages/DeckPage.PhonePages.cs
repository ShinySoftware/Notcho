using Notcho.Deck.Modules;
using Notcho.Services.Deck;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

// Settings ▸ Deck ▸ Phone pages: one switch per running chip's phone page module, to hide its page from phones.
public sealed partial class DeckPage
{
    TableSection DeckPhonePagesSection(DeckRemote remote, IReadOnlyList<IDeckPageModule> modules)
    {
        var section = Section(this.l.PhonePagesTitle, this.l.PhonePagesFooter);
        var rows = modules.Select(m => (Id: m.Id, Info: m.Info));
        foreach (var (id, info) in rows)
            section.Cells.Add(Switch(info.Name, info.Symbol, Ui.Blue, !remote.IsPageHidden(id), on => remote.HidePage(id, !on)));
        return section;
    }
}

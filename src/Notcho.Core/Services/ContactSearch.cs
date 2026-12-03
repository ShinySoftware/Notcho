using Shiny;
using Shiny.Maui.Controls.QuickEntry;
using Notcho.Views;

namespace Notcho.Services;

/// <summary>
/// Searching contacts. The notch never takes the keyboard, so the search is typed into the shared quick
/// entry popup (see <see cref="EntryWindow"/>); Return searches and closes it.
/// </summary>
[Singleton]
public sealed class ContactSearch
{
    readonly IQuickEntryService quickEntry;
    readonly ContactsService contacts;
    readonly ContactSearchLocalized l;

    public ContactSearch(IQuickEntryService quickEntry, ContactsService contacts, Notcho.Services.ContactSearchLocalized l)
    {
        this.l = l;
        this.quickEntry = quickEntry;
        this.contacts = contacts;
    }

    View Prompt()
    {
        var prompt = new PromptView
        {
            Placeholder = this.l.Prompt,
            ShowMicrophone = false,
            ClearOnSubmit = true,
            AccentColor = Ui.Blue,
            SurfaceColor = Ui.Surface,
            TextColor = Ui.Text,
            PlaceholderColor = Ui.Tertiary
        };
        prompt.Submitted += (_, e) =>
        {
            this.contacts.SetSearch(e.Text);
            this.quickEntry.Hide();
        };
        return prompt;
    }

    public void Show() => EntryWindow.Show(this.quickEntry, 520, this.Prompt);
}

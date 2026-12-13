using Notcho.Chips;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// Contacts in Settings: contacts access (above, from <see cref="Notcho.Chips.ContactsPermission"/>) and ContactDAV, the
/// contacts served to phones, with the server and devices it shares with CalendarDAV. Only where there are contacts to read.
/// </summary>
sealed class ContactsPage(ContactsService contacts, DavSettings dav, DavSections davSections, ContactsChipLocalized chip, ContactsPageLocalized l) : ChipSettingsPage
{
    /// <summary>The Contacts tab's id, as every chip's page with a tab is named.</summary>
    public const string PageId = "Contacts";

    public override string Id => PageId;
    public override string Title => chip.Contacts;
    public override string Keywords => l.Keywords;
    public override string? Description => l.Description;
    public override SettingsGroup Group => SettingsGroup.Tools;
    public override int Order => 75;
    public override bool IsShown => contacts.IsSupported;

    public override void Appearing(SettingsPageHost page) => davSections.Appearing(page);

    public override void Disappearing() => davSections.Disappearing();

    /// <summary>ContactDAV's switch, and while it's on, the server and the devices it shares with CalendarDAV.</summary>
    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        var on = dav.DavContacts;
        var share = Section(l.DavTitle, l.DavFooter);
        var toggle = Switch(l.ShareContacts, "person.crop.circle", Ui.Blue, on, value => dav.DavContacts = value);
        toggle.Description = contacts.IsAuthorized ? l.ShareContactsNote : l.ContactsNotAllowed;
        share.Cells.Add(toggle);
        davSections.Build(sections, page, share, on);
    }
}

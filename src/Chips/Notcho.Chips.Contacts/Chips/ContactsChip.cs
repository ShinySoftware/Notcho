using Notcho.Pages;
using Notcho.Services;
using Notcho.Views;
using Shiny.Contacts.Extensions.AI;

namespace Notcho.Chips;

/// <summary>
/// Contacts: its tab, a search in the quick entry popup, the access it needs, and ContactDAV (its contacts served to
/// phones from the server it shares with CalendarDAV), on its page in Settings. Only where the head registers a contact
/// store.
/// </summary>
public sealed class ContactsChip : NotchoChip
{
    public override string Id => "contacts";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddContactsChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        // ContactDAV's server, its devices and its switch are the DAV library's, shared with CalendarDAV.
        chip.Requires(DavLibrary.ChipId);
        chip.Settings<ContactsSettings>();
        chip.SettingsPage<ContactsPage>();
        chip.Tab((sp, _) => new ContactsTab(sp.GetRequiredService<ContactsService>(), sp.GetRequiredService<ContactSearch>().Show, sp.GetRequiredService<IClipboard>(), sp.GetRequiredService<ContactsTabLocalized>(), sp.GetRequiredService<ILauncher>()), t =>
        {
            t.Id = "Contacts";
            t.Symbol = "person.crop.circle";
            t.Name = sp => sp.GetRequiredService<ContactsChipLocalized>().Contacts;
            t.Keywords = sp => sp.GetRequiredService<ContactsChipLocalized>().ContactsKeywords;
            t.About = sp => sp.GetRequiredService<ContactsChipLocalized>().ContactsAbout;
            t.Group = TabGroup.Info;
            t.GroupOrder = 5;
            t.IsAvailable = sp => sp.GetRequiredService<ContactsService>().IsSupported;
            t.RebuildOn<ContactsService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
            // Back to the list, off any search; the contacts are read the first time, and again once changed.
            t.OnOpen = sp =>
            {
                var contacts = sp.GetRequiredService<ContactsService>();
                contacts.Reset();
                _ = contacts.LoadAsync();
            };
        });
        chip.Permission<ContactsPermission>();
        // Everything Shiny.Contacts' tools can do; Settings ▸ Assistant decides whether the writing ones are given.
        chip.Services.AddContactsAITools(t => t.AddContacts(ContactAICapabilities.ReadWrite));
        chip.AiTools<ContactsAiTools>();
        chip.Today<ContactsToday>();
    }
}

/// <summary>Contacts access, at the top of Settings ▸ Contacts, above ContactDAV that needs it.</summary>
sealed class ContactsPermission(ContactsService contacts, ContactsChipLocalized l) : IChipPermission
{
    public bool OnChipPage => true;
    public int Order => 1;
    public string Name => l.Contacts;
    public string Symbol => "person.crop.circle";
    public Color Tint => Ui.Blue;
    public bool IsSupported => contacts.IsSupported;
    public bool IsAuthorized => contacts.IsAuthorized;
    public bool IsDenied => contacts.IsDenied;
    public string AskTitle => l.AllowContacts;
    public Task RequestAsync() => contacts.RequestAccessAsync();
}

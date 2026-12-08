using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>Contacts: its tab, a search in the quick entry popup, and the access it needs. Only where the head registers a contact store.</summary>
public sealed class ContactsChip : NotchoChip
{
    public override string Id => "contacts";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddContactsChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<ContactsSettings>();
        chip.Tab((sp, _) => new ContactsTab(sp.GetRequiredService<ContactsService>(), sp.GetRequiredService<ContactSearch>().Show, sp.GetRequiredService<ContactsTabLocalized>()), t =>
        {
            t.Id = "Contacts";
            t.Symbol = "person.crop.circle";
            t.Name = sp => sp.GetRequiredService<ContactsChipLocalized>().Contacts;
            t.Keywords = sp => sp.GetRequiredService<ContactsChipLocalized>().ContactsKeywords;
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
    }
}

/// <summary>Contacts access, in Settings ▸ General ▸ Permissions.</summary>
sealed class ContactsPermission(ContactsService contacts, ContactsChipLocalized l) : IChipPermission
{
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

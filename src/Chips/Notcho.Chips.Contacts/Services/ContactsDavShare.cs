using System.Net;
using Microsoft.Extensions.Logging;
using Shiny.Contacts;
using Shiny.Net.HttpServer.CalDav;

namespace Notcho.Services;

/// <summary>
/// ContactDAV: this computer's contacts, served over CardDAV as one address book by the server CalendarDAV shares
/// (<see cref="DavService"/>), while its switch in Settings ▸ Contacts is on. Only where the head has a contacts store.
/// </summary>
[Singleton]
public sealed class ContactsDavShare : IDavShare
{
    readonly ContactsService contacts;
    readonly IContactStore? store;
    readonly DavSettings settings;
    readonly DavNameMap names;
    readonly ILogger<ContactsDavShare> logger;
    readonly ContactsDavShareLocalized l;

    public ContactsDavShare(ContactsService contacts, DavSettings settings, DavNameMap names, ILogger<ContactsDavShare> logger, Notcho.Services.ContactsDavShareLocalized l, IContactStore? store = null)
    {
        this.contacts = contacts;
        this.store = store;
        this.settings = settings;
        this.names = names;
        this.logger = logger;
        this.l = l;
    }

    public bool CanShare => this.contacts.IsSupported;

    public bool IsOn => this.settings.DavContacts;

    public IDisposable Serve(CalDavOptions options)
    {
        // CanShare is checked before this is asked: it's false without a store.
        var computer = Dns.GetHostName().Split('.')[0];
        var served = new DavContactsStore(this.store!, this.settings, this.names, this.l.ContactsOnFormat(computer), this.logger);
        options.AddressBookStore = served;
        return served;
    }
}

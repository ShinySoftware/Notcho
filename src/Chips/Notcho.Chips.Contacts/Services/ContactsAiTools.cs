using Microsoft.Extensions.AI;
using Notcho.Views;
using Shiny.Contacts.Extensions.AI;

namespace Notcho.Services;

/// <summary>
/// The Assistant's contacts tools, from Shiny.Contacts' own: searching and reading always, creating, changing and
/// deleting only with writing allowed in Settings ▸ Assistant. Only where the head has a contact store and access to it
/// was given (asked for in Settings ▸ Contacts: the tools never ask themselves).
/// </summary>
sealed class ContactsAiTools(ContactsService contacts, IServiceProvider services, ContactsAiToolsLocalized l) : IAiToolSource
{
    /// <summary>The tools that only read; every other one changes the address book.</summary>
    static readonly HashSet<string> ReadOnly = ["search_contacts", "get_contact"];

    public string Id => "contacts";
    public string Name => l.Name;
    public string Description => l.Description;
    public string Symbol => "person.crop.circle";
    public Color Tint => Ui.Blue;
    public bool IsAvailable => contacts.IsSupported && contacts.IsAuthorized;
    public string? Unavailable => contacts.IsSupported ? l.Unavailable : null;
    public bool HasWriteTools => true;

    public string? Instructions =>
        "You can look up the user's contacts. Before deleting a contact or changing an existing one, say exactly which " +
        "contact and what will change, and wait for the user to agree.";

    // Built (with every capability) the first time they're asked for, never on a head without a contact store.
    /// <summary>Its tools as Settings ▸ Assistant ▸ Tools lists them, each with a choice of its own.</summary>
    public IReadOnlyList<AiToolInfo> Describe() =>
    [
        new("search_contacts", l.SearchContactsTool, l.SearchContactsToolAbout, Writes: false),
        new("get_contact", l.GetContactTool, l.GetContactToolAbout, Writes: false),
        new("create_contact", l.CreateContactTool, l.CreateContactToolAbout, Writes: true),
        new("update_contact", l.UpdateContactTool, l.UpdateContactToolAbout, Writes: true),
        new("delete_contact", l.DeleteContactTool, l.DeleteContactToolAbout, Writes: true)
    ];

    public IEnumerable<AITool> GetTools(bool write) => services.GetRequiredService<ContactAITools>().Tools
        .Where(t => write || ReadOnly.Contains(t.Name));
}

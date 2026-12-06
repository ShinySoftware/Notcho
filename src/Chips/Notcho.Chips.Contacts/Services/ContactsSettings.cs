using System.Globalization;
using Notcho.Chips;

namespace Notcho.Services;

/// <summary>Contacts's settings, under the names they always had.</summary>
public sealed class ContactsSettings : ChipSettings
{
    /// <summary>Never backed up: what names things on this computer, what you've made rather than chosen, and bookkeeping.</summary>
    static readonly HashSet<string> NotBackedUp = [nameof(ContactFavourites)];

    public override IReadOnlySet<string> LocalKeys => NotBackedUp;

    /// <summary>Contacts starred on the Contacts tab, by the device's contact id.</summary>
    public IReadOnlyList<string> ContactFavourites
    {
        get => this.List(nameof(this.ContactFavourites)) ?? [];
        set => this.Set(nameof(this.ContactFavourites), value.Distinct().ToArray(), notify: false);
    }
}

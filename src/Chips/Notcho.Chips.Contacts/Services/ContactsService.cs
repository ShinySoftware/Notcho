using Shiny;
using Shiny.Contacts;
using Contact = Shiny.Contacts.Contact;

namespace Notcho.Services;

/// <summary>
/// The Contacts tab: the device's contacts through Shiny.Contacts, read while the tab shows and kept until they
/// change or the tab has been closed a while (photos and all, they're not small), then narrowed to your favourites, a letter, or what was searched for. A contact opens on a page of its
/// phone numbers, emails and addresses, each a click from a call, a message, an email or the clipboard.
/// </summary>
/// <remarks>
/// Shiny.Contacts reads the Contacts framework on macOS and has nothing for Windows or Linux, where no
/// store is registered: <see cref="IsSupported"/> is false there and the tab doesn't show.
/// </remarks>
[Singleton]
public sealed class ContactsService
{
    public const string Favourites = "fav";
    /// <summary>How long the list outlives the tab: long enough that opening it again soon doesn't read it again.</summary>
    static readonly TimeSpan KeepAfterClose = TimeSpan.FromMinutes(2);

    readonly ContactsSettings settings;
    readonly IContactStore? store;
    readonly IDispatcher dispatcher;
    IReadOnlyList<Contact>? contacts;
    Task? loading;
    bool listening;
    int changeToken;
    string? filter;
    /// <summary>Tab bodies showing the list; each rebuild lets go of the old body and holds with the new.</summary>
    int holders;
    int releaseToken;

    public ContactsService(ContactsSettings settings, IDispatcher dispatcher, IContactStore? store = null)
    {
        this.settings = settings;
        this.dispatcher = dispatcher;
        this.store = store;
    }

    /// <summary>The contacts, the filter, the search or the open contact changed.</summary>
    public event EventHandler? Changed;

    AccessState Access => this.store?.GetCurrentAccess() ?? AccessState.NotSupported;

    /// <summary>This platform has contacts to read.</summary>
    public bool IsSupported => this.store != null && this.Access != AccessState.NotSupported;

    public bool IsAuthorized => this.Access == AccessState.Available;

    public bool IsDenied => this.Access is AccessState.Denied or AccessState.Restricted;

    public async Task RequestAccessAsync()
    {
        if (this.store == null)
            return;
        await this.store.RequestAccess().ConfigureAwait(true);
        this.contacts = null;
        this.Raise();
        await this.LoadAsync().ConfigureAwait(true);
    }

    /// <summary>Every contact, by family name then given name; null until read.</summary>
    public IReadOnlyList<Contact>? All => this.contacts;

    /// <summary>Reads the contacts if they haven't been, or have changed since.</summary>
    public Task LoadAsync()
    {
        if (this.store == null || !this.IsAuthorized || this.contacts != null)
            return Task.CompletedTask;
        if (this.loading != null)
            return this.loading;

        var load = this.ReadAsync(this.store);
        // A store that answers at once has already cleared loading: kept, it would stand in for every later read.
        if (!load.IsCompleted)
            this.loading = load;
        return load;
    }

    async Task ReadAsync(IContactStore store)
    {
        try
        {
            var all = await store.GetAll().ConfigureAwait(true);
            this.contacts = all
                .Where(c => SortName(c).Length > 0)
                .OrderBy(SortName, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(c => c.GivenName ?? "", StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            if (!this.listening)
            {
                // Only once there's a list to keep current: the native listener is attached while subscribed.
                this.listening = true;
                store.Changed += this.OnStoreChanged;
            }
        }
        catch
        {
            this.contacts = [];
        }
        finally
        {
            this.loading = null;
        }
        // Read for a tab that has already closed: dropped in a while all the same, not kept for good.
        if (this.holders == 0)
            this.ForgetLater();
        this.Raise();
    }

    /// <summary>
    /// Read again, a moment after the last change: one edit can raise several, on any thread.
    /// </summary>
    /// With the tab closed, the list is just dropped, to be read when it opens again.
    void OnStoreChanged(object? sender, EventArgs e) => this.dispatcher.Dispatch(() =>
    {
        var token = ++this.changeToken;
        this.dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(600), () =>
        {
            if (token != this.changeToken)
                return;
            this.contacts = null;
            if (this.holders > 0)
                _ = this.LoadAsync();
            else
                this.Forget();
        });
    });

    /// <summary>A tab body shows the list: it's kept (and kept current) until every body has let go.</summary>
    public void Hold()
    {
        this.holders++;
        this.releaseToken++;
    }

    /// <summary>A tab body is gone; the last to go lets the list be dropped a while later.</summary>
    public void Release()
    {
        this.holders = Math.Max(0, this.holders - 1);
        if (this.holders == 0)
            this.ForgetLater();
    }

    void ForgetLater()
    {
        var token = ++this.releaseToken;
        this.dispatcher.DispatchDelayed(KeepAfterClose, () =>
        {
            if (token == this.releaseToken && this.holders == 0)
                this.Forget();
        });
    }

    /// <summary>Drops the list and stops listening for changes to it; the next open reads it again.</summary>
    void Forget()
    {
        this.contacts = null;
        this.Selected = null;
        if (this.listening && this.store != null)
        {
            this.listening = false;
            this.store.Changed -= this.OnStoreChanged;
        }
    }

    // ---------------------------------------------------------------------------------------------
    // What shows
    // ---------------------------------------------------------------------------------------------

    /// <summary>What was searched for; null when not searching.</summary>
    public string? Search { get; private set; }

    public void SetSearch(string? text)
    {
        this.Search = text?.Trim() is { Length: > 0 } t ? t : null;
        this.Selected = null;
        this.Raise();
    }

    /// <summary>The letters any contact's name starts with, in order; "#" for the rest.</summary>
    public IReadOnlyList<string> Letters => (this.contacts ?? [])
        .Select(c => Letter(c))
        .Distinct()
        .OrderBy(l => l == "#" ? "￿" : l, StringComparer.Ordinal)
        .ToList();

    /// <summary>The chosen chip: favourites when there are any, else the first letter.</summary>
    public string? Filter
    {
        get
        {
            var hasFavourites = this.FavouriteContacts.Count > 0;
            var letters = this.Letters;
            if (this.filter == Favourites && hasFavourites)
                return Favourites;
            if (this.filter != null && letters.Contains(this.filter))
                return this.filter;
            return hasFavourites ? Favourites : letters.FirstOrDefault();
        }
    }

    public void SetFilter(string key)
    {
        this.filter = key;
        this.Search = null;
        this.Selected = null;
        this.Raise();
    }

    IReadOnlyList<Contact> FavouriteContacts
    {
        get
        {
            var ids = this.settings.ContactFavourites;
            return (this.contacts ?? []).Where(c => c.Id != null && ids.Contains(c.Id)).ToList();
        }
    }

    /// <summary>The contacts the list shows: those matching the search, else the chosen chip's.</summary>
    public IReadOnlyList<Contact> Shown
    {
        get
        {
            var all = this.contacts ?? [];
            if (this.Search is { } search)
                return all.Where(c => Matches(c, search)).ToList();
            return this.Filter switch
            {
                null => [],
                Favourites => this.FavouriteContacts,
                var letter => all.Where(c => Letter(c) == letter).ToList()
            };
        }
    }

    /// <summary>The contact whose page is open; null for the list.</summary>
    public Contact? Selected { get; private set; }

    public void Select(Contact? contact)
    {
        this.Selected = contact;
        this.Raise();
    }

    public bool IsFavourite(Contact contact) => contact.Id != null && this.settings.ContactFavourites.Contains(contact.Id);

    public void ToggleFavourite(Contact contact)
    {
        if (contact.Id == null)
            return;
        var ids = this.settings.ContactFavourites.Where(id => id != contact.Id).ToList();
        if (!this.IsFavourite(contact))
            ids.Add(contact.Id);
        this.settings.ContactFavourites = ids;
        this.Raise();
    }

    /// <summary>Back to the list, and off any search, when the tab is opened again.</summary>
    public void Reset()
    {
        this.Selected = null;
        this.Search = null;
    }

    // ---------------------------------------------------------------------------------------------

    /// <summary>The name a contact sorts and files under: family name, else given name, else whatever it's called.</summary>
    public static string SortName(Contact c)
        => (c.FamilyName is { Length: > 0 } family ? family
            : c.GivenName is { Length: > 0 } given ? given
            : c.DisplayName is { Length: > 0 } display ? display
            : c.Organization?.Company ?? "").Trim();

    /// <summary>The name to show: given and family name, else the display name, else the company.</summary>
    public static string Name(Contact c)
    {
        var name = String.Join(' ', new[] { c.GivenName, c.FamilyName }.Where(s => !String.IsNullOrWhiteSpace(s)));
        if (name.Length > 0)
            return name;
        return c.DisplayName is { Length: > 0 } display ? display : c.Organization?.Company ?? "";
    }

    public static string Initials(Contact c)
    {
        var parts = new[] { c.GivenName, c.FamilyName }.Where(s => !String.IsNullOrWhiteSpace(s)).Select(s => s!.Trim()[0]).ToArray();
        if (parts.Length > 0)
            return new string(parts).ToUpperInvariant();
        var name = Name(c);
        return name.Length > 0 ? name[..1].ToUpperInvariant() : "?";
    }

    static string Letter(Contact c)
    {
        var name = SortName(c);
        // "Émile" files under E.
        var first = name.Length > 0 ? name.Normalize(System.Text.NormalizationForm.FormD)[0] : '#';
        return Char.IsLetter(first) && first < 128 ? Char.ToUpperInvariant(first).ToString() : "#";
    }

    static bool Matches(Contact c, string search)
    {
        bool Has(string? s) => s != null && s.Contains(search, StringComparison.CurrentCultureIgnoreCase);
        var digits = new string(search.Where(Char.IsDigit).ToArray());
        return Has(Name(c)) || Has(c.Nickname) || Has(c.Organization?.Company)
            || c.Emails.Any(e => Has(e.Address))
            || (digits.Length >= 3 && c.Phones.Any(p => new string((p.Number ?? "").Where(Char.IsDigit).ToArray()).Contains(digits, StringComparison.Ordinal)));
    }

    void Raise() => this.Changed?.Invoke(this, EventArgs.Empty);
}

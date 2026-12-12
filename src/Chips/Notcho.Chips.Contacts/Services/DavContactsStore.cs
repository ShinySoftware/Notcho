using Microsoft.Extensions.Logging;
using Shiny;
using Shiny.Contacts;
using Shiny.Net.HttpServer.CalDav;
using Shiny.Net.HttpServer.WebDav;
using Contact = Shiny.Contacts.Contact;

namespace Notcho.Services;

/// <summary>
/// The device's contacts as one CardDAV address book. Each contact's vCard is written from the device's copy, so a listing
/// is read once and kept until the contacts change (or half a minute passes: not every platform says when they do). After
/// that it's let go, photos and all, so the address book isn't held between syncs.
/// </summary>
/// <remarks>
/// What a phone sends is mapped onto the device's contact and written back; the text isn't kept byte for byte, so no ETag
/// is sent back and the phone reads the contact again (RFC 6352 asks for exactly that).
/// </remarks>
sealed class DavContactsStore : IAddressBookStore, IDisposable
{
    public const string Kind = "card";
    public const string CollectionId = "contacts";
    static readonly TimeSpan KeepFor = TimeSpan.FromSeconds(30);

    readonly IContactStore store;
    readonly DavSettings settings;
    readonly DavNameMap names;
    readonly string displayName;
    readonly ILogger logger;
    readonly SemaphoreSlim reading = new(1, 1);
    readonly Timer expiry;
    Snapshot? snapshot;

    sealed record Card(string Name, string Id, string Uid, string Text, string ETag);

    sealed record Snapshot(IReadOnlyDictionary<string, Card> ByName, DateTimeOffset ReadAt);

    public DavContactsStore(IContactStore store, DavSettings settings, DavNameMap names, string displayName, ILogger logger)
    {
        this.store = store;
        this.settings = settings;
        this.names = names;
        this.displayName = displayName;
        this.logger = logger;
        this.expiry = new Timer(_ => this.snapshot = null);
        store.Changed += this.OnContactsChanged;
    }

    void OnContactsChanged(object? sender, EventArgs e) => this.snapshot = null;

    // The store is the app's for as long as it runs; this is rebuilt each time the server starts.
    public void Dispose()
    {
        this.store.Changed -= this.OnContactsChanged;
        this.expiry.Dispose();
        this.snapshot = null;
    }

    bool CanRead => this.store.GetCurrentAccess() == AccessState.Available;

    public ValueTask<IReadOnlyList<AddressBookCollection>> GetCollectionsAsync(string principal, CancellationToken cancellationToken)
        => ValueTask.FromResult<IReadOnlyList<AddressBookCollection>>(this.CanRead ? [this.Collection()] : []);

    public ValueTask<AddressBookCollection?> GetCollectionAsync(string principal, string collectionId, CancellationToken cancellationToken)
        => ValueTask.FromResult(this.CanRead && collectionId == CollectionId ? this.Collection() : null);

    AddressBookCollection Collection() => new(CollectionId)
    {
        DisplayName = this.displayName,
        IsReadOnly = !this.settings.DavAllowChanges
    };

    // One address book, the device's: none is made, renamed or removed from a phone.
    public ValueTask<AddressBookCollection> CreateCollectionAsync(string principal, AddressBookCollection collection, CancellationToken cancellationToken) => throw new WebDavException(403);

    public ValueTask UpdateCollectionAsync(string principal, AddressBookCollection collection, CancellationToken cancellationToken) => throw new WebDavException(403);

    public ValueTask DeleteCollectionAsync(string principal, string collectionId, CancellationToken cancellationToken) => throw new WebDavException(403);

    public async ValueTask<IReadOnlyList<DavObjectInfo>> GetObjectsAsync(string principal, string collectionId, CancellationToken cancellationToken)
    {
        var snapshot = await this.ReadAsync(cancellationToken).ConfigureAwait(false);
        return snapshot.ByName.Values.Select(c => new DavObjectInfo(c.Name, c.ETag, snapshot.ReadAt) { Uid = c.Uid }).ToList();
    }

    public async ValueTask<DavObject?> GetObjectAsync(string principal, string collectionId, string name, CancellationToken cancellationToken)
    {
        var snapshot = await this.ReadAsync(cancellationToken).ConfigureAwait(false);
        return snapshot.ByName.TryGetValue(name, out var card) ? new DavObject(card.Name, card.ETag, card.Text, snapshot.ReadAt) : null;
    }

    public async ValueTask<string?> PutObjectAsync(string principal, string collectionId, DavObjectWrite write, CancellationToken cancellationToken)
    {
        if (!this.settings.DavAllowChanges)
            throw new WebDavException(403);
        var id = this.names.IdOf(Kind, write.Name, VCard.Extension);
        var existing = id == null ? null : await this.store.GetById(id, cancellationToken).ConfigureAwait(false);
        if (existing == null)
        {
            var contact = VCard.Read(write.Component, new Contact());
            var made = await this.store.Create(contact, cancellationToken).ConfigureAwait(false);
            this.names.Remember(Kind, write.Name, made, write.Uid);
            this.logger.LogInformation("CardDAV: a phone added a contact");
        }
        else
        {
            await this.store.Update(VCard.Read(write.Component, existing), cancellationToken).ConfigureAwait(false);
        }
        this.snapshot = null;
        return null;
    }

    public async ValueTask DeleteObjectAsync(string principal, string collectionId, string name, CancellationToken cancellationToken)
    {
        if (!this.settings.DavAllowChanges)
            throw new WebDavException(403);
        if (this.names.IdOf(Kind, name, VCard.Extension) is not { } id)
            return;
        await this.store.Delete(id, cancellationToken).ConfigureAwait(false);
        this.names.Forget(Kind, id);
        this.snapshot = null;
    }

    void ExpireLater()
    {
        try
        {
            this.expiry.Change(KeepFor, Timeout.InfiniteTimeSpan);
        }
        catch (ObjectDisposedException)
        {
            // A sync finishing as the server stops: nothing's kept past this.
        }
    }

    async Task<Snapshot> ReadAsync(CancellationToken cancellationToken)
    {
        if (this.snapshot is { } kept && DateTimeOffset.UtcNow - kept.ReadAt < KeepFor)
            return kept;
        await this.reading.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (this.snapshot is { } again && DateTimeOffset.UtcNow - again.ReadAt < KeepFor)
                return again;
            var canRead = this.CanRead;
            IReadOnlyList<Contact> contacts = canRead ? await this.store.GetAll(cancellationToken).ConfigureAwait(false) : [];
            var cards = new Dictionary<string, Card>();
            foreach (var contact in contacts.Where(c => !String.IsNullOrEmpty(c.Id)))
            {
                var (name, uid) = this.names.For(Kind, contact.Id!, VCard.Extension);
                var text = VCard.Write(contact, uid);
                cards[name] = new Card(name, contact.Id!, uid, text, DavText.ETag(text));
            }
            // Only against contacts actually read: with access taken away the list is empty, and every name a phone gave
            // would go with it.
            if (canRead)
                this.names.Prune(Kind, contacts.Select(c => c.Id).OfType<string>().ToHashSet());
            var snapshot = new Snapshot(cards, DateTimeOffset.UtcNow);
            this.snapshot = snapshot;
            this.ExpireLater();
            return snapshot;
        }
        finally
        {
            this.reading.Release();
        }
    }
}

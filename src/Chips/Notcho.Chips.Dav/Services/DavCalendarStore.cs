using Microsoft.Extensions.Logging;
using Shiny;
using Shiny.Calendar;
using Shiny.Net.HttpServer.CalDav;
using Shiny.Net.HttpServer.WebDav;
using DeviceCalendars = Shiny.Calendar.ICalendarStore;

namespace Notcho.Services;

/// <summary>
/// The device's calendars as CalDAV calendars: each one a collection, with the events from three months back to a year
/// ahead in it. A calendar's events are read once and kept until the calendars change (or half a minute passes), then let go
/// so fifteen months of events aren't held between syncs.
/// </summary>
/// <remarks>
/// <para>
/// A repeating event is served as its occurrences, each an event of its own, because that's how Shiny.Calendar hands them
/// out and the only way it can change one (see <see cref="ICal"/>). A phone can't make a repeating event here: the device's
/// calendar can't be given the rule, so it's refused rather than saved as a single day.
/// </para>
/// <para>
/// What a phone sends is mapped onto the device's event and written back, so no ETag is sent back and the phone reads the
/// event again. A read-only calendar (a subscription, holidays) says so, and refuses changes.
/// </para>
/// </remarks>
sealed class DavCalendarStore : Shiny.Net.HttpServer.CalDav.ICalendarStore, IDisposable
{
    public const string Kind = "event";
    static readonly TimeSpan KeepFor = TimeSpan.FromSeconds(30);
    static readonly TimeSpan Back = TimeSpan.FromDays(90);
    static readonly TimeSpan Ahead = TimeSpan.FromDays(365);

    readonly DeviceCalendars store;
    readonly DavSettings settings;
    readonly DavNameMap names;
    readonly ILogger logger;
    readonly SemaphoreSlim reading = new(1, 1);
    readonly Dictionary<string, Listing> listings = [];
    readonly Timer expiry;
    IReadOnlyList<Calendar>? calendars;
    DateTimeOffset calendarsReadAt;
    bool pruned;

    sealed record Item(string Name, string Id, string Uid, string Text, string ETag);

    sealed record Listing(IReadOnlyDictionary<string, Item> ByName, DateTimeOffset ReadAt);

    public DavCalendarStore(DeviceCalendars store, DavSettings settings, DavNameMap names, ILogger logger)
    {
        this.store = store;
        this.settings = settings;
        this.names = names;
        this.logger = logger;
        this.expiry = new Timer(_ => this.Forget());
        store.Changed += this.OnCalendarsChanged;
    }

    void OnCalendarsChanged(object? sender, EventArgs e) => this.Forget();

    // The store is the app's for as long as it runs; this is rebuilt each time the server starts.
    public void Dispose()
    {
        this.store.Changed -= this.OnCalendarsChanged;
        this.expiry.Dispose();
        this.Forget();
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

    bool CanRead => this.store.GetCurrentAccess() == AccessState.Available;

    void Forget()
    {
        lock (this.listings)
        {
            this.listings.Clear();
            this.calendars = null;
            this.pruned = false;
        }
    }

    async Task<IReadOnlyList<Calendar>> CalendarsAsync(CancellationToken cancellationToken)
    {
        if (this.calendars is { } kept && DateTimeOffset.UtcNow - this.calendarsReadAt < KeepFor)
            return kept;
        IReadOnlyList<Calendar> read = this.CanRead ? await this.store.GetAll(cancellationToken).ConfigureAwait(false) : [];
        // Only calendars with an id: a collection is addressed by it.
        var all = read.Where(c => !String.IsNullOrEmpty(c.Id)).ToList();
        this.calendars = all;
        this.calendarsReadAt = DateTimeOffset.UtcNow;
        this.ExpireLater();
        return all;
    }

    async Task<Calendar?> CalendarAsync(string collectionId, CancellationToken cancellationToken)
    {
        var all = await this.CalendarsAsync(cancellationToken).ConfigureAwait(false);
        return all.FirstOrDefault(c => DavText.NameFor(c.Id!, "") == collectionId);
    }

    CalendarCollection Collection(Calendar calendar) => new(DavText.NameFor(calendar.Id!, ""))
    {
        DisplayName = calendar.Name,
        Description = calendar.Account,
        IsReadOnly = calendar.IsReadOnly || !this.settings.DavAllowChanges,
        Color = calendar.Color is { Length: > 0 } color && color.StartsWith('#') ? color : null
    };

    public async ValueTask<IReadOnlyList<CalendarCollection>> GetCollectionsAsync(string principal, CancellationToken cancellationToken)
        => (await this.CalendarsAsync(cancellationToken).ConfigureAwait(false)).Select(this.Collection).ToList();

    public async ValueTask<CalendarCollection?> GetCollectionAsync(string principal, string collectionId, CancellationToken cancellationToken)
        => await this.CalendarAsync(collectionId, cancellationToken).ConfigureAwait(false) is { } calendar ? this.Collection(calendar) : null;

    public async ValueTask<CalendarCollection> CreateCollectionAsync(string principal, CalendarCollection collection, CancellationToken cancellationToken)
    {
        if (!this.settings.DavAllowChanges)
            throw new WebDavException(403);
        var id = await this.store.Create(collection.DisplayName ?? collection.Id, collection.Color!, cancellationToken).ConfigureAwait(false);
        this.Forget();
        return await this.CalendarAsync(DavText.NameFor(id, ""), cancellationToken).ConfigureAwait(false) is { } made
            ? this.Collection(made)
            : new CalendarCollection(DavText.NameFor(id, "")) { DisplayName = collection.DisplayName };
    }

    public async ValueTask UpdateCollectionAsync(string principal, CalendarCollection collection, CancellationToken cancellationToken)
    {
        if (await this.Writable(collection.Id, cancellationToken).ConfigureAwait(false) is not { } calendar)
            throw new WebDavException(403);
        await this.store.Update(calendar.Id!, collection.DisplayName ?? calendar.Name, collection.Color ?? calendar.Color, cancellationToken).ConfigureAwait(false);
        this.Forget();
    }

    public async ValueTask DeleteCollectionAsync(string principal, string collectionId, CancellationToken cancellationToken)
    {
        if (await this.Writable(collectionId, cancellationToken).ConfigureAwait(false) is not { } calendar)
            throw new WebDavException(403);
        await this.store.Delete(calendar.Id!, cancellationToken).ConfigureAwait(false);
        this.Forget();
    }

    public async ValueTask<IReadOnlyList<DavObjectInfo>> GetObjectsAsync(string principal, string collectionId, CancellationToken cancellationToken)
    {
        var listing = await this.ListAsync(collectionId, cancellationToken).ConfigureAwait(false);
        return listing.ByName.Values.Select(i => new DavObjectInfo(i.Name, i.ETag, listing.ReadAt) { Uid = i.Uid }).ToList();
    }

    public async ValueTask<DavObject?> GetObjectAsync(string principal, string collectionId, string name, CancellationToken cancellationToken)
    {
        var listing = await this.ListAsync(collectionId, cancellationToken).ConfigureAwait(false);
        return listing.ByName.TryGetValue(name, out var item) ? new DavObject(item.Name, item.ETag, item.Text, listing.ReadAt) : null;
    }

    public async ValueTask<string?> PutObjectAsync(string principal, string collectionId, DavObjectWrite write, CancellationToken cancellationToken)
    {
        if (await this.Writable(collectionId, cancellationToken).ConfigureAwait(false) is not { } calendar)
            throw new WebDavException(403);
        // Tasks and anything else with no event in it aren't kept here.
        if (ICal.MainEvent(write.Component) is not { } vevent || ICal.Repeats(vevent))
            throw new WebDavException(403);

        var id = this.names.IdOf(Kind, write.Name, ICal.Extension);
        var existing = id == null ? null : await this.store.GetEvent(id, cancellationToken).ConfigureAwait(false);
        if (existing == null)
        {
            var e = ICal.Read(vevent, new CalendarEvent { CalendarId = calendar.Id });
            var made = await this.store.CreateEvent(e, cancellationToken).ConfigureAwait(false);
            this.names.Remember(Kind, write.Name, made, write.Uid);
            this.logger.LogInformation("CalDAV: a phone added an event");
        }
        else
        {
            await this.store.UpdateEvent(ICal.Read(vevent, existing), cancellationToken).ConfigureAwait(false);
        }
        this.Forget();
        return null;
    }

    public async ValueTask DeleteObjectAsync(string principal, string collectionId, string name, CancellationToken cancellationToken)
    {
        if (await this.Writable(collectionId, cancellationToken).ConfigureAwait(false) == null)
            throw new WebDavException(403);
        if (this.names.IdOf(Kind, name, ICal.Extension) is not { } id)
            return;
        // Only this occurrence, for one of a repeating event's: that's all the phone was shown.
        await this.store.DeleteEvent(id, false, cancellationToken).ConfigureAwait(false);
        this.names.Forget(Kind, id);
        this.Forget();
    }

    /// <summary>The calendar, when phones may change it: changes allowed in Settings, and not a read-only calendar.</summary>
    async Task<Calendar?> Writable(string collectionId, CancellationToken cancellationToken)
    {
        if (!this.settings.DavAllowChanges)
            return null;
        var calendar = await this.CalendarAsync(collectionId, cancellationToken).ConfigureAwait(false);
        return calendar is { IsReadOnly: false } ? calendar : null;
    }

    /// <summary>
    /// Once every calendar has been listed, drops the names phones gave events the device no longer has. An event outside the
    /// listed months isn't gone, so one not in any listing is looked up before it's forgotten. Called holding the read lock.
    /// </summary>
    async Task PruneAsync(CancellationToken cancellationToken)
    {
        if (!this.CanRead)
            return;
        HashSet<string> listed;
        lock (this.listings)
        {
            if (this.pruned || this.calendars is not { } all || all.Any(c => !this.listings.ContainsKey(DavText.NameFor(c.Id!, ""))))
                return;
            this.pruned = true;
            listed = this.listings.Values.SelectMany(l => l.ByName.Values).Select(i => i.Id).ToHashSet();
        }
        var gone = new HashSet<string>();
        try
        {
            foreach (var id in this.names.IdsOf(Kind).Where(id => !listed.Contains(id)))
            {
                var e = await this.store.GetEvent(id, cancellationToken).ConfigureAwait(false);
                if (e == null)
                    gone.Add(id);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Tidying up shouldn't cost the phone its listing: it's tried again after the next read.
            this.logger.LogWarning(ex, "CalDAV: couldn't check the names phones gave events");
            return;
        }
        this.names.ForgetAll(Kind, gone);
    }

    async Task<Listing> ListAsync(string collectionId, CancellationToken cancellationToken)
    {
        lock (this.listings)
        {
            if (this.listings.TryGetValue(collectionId, out var kept) && DateTimeOffset.UtcNow - kept.ReadAt < KeepFor)
                return kept;
        }
        await this.reading.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var items = new Dictionary<string, Item>();
            if (await this.CalendarAsync(collectionId, cancellationToken).ConfigureAwait(false) is { } calendar)
            {
                var now = DateTimeOffset.Now;
                var events = await this.store.GetEvents(calendar.Id, now - Back, now + Ahead, cancellationToken).ConfigureAwait(false);
                foreach (var e in events.Where(e => !String.IsNullOrEmpty(e.Id)))
                {
                    var (name, uid) = this.names.For(Kind, e.Id!, ICal.Extension);
                    var text = ICal.Write(e, uid);
                    items[name] = new Item(name, e.Id!, uid, text, DavText.ETag(text));
                }
            }
            var listing = new Listing(items, DateTimeOffset.UtcNow);
            lock (this.listings)
                this.listings[collectionId] = listing;
            this.ExpireLater();
            await this.PruneAsync(cancellationToken).ConfigureAwait(false);
            return listing;
        }
        finally
        {
            this.reading.Release();
        }
    }
}

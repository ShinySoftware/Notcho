namespace Notcho.Services;

/// <summary>
/// The names and UIDs phones gave the contacts and events they made here, against the ids the device gave them. Everything
/// else is named after its device id (<see cref="DavText.NameFor"/>) and its UID is that id, so only what a phone made is
/// written down. Kept in the settings, one line each: kind, name, device id, UID.
/// </summary>
/// <remarks>
/// One for both the contacts and the calendars: they share the one list, written whole with each change, so a second map
/// with its own copy would write the other's entries away.
/// </remarks>
[Singleton]
public sealed class DavNameMap
{
    readonly Lock gate = new();
    readonly DavSettings settings;
    // The settings list parsed once: a listing asks for every object's name, and re-reading the list each time was
    // objects × entries. Written through here, and dropped if the settings change underneath (a reset).
    Parsed? parsed;

    public sealed record Entry(string Kind, string Name, string Id, string Uid);

    sealed record Parsed(IReadOnlyList<Entry> All, Dictionary<(string Kind, string Id), Entry> ById, Dictionary<(string Kind, string Name), Entry> ByName);

    public DavNameMap(DavSettings settings)
    {
        this.settings = settings;
        settings.Changed += (_, key) =>
        {
            if (key is null or nameof(DavSettings.DavNames))
                lock (this.gate)
                    this.parsed = null;
        };
    }

    Parsed Entries
    {
        get
        {
            if (this.parsed is { } kept)
                return kept;
            var all = this.settings.DavNames
                .Select(line => line.Split('\t'))
                .Where(p => p.Length == 4)
                .Select(p => new Entry(p[0], p[1], p[2], p[3]))
                .ToList();
            return this.parsed = Parse(all);
        }
    }

    static Parsed Parse(IReadOnlyList<Entry> all)
    {
        var byId = new Dictionary<(string, string), Entry>();
        var byName = new Dictionary<(string, string), Entry>();
        // The first line wins, as FirstOrDefault did over the list.
        foreach (var e in all)
        {
            byId.TryAdd((e.Kind, e.Id), e);
            byName.TryAdd((e.Kind, e.Name), e);
        }
        return new Parsed(all, byId, byName);
    }

    void Save(List<Entry> entries)
    {
        this.settings.DavNames = entries.Select(e => String.Join('\t', e.Kind, e.Name, e.Id, e.Uid)).ToList();
        this.parsed = Parse(entries);
    }

    /// <summary>The name and UID a device object goes by: what a phone gave it, or its own id's.</summary>
    public (string Name, string Uid) For(string kind, string id, string extension)
    {
        lock (this.gate)
            return this.Entries.ById.TryGetValue((kind, id), out var entry) ? (entry.Name, entry.Uid) : (DavText.NameFor(id, extension), id);
    }

    /// <summary>The device id an object name stands for; null when there's none.</summary>
    public string? IdOf(string kind, string name, string extension)
    {
        lock (this.gate)
            return this.Entries.ByName.TryGetValue((kind, name), out var entry) ? entry.Id : DavText.IdFrom(name, extension);
    }

    /// <summary>The device ids written down for a kind.</summary>
    public IReadOnlyList<string> IdsOf(string kind)
    {
        lock (this.gate)
            return this.Entries.All.Where(e => e.Kind == kind).Select(e => e.Id).ToList();
    }

    public void Remember(string kind, string name, string id, string uid)
    {
        lock (this.gate)
        {
            var kept = this.Entries.All.Where(e => !(e.Kind == kind && (e.Name == name || e.Id == id))).ToList();
            kept.Add(new Entry(kind, name, id, uid));
            this.Save(kept);
        }
    }

    public void Forget(string kind, string id)
    {
        lock (this.gate)
            this.Save(this.Entries.All.Where(e => !(e.Kind == kind && e.Id == id)).ToList());
    }

    /// <summary>Drops what's written down for ids the device no longer has.</summary>
    public void Prune(string kind, IReadOnlySet<string> ids)
    {
        lock (this.gate)
        {
            var entries = this.Entries.All;
            var kept = entries.Where(e => e.Kind != kind || ids.Contains(e.Id)).ToList();
            if (kept.Count != entries.Count)
                this.Save(kept);
        }
    }

    /// <summary>Drops what's written down for these ids, which the device said it no longer has.</summary>
    public void ForgetAll(string kind, IReadOnlySet<string> gone)
    {
        lock (this.gate)
        {
            var entries = this.Entries.All;
            var kept = entries.Where(e => e.Kind != kind || !gone.Contains(e.Id)).ToList();
            if (kept.Count != entries.Count)
                this.Save(kept);
        }
    }
}

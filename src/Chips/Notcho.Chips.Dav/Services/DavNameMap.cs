namespace Notcho.Services;

/// <summary>
/// The names and UIDs phones gave the contacts and events they made here, against the ids the device gave them. Everything
/// else is named after its device id (<see cref="DavText.NameFor"/>) and its UID is that id, so only what a phone made is
/// written down. Kept in the settings, one line each: kind, name, device id, UID.
/// </summary>
sealed class DavNameMap(DavSettings settings)
{
    readonly Lock gate = new();

    public sealed record Entry(string Kind, string Name, string Id, string Uid);

    IEnumerable<Entry> Entries => settings.DavNames
        .Select(line => line.Split('\t'))
        .Where(p => p.Length == 4)
        .Select(p => new Entry(p[0], p[1], p[2], p[3]));

    /// <summary>The name and UID a device object goes by: what a phone gave it, or its own id's.</summary>
    public (string Name, string Uid) For(string kind, string id, string extension)
    {
        lock (this.gate)
        {
            var entry = this.Entries.FirstOrDefault(e => e.Kind == kind && e.Id == id);
            return entry == null ? (DavText.NameFor(id, extension), id) : (entry.Name, entry.Uid);
        }
    }

    /// <summary>The device id an object name stands for; null when there's none.</summary>
    public string? IdOf(string kind, string name, string extension)
    {
        lock (this.gate)
            return this.Entries.FirstOrDefault(e => e.Kind == kind && e.Name == name)?.Id ?? DavText.IdFrom(name, extension);
    }

    public void Remember(string kind, string name, string id, string uid)
    {
        lock (this.gate)
        {
            var kept = this.Entries.Where(e => !(e.Kind == kind && (e.Name == name || e.Id == id))).ToList();
            kept.Add(new Entry(kind, name, id, uid));
            settings.DavNames = kept.Select(e => String.Join('\t', e.Kind, e.Name, e.Id, e.Uid)).ToList();
        }
    }

    public void Forget(string kind, string id)
    {
        lock (this.gate)
            settings.DavNames = this.Entries.Where(e => !(e.Kind == kind && e.Id == id)).Select(e => String.Join('\t', e.Kind, e.Name, e.Id, e.Uid)).ToList();
    }

    /// <summary>Drops what's written down for ids the device no longer has.</summary>
    public void Prune(string kind, IReadOnlySet<string> ids)
    {
        lock (this.gate)
        {
            var entries = this.Entries.ToList();
            var kept = entries.Where(e => e.Kind != kind || ids.Contains(e.Id)).ToList();
            if (kept.Count != entries.Count)
                settings.DavNames = kept.Select(e => String.Join('\t', e.Kind, e.Name, e.Id, e.Uid)).ToList();
        }
    }
}
